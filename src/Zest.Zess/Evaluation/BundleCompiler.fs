namespace Zest.Zess

open System
open System.Collections.Concurrent
open System.Collections.Generic
open System.IO
open System.Text
open System.Text.RegularExpressions
open System.Threading
open System.Threading.Tasks

type internal ResolvedUse = {
    Spec: ZessUseSpec
    Target: string
    Alias: string option
}

type internal ResolvedBundle = {
    Spec: ZessBundleSpec
    Targets: string list
}

type internal NodePlan = {
    File: ZessScannedFile
    Uses: ResolvedUse list
    Forwards: ResolvedUse list
    Bundles: ResolvedBundle list
}

type internal InterfaceData = {
    Key: string
    OwnNodes: ZessNode list
    Defs: ZessNode list
    Vars: Dictionary<string, string>
    Exports: Dictionary<string, string>
    ExportMixins: Dictionary<string, string>
    Diagnostics: ZessDiagnostic list
}

type internal CompileOutcome = Result<ZessArtifact, ZessDiagnostic list>

type internal BuildCounters() =
    let filesRead = ref 0
    let filesParsed = ref 0
    let fragmentsCompiled = ref 0
    let fragmentsReused = ref 0
    let diskHits = ref 0
    let readBytes = ref 0L
    let writtenBytes = ref 0L

    member _.IncFilesRead() = Interlocked.Increment(filesRead) |> ignore
    member _.IncFilesParsed() = Interlocked.Increment(filesParsed) |> ignore
    member _.IncFragmentsCompiled() = Interlocked.Increment(fragmentsCompiled) |> ignore
    member _.IncFragmentsReused() = Interlocked.Increment(fragmentsReused) |> ignore
    member _.IncDiskHits() = Interlocked.Increment(diskHits) |> ignore
    member _.AddReadBytes(n: int64) = Interlocked.Add(readBytes, n) |> ignore
    member _.AddWrittenBytes(n: int64) = Interlocked.Add(writtenBytes, n) |> ignore

    member _.Snapshot() = {
        FilesRead = !filesRead
        FilesParsed = !filesParsed
        FragmentsCompiled = !fragmentsCompiled
        FragmentsReused = !fragmentsReused
        DiskCacheHits = !diskHits
        ReadBytes = !readBytes
        WrittenBytes = !writtenBytes
    }

type internal SessionState = {
    Fragments: ConcurrentDictionary<string, Lazy<Task<CompileOutcome>>>
    Interfaces: ConcurrentDictionary<string, Lazy<InterfaceData>>
}

type internal BuildRun = {
    Options: ZessBuildOptions
    Session: SessionState
    Plans: Dictionary<string, NodePlan>
    Counters: BuildCounters
    Diagnostics: ConcurrentBag<ZessDiagnostic>
    IfaceKeys: ConcurrentDictionary<string, string>
    FragKeys: ConcurrentDictionary<string, string>
}

module internal BundleCompiler =

    let engineVersion = "zess-v2-engine/2"

    let private isWindows = OperatingSystem.IsWindows()
    let private pathComparison =
        if isWindows then StringComparison.OrdinalIgnoreCase else StringComparison.Ordinal

    let private normalisePath (path: string) = Path.GetFullPath path

    let private isInsideRoot (root: string) (path: string) =
        let r = normalisePath root
        let p = normalisePath path
        p.Equals(r, pathComparison) ||
        p.StartsWith(r.TrimEnd(Path.DirectorySeparatorChar) + string Path.DirectorySeparatorChar, pathComparison)

    let private diag code message file line severity = {
        Code = code
        Message = message
        File = file
        Line = line
        Column = 1
        Severity = severity
    }

    let private addDiag (run: BuildRun) (d: ZessDiagnostic) =
        run.Diagnostics.Add d

    let private defaultAlias (target: string) =
        let raw =
            if target.StartsWith("zest:", StringComparison.Ordinal) then target.Substring(5)
            else Path.GetFileNameWithoutExtension target
        let raw = raw.TrimStart('_')
        let cleaned = Regex.Replace(raw, @"[^\w-]", "_")
        if String.IsNullOrWhiteSpace cleaned then "module" else cleaned

    let private resolvedAlias (spec: ZessUseSpec) (target: string) =
        match spec.Alias with
        | Some "*" -> None
        | Some a -> Some a
        | None -> Some(defaultAlias target)

    let private configSignature (config: (string * string) list) =
        config
        |> List.sortBy fst
        |> List.map (fun (k, v) -> k + "=" + v)
        |> String.concat "\u001f"

    let private hashParts (parts: string seq) =
        let sb = StringBuilder()
        for p in parts do
            sb.Append(p).Append('\u001e') |> ignore
        DirectiveScanner.sha256Hex (sb.ToString())

    let private resolveTarget (root: string) (baseDir: string) (currentFile: string) (spec: ZessUseSpec) =
        if spec.ModulePath.StartsWith("zest:", StringComparison.Ordinal) then
            match UseResolver.resolveUse spec.ModulePath with
            | Some _ -> Ok spec.ModulePath, []
            | None ->
                Error(diag "ZES1101" (sprintf "unknown built-in module '%s'" spec.ModulePath) currentFile spec.Line Failure), []
        else
            let combined =
                if Path.IsPathRooted spec.ModulePath then spec.ModulePath
                else Path.Combine(baseDir, spec.ModulePath)
            let full = normalisePath combined
            let full =
                if File.Exists full || Path.HasExtension full then full
                elif File.Exists(full + ".zess") then full + ".zess"
                else full
            if not (isInsideRoot root full) then
                Error(diag "ZES1102" (sprintf "module '%s' escapes the build root" spec.ModulePath) currentFile spec.Line Failure), []
            elif not (File.Exists full) then
                Error(diag "ZES1103" (sprintf "module not found: '%s'" spec.ModulePath) currentFile spec.Line Failure), []
            else Ok full, []

    let private resolveBundle (root: string) (options: ZessBuildOptions) (baseDir: string) (currentFile: string)
                             (spec: ZessBundleSpec) =
        let errors = ResizeArray<ZessDiagnostic>()
        let targets = ResizeArray<string>()
        if spec.Pattern.StartsWith("zest:", StringComparison.Ordinal) then
            match UseResolver.resolveUse spec.Pattern with
            | Some _ -> targets.Add spec.Pattern
            | None -> errors.Add(diag "ZES1201" (sprintf "unknown built-in bundle '%s'" spec.Pattern) currentFile spec.Line Failure)
        else
            let files = ZessGlob.expand baseDir spec.Pattern
            for full in files do
                let full = normalisePath full
                let rel = Path.GetRelativePath(baseDir, full).Replace('\\', '/')
                let excluded = spec.Excludes |> List.exists (fun p -> ZessGlob.isMatch p rel)
                if not excluded then
                    let ext = Path.GetExtension(full).ToLowerInvariant()
                    if ext = ".zess" || ext = ".css" then
                        if not (isInsideRoot root full) then
                            errors.Add(diag "ZES1202" (sprintf "bundle target '%s' escapes the build root" full) currentFile spec.Line Failure)
                        elif not (targets.Contains full) then
                            targets.Add full
                    elif not (spec.Pattern.Contains '*') && not (spec.Pattern.Contains '?') then
                        errors.Add(diag "ZES1203" (sprintf "bundle target '%s' is not a .zess or .css file" spec.Pattern) currentFile spec.Line Failure)
            if targets.Count = 0 && not (spec.AllowEmpty || options.AllowEmptyGlobs) then
                errors.Add(diag "ZES1204" (sprintf "bundle pattern matched no files: '%s'" spec.Pattern) currentFile spec.Line Failure)
        List.ofSeq targets, List.ofSeq errors

    let private loadNode (root: string) (options: ZessBuildOptions) (path: string)
                         (counters: BuildCounters) =
        let errors = ResizeArray<ZessDiagnostic>()
        let scanned, scanErrors =
            if path.StartsWith("zest:", StringComparison.Ordinal) then
                match UseResolver.resolveUse path with
                | Some source -> DirectiveScanner.scan path source
                | None -> DirectiveScanner.scan path ""
            else
                try
                    let text = File.ReadAllText path
                    counters.IncFilesRead()
                    counters.AddReadBytes(int64 (FileInfo(path).Length))
                    DirectiveScanner.scan path text
                with ex ->
                    errors.Add(diag "ZES1100" (sprintf "cannot read '%s': %s" path ex.Message) path 1 Failure)
                    DirectiveScanner.scan path ""
        errors.AddRange scanErrors
        if errors.Count > 0 then None
        else
            let baseDir =
                if path.StartsWith("zest:", StringComparison.Ordinal) then options.RootDirectory
                else Path.GetDirectoryName path
            let uses =
                scanned.Uses
                |> List.choose (fun spec ->
                    match resolveTarget root baseDir path spec with
                    | Ok target, extra -> errors.AddRange extra; Some { Spec = spec; Target = target; Alias = resolvedAlias spec target }
                    | Error e, extra -> errors.AddRange extra; errors.Add e; None)
            let forwards =
                scanned.Forwards
                |> List.choose (fun spec ->
                    match resolveTarget root baseDir path spec with
                    | Ok target, extra -> errors.AddRange extra; Some { Spec = spec; Target = target; Alias = resolvedAlias spec target }
                    | Error e, extra -> errors.AddRange extra; errors.Add e; None)
            let bundles =
                scanned.Bundles
                |> List.choose (fun spec ->
                    let targets, bErrors = resolveBundle root options baseDir path spec
                    errors.AddRange bErrors
                    if bErrors.Length = 0 then Some { Spec = spec; Targets = targets }
                    else None)
            let plan = { File = scanned; Uses = uses; Forwards = forwards; Bundles = bundles }
            let next =
                (uses |> List.map (fun u -> u.Target)) @
                (forwards |> List.map (fun f -> f.Target)) @
                (bundles |> List.collect (fun b -> b.Targets))
            Some(plan, next, List.ofSeq errors)

    let private loadGraph (options: ZessBuildOptions) (entries: string list) (counters: BuildCounters)
                          (diagnostics: ConcurrentBag<ZessDiagnostic>) =
        let root = normalisePath options.RootDirectory
        let nodes = Dictionary<string, NodePlan>(StringComparer.Ordinal)
        let pending = ConcurrentDictionary<string, byte>(StringComparer.Ordinal)
        for e in entries do pending.TryAdd(e, 0uy) |> ignore
        let degree = max 1 (if options.MaxDegreeOfParallelism <= 0 then Environment.ProcessorCount else options.MaxDegreeOfParallelism)
        let parallelOptions = ParallelOptions(MaxDegreeOfParallelism = degree)
        while pending.Count > 0 do
            let wave = pending.Keys |> Seq.toArray
            for p in wave do pending.TryRemove(p) |> ignore
            let wave = wave |> Array.filter (fun p -> not (nodes.ContainsKey p))
            if wave.Length > 0 then
                Parallel.ForEach(wave, parallelOptions, fun (path: string) ->
                    let localErrors = ResizeArray<ZessDiagnostic>()
                    let loaded =
                        if path.StartsWith("zest:", StringComparison.Ordinal) || File.Exists path then
                            loadNode root options path counters
                        else
                            localErrors.Add(diag "ZES1103" (sprintf "entry not found: '%s'" path) path 1 Failure)
                            None
                    match loaded with
                    | Some(plan, next, errs) ->
                        localErrors.AddRange errs
                        lock nodes (fun () -> nodes.[path] <- plan)
                        if localErrors.Count = 0 then
                            for n in next do
                                if not (nodes.ContainsKey n) then pending.TryAdd(n, 0uy) |> ignore
                    | None -> ()
                    for e in localErrors do diagnostics.Add e) |> ignore
        nodes

    let private validateGraph (run: BuildRun) =
        let nodes = run.Plans
        let safeConfigValue (value: string) =
            let mutable quote = '\000'
            let mutable escaped = false
            let mutable ok = true
            for c in value do
                if quote <> '\000' then
                    if escaped then escaped <- false
                    elif c = '\\' then escaped <- true
                    elif c = quote then quote <- '\000'
                elif c = '"' || c = '\'' then quote <- c
                elif c = ';' || c = '{' || c = '}' || c = '\n' || c = '\r' then ok <- false
            ok && quote = '\000'
        let hasDefault (content: string) (name: string) =
            let re = Regex(@"^\s*\$" + Regex.Escape name + @"\s*:[^\n;]*!default\b", RegexOptions.Multiline)
            re.IsMatch content
        let layerRe = Regex(@"^[A-Za-z_][\w-]*(?:\.[A-Za-z_][\w-]*)*$")

        for kv in nodes do
            let plan = kv.Value
            let file = kv.Key
            let aliases = HashSet<string>(StringComparer.Ordinal)
            for u in plan.Uses do
                for (name, value) in u.Spec.Config do
                    if not (safeConfigValue value) then
                        addDiag run (diag "ZES1301" (sprintf "configuration value for $%s must be a literal on one line" name) file u.Spec.Line Failure)
                    match nodes.TryGetValue u.Target with
                    | true, targetPlan when not (hasDefault targetPlan.File.Content name) ->
                        addDiag run (diag "ZES1302" (sprintf "$%s is not declared !default in '%s'" name u.Spec.ModulePath) file u.Spec.Line Failure)
                    | _ -> ()
                match u.Alias with
                | Some a when not (aliases.Add a) ->
                    addDiag run (diag "ZES1303" (sprintf "module namespace '%s' is used more than once" a) file u.Spec.Line Failure)
                | _ -> ()
            for spec in plan.Bundles do
                match spec.Spec.Layer with
                | Some layer when not (layerRe.IsMatch layer) ->
                    addDiag run (diag "ZES1304" (sprintf "invalid layer name '%s'" layer) file spec.Spec.Line Failure)
                | _ -> ()

    let private findCycles (run: BuildRun) (kind: string) =
        let color = Dictionary<string, int>(StringComparer.Ordinal)
        let stack = ResizeArray<string>()
        let reported = HashSet<string>(StringComparer.Ordinal)
        let edges (plan: NodePlan) =
            if kind = "use" then
                (plan.Uses @ plan.Forwards) |> List.map (fun u -> u.Target, u.Spec.Line)
            else
                plan.Bundles |> List.collect (fun b -> b.Targets |> List.map (fun t -> t, b.Spec.Line))
        let rec visit path =
            color.[path] <- 1
            stack.Add path
            let plan = run.Plans.[path]
            for (next, line) in edges plan do
                if run.Plans.ContainsKey next then
                    match color.TryGetValue next with
                    | true, 1 ->
                        let idx = stack.IndexOf next
                        let chain = [ for i in idx .. stack.Count - 1 -> stack.[i] ] @ [ next ]
                        let key = String.Join("->", chain)
                        if reported.Add key then
                            let code = if kind = "use" then "ZES1401" else "ZES1402"
                            let msg =
                                if kind = "use" then "module cycle: " + String.Join(" -> ", chain)
                                else "bundle cycle: " + String.Join(" -> ", chain)
                            addDiag run (diag code msg path line Failure)
                    | true, 2 -> ()
                    | _ -> visit next
            stack.RemoveAt(stack.Count - 1)
            color.[path] <- 2
        for kv in run.Plans do
            match color.TryGetValue kv.Key with
            | true, _ -> ()
            | _ -> visit kv.Key

    // ── Stable keys ─────────────────────────────────────────

    let rec private interfaceKey (run: BuildRun) (path: string) (config: (string * string) list) : string =
        let configKey = configSignature config
        let memoKey = path + "\u001f" + configKey
        match run.IfaceKeys.TryGetValue memoKey with
        | true, v -> v
        | _ ->
            let plan = run.Plans.[path]
            let parts = ResizeArray<string>()
            parts.Add engineVersion
            parts.Add "interface"
            parts.Add path
            parts.Add plan.File.ContentHash
            parts.Add configKey
            for useSpec in plan.Uses do
                parts.Add "u"
                parts.Add useSpec.Target
                parts.Add(interfaceKey run useSpec.Target useSpec.Spec.Config)
            for forwardSpec in plan.Forwards do
                parts.Add "f"
                parts.Add forwardSpec.Target
                parts.Add(interfaceKey run forwardSpec.Target forwardSpec.Spec.Config)
            let key = hashParts parts
            run.IfaceKeys.[memoKey] <- key
            key

    and private fragmentKey (run: BuildRun) (path: string) : string =
        match run.FragKeys.TryGetValue path with
        | true, v -> v
        | _ ->
            let plan = run.Plans.[path]
            let parts = ResizeArray<string>()
            parts.Add engineVersion
            parts.Add "fragment"
            parts.Add path
            parts.Add plan.File.ContentHash
            if not plan.File.IsCss then
                parts.Add(interfaceKey run path [])
            parts.Add(sprintf "%A" run.Options.AssetMode)
            parts.Add run.Options.RootDirectory
            for bundle in plan.Bundles do
                parts.Add "b"
                parts.Add(bundle.Spec.Layer |> Option.defaultValue "")
                parts.Add(bundle.Spec.Pattern)
                for target in bundle.Targets do
                    parts.Add target
                    parts.Add(fragmentKey run target)
            let key = hashParts parts
            run.FragKeys.[path] <- key
            key

    // ── Module interfaces ───────────────────────────────────

    let private injectConfig (source: string) (config: (string * string) list) =
        config
        |> List.fold (fun (src: string) (name, value) ->
            let re =
                Regex(@"(?m)^([ \t]*)\$" + Regex.Escape name +
                      @"\s*:\s*[^;\r\n]*?!default\s*;?[ \t]*$")
            re.Replace(src, fun m ->
                m.Groups.[1].Value + "$" + name + ": " + value + ";")) source

    let private ownVarNames (source: string) =
        let cleaned = CoreParser.stripComments source
        let lines = cleaned.Split('\n') |> Array.map (fun l -> l.TrimEnd('\r'))
        CoreParser.extractVars lines |> Seq.map (fun kv -> kv.Key) |> HashSet<string>

    let private ownMixinNames (source: string) =
        let cleaned = CoreParser.stripComments source
        let re = Regex(@"(?m)^\s*@mixin\s+([A-Za-z_][\w-]*)")
        re.Matches cleaned
        |> Seq.map (fun m -> m.Groups.[1].Value)
        |> Seq.distinct
        |> List.ofSeq

    let private varRefRe = Regex(@"\$([A-Za-z_][A-Za-z0-9_-]*)(?![\w.-])", RegexOptions.Compiled)
    let private mixinDefRe = Regex(@"(@mixin\s+)([A-Za-z_][\w-]*)", RegexOptions.Compiled)
    let private includeRe = Regex(@"(@include\s+)([A-Za-z_][\w-]*(?:\.[A-Za-z_][\w-]*)?)", RegexOptions.Compiled)

    let private transformSource (source: string) (prefix: string) (varNames: HashSet<string>)
                               (ownMixins: string list) (includeMap: Dictionary<string, string>) =
        let vars =
            varRefRe.Replace(source, fun m ->
                let name = m.Groups.[1].Value
                if varNames.Contains name then "$" + prefix + name else m.Value)
        let ownSet = HashSet<string>(ownMixins, StringComparer.Ordinal)
        let defs =
            mixinDefRe.Replace(vars, fun m ->
                let name = m.Groups.[2].Value
                if ownSet.Contains name then m.Groups.[1].Value + prefix + name else m.Value)
        includeRe.Replace(defs, fun m ->
            let reference = m.Groups.[2].Value
            match includeMap.TryGetValue reference with
            | true, mapped -> m.Groups.[1].Value + mapped
            | _ -> m.Value)

    let private parseSource (file: string) (source: string) =
        CoreParser.clearErrors()
        Parser.clearCache ()
        let nodes, vars = Parser.parseSource source
        let errs =
            Parser.getErrors()
            |> List.map (fun e ->
                { Code = "ZES2101"
                  Message = e.Message
                  File = file
                  Line = e.Line
                  Column = e.Col
                  Severity = Failure })
        nodes, vars, errs

    let rec private getInterface (run: BuildRun) (path: string) (config: (string * string) list) : InterfaceData =
        let key = interfaceKey run path config
        let entry =
            run.Session.Interfaces.GetOrAdd(key, fun _ ->
                lazy (buildInterface run path config key))
        let data = entry.Value
        for d in data.Diagnostics do addDiag run d
        data

    and private buildInterface (run: BuildRun) (path: string) (config: (string * string) list) (key: string) =
        let plan = run.Plans.[path]
        let file = plan.File
        run.Counters.IncFilesParsed()
        let effective = if config.IsEmpty then file.Source else injectConfig file.Source config
        let varNames = ownVarNames effective
        let mixins = ownMixinNames effective
        let prefix = "__z" + key.Substring(0, 10) + "_"
        let diagnostics = ResizeArray<ZessDiagnostic>()

        let includeMap = Dictionary<string, string>(StringComparer.Ordinal)
        for name in mixins do includeMap.[name] <- prefix + name

        let depData = ResizeArray<InterfaceData>()
        let forwarded = ResizeArray<InterfaceData>()
        for useSpec in plan.Uses do
            let data = getInterface run useSpec.Target useSpec.Spec.Config
            depData.Add data
            diagnostics.AddRange data.Diagnostics
            match useSpec.Alias with
            | Some alias ->
                for kv in data.ExportMixins do
                    let refName = alias + "." + kv.Key
                    match includeMap.TryGetValue refName with
                    | true, existing when existing <> kv.Value ->
                        diagnostics.Add(diag "ZES2201" (sprintf "mixin '%s' is imported from more than one module" refName) path useSpec.Spec.Line Failure)
                    | _ -> includeMap.[refName] <- kv.Value
            | None ->
                for kv in data.ExportMixins do
                    match includeMap.TryGetValue kv.Key with
                    | true, existing when existing <> kv.Value ->
                        diagnostics.Add(diag "ZES2201" (sprintf "mixin '%s' is imported from more than one module" kv.Key) path useSpec.Spec.Line Failure)
                    | true, _ -> ()
                    | _ -> includeMap.[kv.Key] <- kv.Value
        for forwardSpec in plan.Forwards do
            let data = getInterface run forwardSpec.Target forwardSpec.Spec.Config
            forwarded.Add data
            diagnostics.AddRange data.Diagnostics

        let transformed = transformSource effective prefix varNames mixins includeMap
        let nodes, parsedVars, parseErrors = parseSource path transformed
        diagnostics.AddRange parseErrors

        let vars = Dictionary<string, string>(StringComparer.Ordinal)
        let addVars (source: InterfaceData) =
            for kv in source.Vars do vars.[kv.Key] <- kv.Value
        for d in depData do addVars d
        for d in forwarded do addVars d
        for kv in parsedVars do vars.[kv.Key] <- kv.Value

        let exports = Dictionary<string, string>(StringComparer.Ordinal)
        let exportMixins = Dictionary<string, string>(StringComparer.Ordinal)
        let addExport (name: string) (value: string) (line: int) =
            match exports.TryGetValue name with
            | true, existing when existing <> value ->
                diagnostics.Add(diag "ZES2202" (sprintf "export '%s' is defined more than once" name) path line Failure)
            | true, _ -> ()
            | _ -> exports.[name] <- value
        let addExportMixin (name: string) (value: string) (line: int) =
            match exportMixins.TryGetValue name with
            | true, existing when existing <> value ->
                diagnostics.Add(diag "ZES2202" (sprintf "mixin export '%s' is defined more than once" name) path line Failure)
            | true, _ -> ()
            | _ -> exportMixins.[name] <- value

        for name in varNames do
            match parsedVars.TryGetValue(prefix + name) with
            | true, value -> addExport name value 1
            | _ -> ()
        for name in mixins do addExportMixin name (prefix + name) 1

        for forwardSpec in plan.Forwards do
            let data = getInterface run forwardSpec.Target forwardSpec.Spec.Config
            for kv in data.Exports do addExport kv.Key kv.Value forwardSpec.Spec.Line
            for kv in data.ExportMixins do addExportMixin kv.Key kv.Value forwardSpec.Spec.Line

        for useSpec in plan.Uses do
            let data = getInterface run useSpec.Target useSpec.Spec.Config
            match useSpec.Alias with
            | Some alias ->
                for kv in data.Exports do vars.[alias + "." + kv.Key] <- kv.Value
            | None ->
                for kv in data.Exports do vars.[kv.Key] <- kv.Value

        let ownDefs =
            nodes
            |> List.choose (function | Mixin _ as m -> Some m | _ -> None)
        let defs =
            (depData |> Seq.collect (fun d -> d.Defs) |> List.ofSeq) @
            (forwarded |> Seq.collect (fun d -> d.Defs) |> List.ofSeq) @
            ownDefs
        {
            Key = key
            OwnNodes = nodes
            Defs = defs
            Vars = vars
            Exports = exports
            ExportMixins = exportMixins
            Diagnostics = List.ofSeq diagnostics
        }

    // ── Fragment compilation ────────────────────────────────

    let private assetUrlRe =
        Regex(@"url\(\s*(['""]?)([^'"")]+)\1\s*\)", RegexOptions.Compiled ||| RegexOptions.CultureInvariant)

    let private rewriteAssetUrls (run: BuildRun) (path: string) (css: string) =
        if run.Options.AssetMode = Preserve || path.StartsWith("zest:", StringComparison.Ordinal) then
            Ok(css, [])
        else
            let root = normalisePath run.Options.RootDirectory
            let baseDir = Path.GetDirectoryName path
            let assets = Dictionary<string, ZessAsset>(StringComparer.Ordinal)
            let errors = ResizeArray<ZessDiagnostic>()
            let rewritten =
                assetUrlRe.Replace(css, fun m ->
                    let quote = m.Groups.[1].Value
                    let raw = m.Groups.[2].Value.Trim()
                    let lower = raw.ToLowerInvariant()
                    let isExternal =
                        lower.StartsWith("data:") || lower.StartsWith("http:") || lower.StartsWith("https:") ||
                        lower.StartsWith("//") || lower.StartsWith("/") || lower.StartsWith("#") ||
                        lower.StartsWith("var(") || lower.StartsWith("env(") || lower.Contains("(") ||
                        lower.Contains("$")
                    if isExternal || String.IsNullOrWhiteSpace raw then m.Value
                    else
                        let cut = raw.IndexOfAny([| '?'; '#' |])
                        let pathPart = if cut >= 0 then raw.Substring(0, cut) else raw
                        let suffix = if cut >= 0 then raw.Substring(cut) else ""
                        let decoded = Uri.UnescapeDataString pathPart
                        let candidate = normalisePath(Path.Combine(baseDir, decoded))
                        if not (isInsideRoot root candidate) then
                            errors.Add(diag "ZES1601" (sprintf "asset '%s' escapes the build root" raw) path 1 Failure)
                            m.Value
                        elif not (File.Exists candidate) then
                            errors.Add(diag "ZES1602" (sprintf "asset not found: '%s'" raw) path 1 Failure)
                            m.Value
                        else
                            let rel = Path.GetRelativePath(root, candidate).Replace('\\', '/')
                            assets.[rel] <- { SourcePath = candidate; OutputRelative = rel }
                            "url(" + quote + "/" + rel + suffix + quote + ")")
            if errors.Count > 0 then Error(List.ofSeq errors)
            else Ok(rewritten, assets.Values |> Seq.sortBy (fun a -> a.OutputRelative) |> List.ofSeq)

    let rec private getArtifact (run: BuildRun) (key: string) (path: string) : Task<CompileOutcome> =
        let existed = run.Session.Fragments.ContainsKey key
        let entry =
            run.Session.Fragments.GetOrAdd(key, fun _ ->
                lazy (task {
                    let cacheDirectory = run.Options.CacheDirectory
                    match cacheDirectory with
                    | Some dir ->
                        match ZessArtifactStore.tryRead dir key with
                        | Some artifact ->
                            run.Counters.IncDiskHits()
                            run.Counters.IncFragmentsReused()
                            return Ok artifact
                        | None -> return! compileFragment run key path
                    | None -> return! compileFragment run key path
                }))
        if existed then run.Counters.IncFragmentsReused()
        entry.Value

    and private compileFragment (run: BuildRun) (key: string) (path: string) : Task<CompileOutcome> =
        task {
            run.Counters.IncFragmentsCompiled()
            let plan = run.Plans.[path]
            try
                if plan.File.IsCss then
                    match rewriteAssetUrls run path (plan.File.Content.Trim()) with
                    | Error errs -> return Error errs
                    | Ok(css, assets) ->
                        let artifact = { Css = css; Layers = []; Assets = assets }
                        match run.Options.CacheDirectory with
                        | Some dir -> ZessArtifactStore.write dir key artifact
                        | None -> ()
                        return Ok artifact
                else
                    let iface = getInterface run path []
                    if iface.Diagnostics |> List.exists (fun d -> d.Severity = Failure) then
                        return Error iface.Diagnostics
                    else
                        let slotWork =
                            plan.Bundles
                            |> List.map (fun bundle ->
                                let tasks =
                                    bundle.Targets
                                    |> List.map (fun target ->
                                        let childKey = fragmentKey run target
                                        getArtifact run childKey target)
                                bundle, tasks)
                        let allTasks = slotWork |> List.collect snd |> List.toArray
                        let! completed = Task.WhenAll(allTasks)
                        let mutable index = 0
                        let slots = ResizeArray<string>()
                        let layers = ResizeArray<string>()
                        let childAssets = ResizeArray<ZessAsset>()
                        let errors = ResizeArray<ZessDiagnostic>()
                        let addLayer (name: string) =
                            if not (String.IsNullOrEmpty name) && not (layers.Contains name) then layers.Add name
                        for (bundle, tasks) in slotWork do
                            let artifacts = ResizeArray<ZessArtifact>()
                            for _ in tasks do
                                match completed.[index] with
                                | Ok artifact ->
                                    artifacts.Add artifact
                                    for asset in artifact.Assets do childAssets.Add asset
                                | Error errs -> errors.AddRange errs
                                index <- index + 1
                            if errors.Count > 0 then
                                slots.Add ""
                            else
                                let childCss = String.Join("\n", artifacts |> Seq.map (fun a -> a.Css))
                                match bundle.Spec.Layer with
                                | Some layer when childCss.Trim().Length > 0 ->
                                    for a in artifacts do
                                        addLayer layer
                                        for inner in a.Layers do addLayer (layer + "." + inner)
                                    slots.Add(sprintf "@layer %s {\n%s\n}" layer childCss)
                                | Some _ -> slots.Add ""
                                | None ->
                                    for a in artifacts do
                                        for l in a.Layers do addLayer l
                                    slots.Add childCss
                        if errors.Count > 0 then
                            return Error(List.ofSeq errors)
                        else
                            let vars = Dictionary<string, string>(StringComparer.Ordinal)
                            for kv in iface.Vars do vars.[kv.Key] <- kv.Value
                            let allNodes = iface.Defs @ iface.OwnNodes
                            let raw = CssWriter.compileUncached allNodes vars
                            match DirectiveScanner.replaceSlots plan.File.Marker (slots.ToArray()) raw with
                            | None ->
                                return Error [
                                    diag "ZES9001" "internal error: a bundle slot disappeared while emitting CSS" path 1 Failure
                                ]
                            | Some assembled ->
                                match rewriteAssetUrls run path (assembled.Trim()) with
                                | Error errs -> return Error errs
                                | Ok(css, ownAssets) ->
                                    let assets =
                                        (List.ofSeq childAssets @ ownAssets)
                                        |> List.distinctBy (fun a -> a.OutputRelative)
                                        |> List.sortBy (fun a -> a.OutputRelative)
                                    let artifact = { Css = css; Layers = List.ofSeq layers; Assets = assets }
                                    match run.Options.CacheDirectory with
                                    | Some dir -> ZessArtifactStore.write dir key artifact
                                    | None -> ()
                                    return Ok artifact
            with ex ->
                return Error [
                    diag "ZES9000" (sprintf "compilation failed in '%s': %s" path ex.Message) path 1 Failure
                ]
        }

    // ── Entry orchestration ─────────────────────────────────

    let private validateDuplicates (run: BuildRun) (rootPath: string) =
        let errors = ResizeArray<ZessDiagnostic>()
        let visited = HashSet<string>(StringComparer.Ordinal)
        visited.Add rootPath |> ignore
        let rec walk path allowDuplicate =
            if run.Plans.ContainsKey path then
                let plan = run.Plans.[path]
                for bundle in plan.Bundles do
                    for target in bundle.Targets do
                        if not allowDuplicate && visited.Contains target then
                            errors.Add(diag "ZES1501"
                                (sprintf "fragment '%s' is bundled more than once; mark the directive with repeat if this is intended" target)
                                path bundle.Spec.Line Failure)
                        else
                            if not allowDuplicate then visited.Add target |> ignore
                            walk target (allowDuplicate || bundle.Spec.Repeat)
        walk rootPath false
        List.ofSeq errors

    let private collectDependencies (run: BuildRun) (rootPath: string) =
        let seen = HashSet<string>(StringComparer.Ordinal)
        let rec walk path =
            if seen.Add path && run.Plans.ContainsKey path then
                let plan = run.Plans.[path]
                for u in plan.Uses do walk u.Target
                for f in plan.Forwards do walk f.Target
                for b in plan.Bundles do
                    for t in b.Targets do walk t
        walk rootPath
        seen
        |> Seq.filter (fun p -> not (p.StartsWith("zest:", StringComparison.Ordinal)))
        |> Seq.sortWith (fun a b -> String.CompareOrdinal(a, b))
        |> List.ofSeq

    let private addLayerOrder (css: string) (layers: string list) =
        if layers.IsEmpty || String.IsNullOrWhiteSpace css then css
        else
            let declaration = "@layer " + String.Join(", ", layers) + ";\n"
            let trimmed = css.TrimStart()
            if trimmed.StartsWith("@charset", StringComparison.OrdinalIgnoreCase) then
                let semi = css.IndexOf ';'
                if semi >= 0 && semi < css.Length - 1 then
                    css.Substring(0, semi + 1) + "\n" + declaration + css.Substring(semi + 1).TrimStart()
                else declaration + css
            else declaration + css

    let private finalise (artifact: ZessArtifact) =
        let css = addLayerOrder artifact.Css artifact.Layers
        let hash = DirectiveScanner.sha256Hex css
        css, hash

    let private logicalName (root: string) (entry: string) =
        if isInsideRoot root entry then
            let rel = Path.GetRelativePath(root, entry).Replace('\\', '/')
            Path.ChangeExtension(rel, ".css").Replace('\\', '/')
        else Path.ChangeExtension(Path.GetFileName entry, ".css")

    let build (options: ZessBuildOptions) (session: SessionState) (entries: string seq) : ZessBuildResult =
        let started = Diagnostics.Stopwatch.StartNew()
        let counters = BuildCounters()
        let diagnostics = ConcurrentBag<ZessDiagnostic>()
        let root = normalisePath options.RootDirectory
        let roots =
            entries
            |> Seq.map (fun e ->
                let p = if Path.IsPathRooted e then e else Path.Combine(root, e)
                normalisePath p)
            |> Seq.distinct
            |> List.ofSeq
        let graphDiags = ResizeArray<ZessDiagnostic>()
        let plans =
            if roots.IsEmpty then Dictionary<string, NodePlan>()
            else loadGraph options roots counters diagnostics
        for d in diagnostics do graphDiags.Add d
        let topological =
            if graphDiags |> Seq.exists (fun d -> d.Severity = Failure) then false
            else true
        if not topological then
            { Success = false; Outputs = []; Diagnostics = graphDiags |> Seq.distinct |> List.ofSeq
              Stats = counters.Snapshot(); Elapsed = started.Elapsed }
        else
            let run = {
                Options = options
                Session = session
                Plans = plans
                Counters = counters
                Diagnostics = diagnostics
                IfaceKeys = ConcurrentDictionary<string, string>(StringComparer.Ordinal)
                FragKeys = ConcurrentDictionary<string, string>(StringComparer.Ordinal)
            }
            validateGraph run
            findCycles run "use"
            findCycles run "bundle"
            let structuralErrors =
                diagnostics |> Seq.filter (fun d -> d.Severity = Failure) |> Seq.toList
            if not structuralErrors.IsEmpty then
                { Success = false; Outputs = []
                  Diagnostics = structuralErrors |> List.distinct
                  Stats = counters.Snapshot(); Elapsed = started.Elapsed }
            else
                let perRootErrors = ConcurrentDictionary<string, ZessDiagnostic list>()
                let compileTasks =
                    roots
                    |> List.map (fun entry ->
                        task {
                            if not (plans.ContainsKey entry) then
                                return entry, Error [ diag "ZES1103" (sprintf "entry not found: '%s'" entry) entry 1 Failure ]
                            else
                                let dupErrors = validateDuplicates run entry
                                if not dupErrors.IsEmpty then
                                    return entry, Error dupErrors
                                else
                                    let key = fragmentKey run entry
                                    let! outcome = getArtifact run key entry
                                    return entry, outcome
                        })
                let completed = Task.WhenAll(compileTasks).GetAwaiter().GetResult()
                let outputs = ResizeArray<ZessBuildOutput>()
                let resultErrors = ResizeArray<ZessDiagnostic>()
                for (entry, outcome) in completed do
                    match outcome with
                    | Ok artifact ->
                        let css, hash = finalise artifact
                        outputs.Add {
                            EntryPath = entry
                            LogicalPath = logicalName root entry
                            Css = css
                            SourceMap = None
                            ContentHash = hash
                            Layers = artifact.Layers
                            Dependencies = collectDependencies run entry
                            Assets = artifact.Assets
                        }
                    | Error errs -> resultErrors.AddRange errs
                let seen = HashSet<string>(StringComparer.Ordinal)
                let allDiags =
                    (resultErrors |> Seq.toList) @ (diagnostics |> Seq.toList)
                    |> List.filter (fun d -> seen.Add(d.Code + "\u001f" + d.File + "\u001f" + string d.Line + "\u001f" + d.Message))
                    |> List.sortBy (fun d -> d.File, d.Line, d.Column, d.Code)
                let successes = outputs.Count
                let hasErrors = allDiags |> List.exists (fun d -> d.Severity = Failure)
                {
                    Success = not hasErrors && successes = roots.Length
                    Outputs = List.ofSeq outputs
                    Diagnostics = allDiags
                    Stats = counters.Snapshot()
                    Elapsed = started.Elapsed
                }
