namespace Zest.Zess

open System
open System.IO
open System.Security.Cryptography
open System.Text
open System.Text.RegularExpressions

type ZessUseSpec = {
    ModulePath: string
    Alias: string option
    Config: (string * string) list
    Line: int
}

type ZessBundleSpec = {
    Pattern: string
    Excludes: string list
    Layer: string option
    Repeat: bool
    AllowEmpty: bool
    Line: int
    Slot: int
}

type ZessScannedFile = {
    Path: string
    Content: string
    ContentHash: string
    IsCss: bool
    Uses: ZessUseSpec list
    Forwards: ZessUseSpec list
    Bundles: ZessBundleSpec list
    Source: string
    Marker: string
}

/// Top-level directive scanning. It removes only directives that sit outside
/// every CSS block; everything else stays byte-for-byte in the source handed
/// to the expression compiler. @bundle leaves a unique empty rule behind so
/// its output position survives compilation.
module DirectiveScanner =

    let sha256Hex (text: string) =
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes text)).ToLowerInvariant()

    let private useRe =
        Regex(@"^\s*@use\s+[""']([^""']+)[""'](?:\s+as\s+([A-Za-z_][\w-]*|\*))?(?:\s+with\s*\((.*)\))?\s*;?\s*$",
              RegexOptions.Compiled ||| RegexOptions.CultureInvariant)

    let private forwardRe =
        Regex(@"^\s*@forward\s+[""']([^""']+)[""'](?:\s+as\s+([A-Za-z_][\w-]*|\*))?\s*;?\s*$",
              RegexOptions.Compiled ||| RegexOptions.CultureInvariant)

    let private bundleStartRe =
        Regex(@"^\s*@bundle\s+[""']([^""']+)[""'](.*)$",
              RegexOptions.Compiled ||| RegexOptions.CultureInvariant)

    let private intoLayerRe =
        Regex(@"\binto\s+layer\s*\(\s*(?:""([^""]+)""|'([^']+)'|([A-Za-z_][\w.-]*))\s*\)",
              RegexOptions.Compiled ||| RegexOptions.CultureInvariant)

    let private exceptRe =
        Regex(@"\bexcept\s+((?:[""'][^""']+[""']\s*)+)",
              RegexOptions.Compiled ||| RegexOptions.CultureInvariant)

    let private quotedRe = Regex(@"[""']([^""']+)[""']", RegexOptions.Compiled)

    let private splitTopLevel (text: string) =
        let parts = ResizeArray<string>()
        let sb = StringBuilder()
        let mutable depth = 0
        let mutable quote = '\000'
        let mutable escaped = false
        for c in text do
            if quote <> '\000' then
                sb.Append c |> ignore
                if escaped then escaped <- false
                elif c = '\\' then escaped <- true
                elif c = quote then quote <- '\000'
            elif c = '"' || c = '\'' then
                quote <- c
                sb.Append c |> ignore
            elif c = '(' || c = '[' then
                depth <- depth + 1
                sb.Append c |> ignore
            elif c = ')' || c = ']' then
                depth <- max 0 (depth - 1)
                sb.Append c |> ignore
            elif c = ',' && depth = 0 then
                parts.Add(sb.ToString().Trim())
                sb.Clear() |> ignore
            else
                sb.Append c |> ignore
        if sb.Length > 0 then parts.Add(sb.ToString().Trim())
        List.ofSeq parts

    let private parseConfig (text: string) =
        if String.IsNullOrWhiteSpace text then Some []
        else
            let pairRe = Regex(@"^\s*\$?([A-Za-z_][\w-]*)\s*:\s*([\s\S]+?)\s*$")
            let parsed =
                splitTopLevel text
                |> List.map (fun part ->
                    let m = pairRe.Match part
                    if m.Success then Some(m.Groups.[1].Value, m.Groups.[2].Value.Trim())
                    else None)
            if parsed |> List.forall Option.isSome then Some(parsed |> List.choose id)
            else None

    let private parseBundle (file: string) (lineNo: int) (line: string) =
        let diagnostics = ResizeArray<ZessDiagnostic>()
        let m = bundleStartRe.Match(line)
        if not m.Success then
            diagnostics.Add {
                Code = "ZES1001"; Message = "@bundle expects a quoted path pattern"
                File = file; Line = lineNo; Column = 1; Severity = Failure }
            None, List.ofSeq diagnostics
        else
            let pattern = m.Groups.[1].Value
            let mutable rest = m.Groups.[2].Value.Trim()
            if rest.EndsWith(";") then rest <- rest.[.. rest.Length - 2].TrimEnd()
            let mutable layer = None
            let mutable excludes = []
            let mutable repeat = false
            let mutable allowEmpty = false
            let lm = intoLayerRe.Match(rest)
            if lm.Success then
                layer <-
                    if lm.Groups.[1].Success then Some lm.Groups.[1].Value
                    elif lm.Groups.[2].Success then Some lm.Groups.[2].Value
                    else Some lm.Groups.[3].Value
                rest <- intoLayerRe.Replace(rest, " ").Trim()
            let em = exceptRe.Match(rest)
            if em.Success then
                excludes <- quotedRe.Matches(em.Groups.[1].Value) |> Seq.map (fun x -> x.Groups.[1].Value) |> List.ofSeq
                rest <- exceptRe.Replace(rest, " ").Trim()
            let wordRe = Regex(@"\b(repeat|allow-empty)\b")
            for w in wordRe.Matches(rest) do
                match w.Groups.[1].Value with
                | "repeat" -> repeat <- true
                | "allow-empty" -> allowEmpty <- true
                | _ -> ()
            rest <- wordRe.Replace(rest, " ").Trim()
            if rest.Length > 0 then
                diagnostics.Add {
                    Code = "ZES1002"; Message = sprintf "unsupported @bundle option '%s'" rest
                    File = file; Line = lineNo; Column = 1; Severity = Failure }
            Some(pattern, excludes, layer, repeat, allowEmpty), List.ofSeq diagnostics

    let private useOf file lineNo (m: Match) =
        match parseConfig (if m.Groups.[3].Success then m.Groups.[3].Value else "") with
        | Some config ->
            Some { ModulePath = m.Groups.[1].Value
                   Alias = if m.Groups.[2].Success then Some m.Groups.[2].Value else None
                   Config = config; Line = lineNo }
        | None ->
            eprintfn "[Zess] Invalid @use configuration at %s:%d" file lineNo
            None

    let private advanceBraces (line: string) (depth: int) (inComment: bool) =
        let mutable d = depth
        let mutable comment = inComment
        let mutable quote = '\000'
        let mutable escaped = false
        let mutable i = 0
        while i < line.Length do
            let c = line.[i]
            if comment then
                if c = '*' && i + 1 < line.Length && line.[i + 1] = '/' then
                    comment <- false
                    i <- i + 2
                else i <- i + 1
            elif quote <> '\000' then
                if escaped then escaped <- false
                elif c = '\\' then escaped <- true
                elif c = quote then quote <- '\000'
                i <- i + 1
            elif c = '/' && i + 1 < line.Length && line.[i + 1] = '*' then
                comment <- true
                i <- i + 2
            elif c = '/' && i + 1 < line.Length && line.[i + 1] = '/' then
                // Zess line comment. Avoid swallowing http:// inside a value.
                let prev = if i > 0 then line.[i - 1] else ' '
                if prev <> ':' then i <- line.Length else i <- i + 1
            elif c = '"' || c = '\'' then
                quote <- c
                i <- i + 1
            else
                if c = '{' then d <- d + 1
                elif c = '}' then d <- max 0 (d - 1)
                i <- i + 1
        d, comment

    /// Scan a file and return a source with directives removed (and bundle
    /// slots inserted). CSS files are opaque and never scanned for Zess
    /// directives.
    let scan (path: string) (content: string) : ZessScannedFile * ZessDiagnostic list =
        let hash = sha256Hex content
        let isCss = String.Equals(Path.GetExtension path, ".css", StringComparison.OrdinalIgnoreCase)
        if isCss then
            { Path = path; Content = content; ContentHash = hash; IsCss = true
              Uses = []; Forwards = []; Bundles = []
              Source = content; Marker = "" }, []
        else
            let rawLines = content.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n')
            let mutable depth = 0
            let mutable inComment = false
            let nonce = hash.Substring(0, 12)
            let markerPrefix = sprintf "__zess_bundle_%s_" nonce
            let uses = ResizeArray<ZessUseSpec>()
            let forwards = ResizeArray<ZessUseSpec>()
            let bundles = ResizeArray<ZessBundleSpec>()
            let diagnostics = ResizeArray<ZessDiagnostic>()
            let outLines = Array.zeroCreate<string> rawLines.Length

            for i = 0 to rawLines.Length - 1 do
                let line = rawLines.[i]
                let lineNo = i + 1
                let trimmed = line.TrimStart()
                let atTop = depth = 0 && not inComment
                if atTop && trimmed.StartsWith("@bundle", StringComparison.Ordinal) &&
                   (trimmed.Length = 7 || Char.IsWhiteSpace trimmed.[7] || trimmed.[7] = '"' || trimmed.[7] = '\'') then
                    let spec, errs = parseBundle path lineNo line
                    diagnostics.AddRange errs
                    match spec with
                    | Some(pattern, excludes, layer, repeat, allowEmpty) ->
                        let slot = bundles.Count
                        bundles.Add { Pattern = pattern; Excludes = excludes; Layer = layer
                                      Repeat = repeat; AllowEmpty = allowEmpty; Line = lineNo; Slot = slot }
                        outLines.[i] <- sprintf ".%s%d { --zess-bundle-slot: %d; }" markerPrefix slot slot
                    | None -> outLines.[i] <- ""
                elif atTop && trimmed.StartsWith("@use", StringComparison.Ordinal) &&
                     (trimmed.Length = 4 || Char.IsWhiteSpace trimmed.[4]) then
                    let m = useRe.Match(line)
                    if m.Success then
                        match useOf path lineNo m with
                        | Some spec -> uses.Add spec
                        | None -> diagnostics.Add {
                            Code = "ZES1003"; Message = "invalid @use configuration"
                            File = path; Line = lineNo; Column = 1; Severity = Failure }
                    else
                        diagnostics.Add {
                            Code = "ZES1004"; Message = "@use must fit on one line"
                            File = path; Line = lineNo; Column = 1; Severity = Failure }
                    outLines.[i] <- ""
                elif atTop && trimmed.StartsWith("@forward", StringComparison.Ordinal) &&
                     (trimmed.Length = 8 || Char.IsWhiteSpace trimmed.[8]) then
                    let m = forwardRe.Match(line)
                    if m.Success then
                        match useOf path lineNo m with
                        | Some spec -> forwards.Add spec
                        | None -> diagnostics.Add {
                            Code = "ZES1005"; Message = "invalid @forward directive"
                            File = path; Line = lineNo; Column = 1; Severity = Failure }
                    else
                        diagnostics.Add {
                            Code = "ZES1005"; Message = "@forward must fit on one line"
                            File = path; Line = lineNo; Column = 1; Severity = Failure }
                    outLines.[i] <- ""
                else
                    outLines.[i] <- line
                    let d, c = advanceBraces line depth inComment
                    depth <- d
                    inComment <- c

            { Path = path
              Content = content
              ContentHash = hash
              IsCss = false
              Uses = List.ofSeq uses
              Forwards = List.ofSeq forwards
              Bundles = List.ofSeq bundles
              Source = String.Join("\n", outLines)
              Marker = markerPrefix }, List.ofSeq diagnostics

    /// Replace the empty slot rules after the expression compiler has emitted
    /// CSS. Returns None when a slot disappeared, which means a compiler bug
    /// rather than user error and must never silently drop bundled CSS.
    let replaceSlots (marker: string) (slots: string array) (css: string) : string option =
        if slots.Length = 0 then Some css
        else
            let mutable result = css
            let mutable ok = true
            for slot = 0 to slots.Length - 1 do
                let pattern =
                    @"\." + Regex.Escape(marker + string slot) +
                    @"\s*\{\s*--zess-bundle-slot\s*:\s*" + string slot + @"\s*;?\s*\}"
                let re = Regex(pattern, RegexOptions.CultureInvariant)
                if re.IsMatch result then
                    result <- re.Replace(result, fun _ -> slots.[slot])
                else
                    ok <- false
            if ok then Some result else None
