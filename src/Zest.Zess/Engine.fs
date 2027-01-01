namespace Zest.Zess

open System
open System.Collections.Concurrent
open System.Collections.Generic
open System.Diagnostics
open System.IO
open System.Text
open System.Text.RegularExpressions
open System.Threading
open System.Threading.Tasks

/// Reusable, thread-safe Zess 2 build session. Source reads and graph discovery
/// are per-build; parsed interfaces and compiled fragments are content-addressed
/// and can be shared by concurrent builds and across processes via the optional
/// cache directory.
type ZessBuilder(options: ZessBuildOptions) =

    let session = {
        Fragments = ConcurrentDictionary<string, Lazy<System.Threading.Tasks.Task<CompileOutcome>>>(StringComparer.Ordinal)
        Interfaces = ConcurrentDictionary<string, Lazy<InterfaceData>>(StringComparer.Ordinal)
    }

    /// Compile one or more entry files into in-memory CSS outputs.
    member _.Build(entries: seq<string>) : ZessBuildResult =
        BundleCompiler.build options session entries

    /// Compile a single entry.
    member this.BuildFile(entry: string) : ZessBuildResult =
        this.Build([ entry ])

    /// Compile entries and atomically write successful outputs below
    /// outputDirectory. Files for failed entries are neither created nor
    /// replaced, so a failed watch rebuild leaves the previous good CSS intact.
    member this.BuildTo(entries: seq<string>, outputDirectory: string) : ZessBuildResult =
        let result = this.Build entries
        let outRoot = Path.GetFullPath outputDirectory
        let written = ResizeArray<ZessBuildOutput>()
        let errors = ResizeArray<ZessDiagnostic>()
        let mutable bytes = 0L
        let rootWithSep = outRoot.TrimEnd(Path.DirectorySeparatorChar) + string Path.DirectorySeparatorChar
        let inside (target: string) =
            target = outRoot || target.StartsWith(rootWithSep, StringComparison.Ordinal)
        let copyAsset (source: string) (relative: string) =
            let target = Path.GetFullPath(Path.Combine(outRoot, relative))
            if not (inside target) then Error "asset output path escapes the output directory"
            elif not (File.Exists source) then Error(sprintf "asset source disappeared: %s" source)
            else
                try
                    let dir = Path.GetDirectoryName target
                    if not (String.IsNullOrEmpty dir) then Directory.CreateDirectory(dir) |> ignore
                    let data = File.ReadAllBytes source
                    let temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp"
                    File.WriteAllBytes(temp, data)
                    File.Move(temp, target, true)
                    Ok(int64 data.Length)
                with ex -> Error ex.Message
        let copied = System.Collections.Generic.HashSet<string>(StringComparer.Ordinal)
        for output in result.Outputs do
            let target = Path.GetFullPath(Path.Combine(outRoot, output.LogicalPath))
            if not (inside target) then
                errors.Add {
                    Code = "ZES9101"
                    Message = sprintf "output path '%s' escapes the output directory" output.LogicalPath
                    File = output.EntryPath; Line = 1; Column = 1; Severity = Failure
                }
            else
                let mutable assetsOk = true
                for asset in output.Assets do
                    let assetTarget = Path.GetFullPath(Path.Combine(outRoot, asset.OutputRelative))
                    if copied.Add assetTarget then
                        match copyAsset asset.SourcePath asset.OutputRelative with
                        | Ok n -> bytes <- bytes + n
                        | Error message ->
                            assetsOk <- false
                            errors.Add {
                                Code = "ZES9102"
                                Message = message
                                File = asset.SourcePath; Line = 1; Column = 1; Severity = Failure
                            }
                if assetsOk then
                    try
                        let dir = Path.GetDirectoryName target
                        if not (String.IsNullOrEmpty dir) then Directory.CreateDirectory(dir) |> ignore
                        let temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp"
                        File.WriteAllText(temp, output.Css, UTF8Encoding(false))
                        File.Move(temp, target, true)
                        bytes <- bytes + int64 (Encoding.UTF8.GetByteCount output.Css)
                        written.Add output
                    with ex ->
                        errors.Add {
                            Code = "ZES9100"
                            Message = sprintf "cannot write '%s': %s" target ex.Message
                            File = output.EntryPath; Line = 1; Column = 1; Severity = Failure
                        }
        let allDiags = result.Diagnostics @ List.ofSeq errors
        let success = result.Success && errors.Count = 0
        {
            result with
                Success = success
                Outputs = List.ofSeq written
                Diagnostics = allDiags
                Stats = { result.Stats with WrittenBytes = bytes }
        }

module Zess =

    // Cached regex — created once, reused across all calls
    let private usePat = Regex(@"^\s*@use\s+[""']([^""']+)[""'](?:\s+as\s+(\w+))?\s*;?\s*$", RegexOptions.Compiled ||| RegexOptions.Multiline)

    // ── Result cache ────────────────────────────────────────────
    // Zess processing is pure (source → CSS). Caching by a hash of the
    // source avoids re-parsing/re-compiling unchanged files during dev-server
    // rebuilds triggered by non-Zess changes. The cache is keyed on the
    // (baseDir, source) hash.
    let private resultCache = ConcurrentDictionary<int64, string>()
    let private maxCacheEntries = 2048

    // ── File-level cache with modification time tracking ────────
    // Delegates to Cache (mtime + SHA-256 content hash). The hybrid
    // strategy skips file reads entirely when the mtime is unchanged, and
    // still catches files that were touched but whose content did not change.

    /// Stable 64-bit hash of a string (FNV-1a variant). Good enough for a
    /// process-local cache; not cryptographic.
    let private hashSource (s: string) : int64 =
        let mutable h = 0xcbf29ce484222325UL
        for c in s do
            h <- h ^^^ (uint64 c)
            h <- h * 0x100000001b3UL
        int64 h

    /// Resolve user file @use imports relative to a base directory.
    /// Single source of truth lives in UseModules.getModuleSource.
    let private resolveUserImport = UseModules.getModuleSource

    /// Process Zess source text with a known base directory for @use resolution.
    /// (Uncached inner implementation — the public `processText` wraps this with
    /// a content-hash cache and error guard.) Returns the CSS and, when asked,
    /// a source map v3 document.
    let private processTextWithBaseDirUncached (baseDir: string option) (source: string)
                                               (withMap: bool) (sourceName: string) : string * string option =
        // The error bag is per-thread; reset it so a previous file compiled
        // on this worker cannot leak diagnostics into this file's report.
        CoreParser.clearErrors()

        // Step 1: Extract and remove @use lines, collect imported contents.
        // Capture aliases (group 2) so namespaced variables (e.g. `p.primary`
        // from `@use "zest:palette" as p;`) can be resolved later.
        let userSource, importedContents, importedByPath, useDirectives =
            let uses = usePat.Matches(source)
            let imported = ResizeArray<string>()
            let byPath = Dictionary<string, string>()
            let directives = ResizeArray<UseModules.UseDirective>()
            let userSrc = usePat.Replace(source, "")
            for m in uses do
                let path = m.Groups.[1].Value
                let alias = if m.Groups.[2].Success then Some m.Groups.[2].Value else None
                directives.Add({ UseModules.Path = path; UseModules.Alias = alias })
                match resolveUserImport baseDir path with
                | Some content ->
                    imported.Add(content)
                    byPath.[path] <- content
                | None -> ()
            userSrc, List.ofSeq imported, Map.ofSeq (seq { for kv in byPath -> kv.Key, kv.Value }), List.ofSeq directives

        // Step 2: Parse imported modules with mode-detected parser and collect their AST + variables
        let importedNodes, importedVars =
            let allNodes = ResizeArray<ZessNode>()
            let allVars = new Dictionary<string, string>()
            for content in importedContents do
                let nodes, vars = Parser.parseSource content
                for kv in vars do allVars.[kv.Key] <- kv.Value
                allNodes.AddRange(nodes)
            Seq.toList allNodes, (allVars :> IDictionary<string, string>)

        // Step 3: Parse user content (sans @use lines) with mode-detected parser
        let cleanedUser = CoreParser.stripComments userSource
        let userLines = cleanedUser.Split('\n') |> Array.map (fun l -> l.TrimEnd('\r'))
        let userVars = CoreParser.extractVars userLines

        // Merge imported vars + namespaced vars + user vars (user vars take
        // precedence for !default). Namespaced vars register `alias.name`
        // keys so `@use "zest:palette" as p;` makes `p.primary` resolvable.
        let namespacedVars = UseModules.buildNamespacedVars baseDir useDirectives (Some importedByPath)
        let mergedVars =
            let d = new Dictionary<string, string>()
            for kv in importedVars do d.[kv.Key] <- kv.Value
            for kv in namespacedVars do d.[kv.Key] <- kv.Value
            for kv in userVars do d.[kv.Key] <- kv.Value
            d :> IDictionary<string, string>

        // Re-resolve every declaration's value in the built-in AST with the
        // merged variable dictionary. This makes user-defined variables
        // (e.g. `$primary: #6c63ff`) visible inside utility classes
        // (e.g. `.text-primary { color: $primary }`).
        // A declaration value only needs re-resolution when it may reference
        // variables (SCSS `$name`, namespaced `alias.name`, pipes, conditionals
        // or let-bindings). Plain CSS values skip the whole resolver pipeline.
        let needsResolve (v: string) =
            v.Contains('$') || v.Contains("|>") || v.Contains('(') ||
            v.StartsWith("if ", StringComparison.Ordinal) || v.Contains("let ")

        let rec resolveNodeValues (n: ZessNode) : ZessNode =
            let resolveDeclValue (d: Declaration) : Declaration =
                if needsResolve d.Value then { d with Value = Evaluator.resolveValue d.Value mergedVars }
                else d
            match n with
            | RuleSet(sel, decls, children, pos) ->
                RuleSet(sel, decls |> List.map resolveDeclValue,
                        children |> List.map resolveNodeValues, pos)
            | AtRule(name, prms, body, pos) ->
                AtRule(name, prms, body |> List.map resolveNodeValues, pos)
            | Responsive(bp, body, pos) ->
                Responsive(bp, body |> List.map resolveNodeValues, pos)
            | Mixin(name, parms, body, pos) ->
                Mixin(name, parms, body |> List.map resolveNodeValues, pos)
            | Each(varName, items, body, pos) ->
                Each(varName, items, body |> List.map resolveNodeValues, pos)
            | For(varName, from, through, body, pos) ->
                For(varName, from, through, body |> List.map resolveNodeValues, pos)
            | If(cond, body, eb, pos) ->
                let eb' = eb |> Option.map (fun b -> b |> List.map resolveNodeValues)
                If(cond, body |> List.map resolveNodeValues, eb', pos)
            | Include(name, args, content, pos) ->
                Include(name, args, content |> List.map resolveNodeValues, pos)
            | other -> other

        let importedNodesResolved = importedNodes |> List.map resolveNodeValues

        let userNodes = Parser.parseLines userLines mergedVars

        // Step 4: Merge ASTs — imports first, then user (so user overrides imports)
        let mergedNodes = importedNodesResolved @ userNodes

        let css = CssWriter.compile mergedNodes mergedVars
        let sourceMap =
            if withMap then Some(CssWriter.SourceMap.build sourceName css mergedNodes) else None

        // Report any parse errors
        let errors = Parser.getErrors()
        for err in errors do
            eprintfn "%O" err

        css, sourceMap

    /// Resolve user-file @use imports (built-ins excluded) to absolute paths
    /// with their current mtime. Built-in modules are static and form no file
    /// dependency; only real files can invalidate a dependent.
    let private resolveUserDeps (baseDir: string option) (source: string) : (string * int64) list =
        usePat.Matches(source)
        |> Seq.choose (fun m ->
            let path = m.Groups.[1].Value
            if UseResolver.resolveUse path |> Option.isSome then None
            else
                match baseDir with
                | Some dir ->
                    match UseModules.tryResolveWithinRoot dir path with
                    | Some fullPath when File.Exists fullPath ->
                        Some(fullPath, File.GetLastWriteTimeUtc(fullPath).Ticks)
                    | _ -> None
                | None -> None)
        |> Seq.toList

    /// Process Zess source text with a known base directory (cached + guarded).
    /// Results are cached by a content hash so unchanged files are not
    /// re-parsed on dev-server rebuilds; malformed input yields an error
    /// comment instead of crashing the build. The cache key includes the
    /// @use module fingerprint (paths + mtimes) so a changed import
    /// invalidates the result even when the dependent source text is identical.
    let processTextWithBase (baseDir: string option) (source: string) : string =
        let moduleFingerprint =
            resolveUserDeps baseDir source
            |> List.map (fun (p, m) -> p + ":" + string m)
            |> String.concat ","
        let key = hashSource ((defaultArg baseDir "") + "\x00" + moduleFingerprint + "\x00" + source)
        match resultCache.TryGetValue(key) with
        | true, cached -> cached
        | _ ->
            let result, _ =
                try processTextWithBaseDirUncached baseDir source false ""
                with ex ->
                    eprintfn "[Zess ERROR] %s" ex.Message
                    sprintf "/* Zess ERROR: %s */" (ex.Message.Replace("*/", "*\\/")), None
            if resultCache.Count >= maxCacheEntries then resultCache.Clear()
            resultCache.[key] <- result
            result

    /// Process Zess source text → CSS string
    /// Uses AST-level merge: built-in modules parsed with brace parser,
    /// user content parsed with mode-detected parser, then ASTs merged.
    let processText (source: string) : string =
        processTextWithBase None source

    /// Process Zess source text → (CSS with inline sourceMappingURL, source map JSON).
    /// Additive API: `processText` is unchanged for existing callers.
    let processTextWithMap (sourceName: string) (source: string) : string * string =
        let css, map = processTextWithBaseDirUncached None source true sourceName
        let json = defaultArg map "{}"
        let encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(json))
        let annotated =
            css + "\n/*# sourceMappingURL=data:application/json;base64," + encoded + " */"
        annotated, json

    /// Process a Zess file → CSS string
    /// Uses file-level caching with modification time tracking to avoid
    /// re-processing unchanged files. This significantly improves build performance
    /// during development when only a subset of files change. A file whose
    /// @use imports changed is recompiled even when its own mtime is unchanged.
    let processFile (filePath: string) : string =
        let baseDir = Some (Path.GetDirectoryName(Path.GetFullPath(filePath)))
        let fileLastWrite = File.GetLastWriteTimeUtc(filePath).Ticks

        // Fast path: mtime unchanged AND no @use dependency changed → skip
        // file read and hashing entirely.
        match CompilationCache.tryGet filePath fileLastWrite "" with
        | Some cached when not (CompilationCache.dependenciesChanged filePath) -> cached
        | _ ->
            let source = File.ReadAllText(filePath)
            let contentHash = CompilationCache.hashContent source
            // Slow path: mtime changed. If the content hash matches the cached
            // one (file touched, not edited), reuse the compiled output.
            match CompilationCache.tryGet filePath fileLastWrite contentHash with
            | Some cached when not (CompilationCache.dependenciesChanged filePath) -> cached
            | _ ->
                let result = processTextWithBase baseDir source
                let deps = resolveUserDeps baseDir source
                CompilationCache.set filePath fileLastWrite contentHash result deps
                result

    /// Explicitly clear all in-memory Zess caches (result-level and file-level).
    /// On-disk cache files are preserved unless `CompilationCache.clearDiskCache` is used.
    let clearCaches () =
        resultCache.Clear()
        CompilationCache.clearCache ()

    /// Process a Zess file → write CSS to destination
    let processFileTo (src: string) (dst: string) : string =
        let css = processFile src
        let dir = Path.GetDirectoryName(dst)
        if not (String.IsNullOrEmpty dir) then Directory.CreateDirectory(dir) |> ignore
        File.WriteAllText(dst, css, Encoding.UTF8)
        css

module Bundle =

    /// Compile every `.zess` file under `sourceRoot` into `outputRoot`,
    /// preserving the relative directory structure and replacing `.zess`
    /// with `.css`. Partial stylesheets (`_name.zess`) are skipped because
    /// they only exist to be inlined by `@use`.
    ///
    /// The compilation cache is loaded from `outputRoot/.zess-cache.log`
    /// before and persisted after the run, so unchanged files are not
    /// recompiled across process restarts. A file that fails to compile is
    /// reported to stderr and does not abort the rest of the batch.
    ///
    /// Returns the number of stylesheets compiled.
    let compileDirectory (sourceRoot: string) (outputRoot: string) : int =
        if not (Directory.Exists sourceRoot) then 0
        else
            let files =
                Directory.GetFiles(sourceRoot, "*.zess", SearchOption.AllDirectories)
                |> Array.filter (fun file ->
                    not (Path.GetFileName(file).StartsWith("_", StringComparison.Ordinal)))
            if files.Length = 0 then 0
            else
                Directory.CreateDirectory(outputRoot) |> ignore
                let cacheFile = Path.Combine(outputRoot, ".zess-cache.log")
                CompilationCache.load cacheFile
                let mutable count = 0
                Parallel.ForEach(files, fun file ->
                    try
                        let relative = Path.GetRelativePath(sourceRoot, file)
                        let target = Path.Combine(outputRoot, Path.ChangeExtension(relative, ".css"))
                        Zess.processFileTo file target |> ignore
                        Interlocked.Increment(&count) |> ignore
                    with ex ->
                        eprintfn "[Zess ERROR] '%s': %s" file ex.Message) |> ignore
                CompilationCache.save cacheFile
                count
