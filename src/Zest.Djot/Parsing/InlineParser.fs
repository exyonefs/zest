namespace Zest.Djot.Parsing

open System
open System.Collections.Generic
open System.Text.RegularExpressions
open Zest.Djot.Model
open Zest.Djot.Primitives

// ============================================================
// Inline parser
// ============================================================
// Produces the inline half of the event stream: text runs, emphasis,
// strong, links, images, verbatim, math, attributes and smart punctuation.
//
// Parsing is deliberately backtrack-free. A stack of potential openers is
// kept per delimiter; when a closer appears the matching opener is taken
// from the top of the stack, so the whole scan is a single left-to-right
// pass. This mirrors `djot/inline.lua` closely, including its quirks.

[<Struct>]
type internal InlineMatch =
    { Start: int
      Stop: int
      Annot: string }

type internal Opener =
    { mutable Start: int
      mutable Stop: int
      mutable Annot: string
      mutable SubStart: int
      mutable SubStop: int }

/// State is mutable because the parser is a single-pass streaming scanner:
/// the cursor, opener stacks and verbatim counter advance in place. Keeping
/// them mutable is what makes the scan linear instead of backtracking.
[<AllowNullLiteral>]
type internal InlineParser(subject: string, warn: (Warning -> unit) option) =

    let subject = subject
    let warn = defaultArg warn (fun _ -> ())

    let matches = Dictionary<int, InlineMatch>()
    let openers = Dictionary<string, ResizeArray<Opener>>()
    let mutable verbatim = 0
    let mutable verbatimType: string = null
    let mutable destination = false
    let mutable firstPos = -1
    let mutable lastPos = -1
    let mutable allowAttributes = true
    let mutable attributeParser: AttributeParser.Parser = null
    let mutable attributeStart = -1
    let mutable attributeSlices: ResizeArray<int * int> = null

    // ── Static patterns ──────────────────────────────────────────
    static let reBackticks = Scan.anchor "`*"
    static let reDisplayMath = Scan.anchor "\\$\\$"
    static let reDollar = Scan.anchor "\\$"
    static let reBackslash = Scan.anchor "\\\\"
    static let reHardbreak = Scan.anchor "[ \t]*\\r?\\n"
    static let rePunctOrSpace = Scan.anchor "[!-/:-@\\[-`{-~ ]"
    static let reSpace = Scan.anchor " "
    static let reUrl = Scan.anchor "<[^<> \t\n\r\f\v]+>"
    static let reUrlScheme = Scan.anchor "[A-Za-z]+:"
    static let reEmail = Scan.anchor "[^:]+@"
    static let reFootnoteRef = Scan.anchor "\\^([^\\]]+)\\]"
    static let reOpenBracket = Scan.anchor "\\["
    static let reOpenParen = Scan.anchor "\\("
    static let reOpenBrace = Scan.anchor "\\{"
    static let reBang = Scan.anchor "!"
    static let reOpenMarker = Scan.anchor "[_*~^+='\"-]"
    static let reSymbol = Scan.anchor ":[A-Za-z0-9_+\\-]+:"
    static let reDashes = Scan.anchor "-*"
    static let reEllipses = Scan.anchor "\\.\\."
    static let reRawAttribute = Scan.anchor "\\{=[^ \t\n\r\f\v{}\\x60]+\\}"
    static let reSingleQuoteOpen = Scan.anchor "[ \t\n\r\f\v\"'(\\[]"
    static let reSpecial = Scan.compiled "[\\]\\\\`{}\\[_*()!<>~^:=+$\\r\\n'\".-]"

    let addMatch (startPos: int) (endPos: int) (annot: string) =
        matches.[startPos] <- { Start = startPos; Stop = endPos; Annot = annot }

    let addOpener (name: string) (startPos: int) (endPos: int) =
        match openers.TryGetValue name with
        | true, stack -> stack.Add { Start = startPos; Stop = endPos; Annot = null; SubStart = -1; SubStop = -1 }
        | _ ->
            let stack = ResizeArray<Opener>()
            stack.Add { Start = startPos; Stop = endPos; Annot = null; SubStart = -1; SubStop = -1 }
            openers.[name] <- stack

    let tryLastMatchBefore (limit: int) =
        let mutable best = -1
        for kv in matches do
            if kv.Key < limit && kv.Key > best then best <- kv.Key
        if best < 0 then None else Some matches.[best]

    let clearOpeners (startPos: int) (endPos: int) =
        for KeyValue(_, stack) in openers do
            let mutable i = stack.Count - 1
            let mutable stop = false
            while i >= 0 && not stop do
                let o = stack.[i]
                if o.Start >= startPos && o.Stop <= endPos then
                    stack.RemoveAt i
                elif o.SubStart >= startPos && o.SubStop <= endPos then
                    o.Annot <- null
                    o.SubStart <- -1
                    o.SubStop <- -1
                else
                    stop <- true
                i <- i - 1

    /// Side-effect of an attribute block: the previous inline match is the
    /// target, so `str` runs in that region are downgraded.
    let strMatches (startPos: int) (endPos: int) =
        for i in startPos .. endPos do
            match matches.TryGetValue i with
            | true, m when m.Annot <> "str" && m.Annot <> "escape" ->
                matches.[i] <- { m with Annot = "str" }
            | _ -> ()

    let boundedFind (re: Regex) (startPos: int) (endPos: int) =
        match Scan.findFrom re subject startPos with
        | Some m when Scan.lastIndex m <= endPos -> Some m
        | _ -> None

    /// Shared implementation of the delimiter pairs (`~`, `^`, `_`, `*`, `+`,
    /// `=`, quotes). Returns the next scan position when the character was
    /// consumed, or None to let the caller emit a single-character string.
    let betweenMatched (c: string) (annotation: string) (defaultMatch: string)
                       (openTest: (int -> bool) option) (pos: int) (endPos: int) : int option =
        let mutable canOpen = pos + 1 < subject.Length && not (Scan.isSpace subject.[pos + 1])
        let mutable canClose = pos - 1 >= 0 && not (Scan.isSpace subject.[pos - 1])
        let hasOpenMarker =
            match matches.TryGetValue(pos - 1) with
            | true, m -> m.Annot <> null && m.Annot.StartsWith("open_marker", StringComparison.Ordinal)
            | _ -> false
        let hasCloseMarker = pos + 1 <= endPos && Scan.byteAt subject (pos + 1) = 125
        let mutable endCloser = pos
        let mutable startOpener = pos
        let mutable defaultMatch = defaultMatch

        match openTest with
        | Some test -> canOpen <- canOpen && test pos
        | None -> ()

        if hasOpenMarker then
            canOpen <- true
            canClose <- false
            startOpener <- pos - 1
        if not hasOpenMarker && hasCloseMarker then
            canClose <- true
            canOpen <- false
            endCloser <- pos + 1

        if hasOpenMarker && defaultMatch.StartsWith("right", StringComparison.Ordinal) then
            defaultMatch <- "left" + defaultMatch.Substring(5)
        elif hasCloseMarker && defaultMatch.StartsWith("left", StringComparison.Ordinal) then
            defaultMatch <- "right" + defaultMatch.Substring(4)

        let d = if hasCloseMarker then "{" + c else c
        let matched =
            if canClose then
                match openers.TryGetValue d with
                | true, stack when stack.Count > 0 ->
                    let opener = stack.[stack.Count - 1]
                    if opener.Stop <> pos - 1 then
                        clearOpeners opener.Start pos
                        addMatch opener.Start opener.Stop ("+" + annotation)
                        addMatch pos endCloser ("-" + annotation)
                        Some(endCloser + 1)
                    else None
                | _ -> None
            else None

        match matched with
        | Some next -> Some next
        | None ->
            if canOpen then
                let key = if hasOpenMarker then "{" + c else c
                addOpener key startOpener pos
                addMatch startOpener pos defaultMatch
                Some(pos + 1)
            else
                addMatch pos endCloser defaultMatch
                Some(endCloser + 1)

    // ── Character matchers ───────────────────────────────────────
    let matcher (c: char) (pos: int) (endPos: int) : int option =
        match c with
        | '`' ->
            let run = Scan.matchAt reBackticks subject pos
            let endChar = match run with Some m -> Scan.lastIndex m | None -> pos - 1
            let isDisplay =
                Scan.matchAt reDisplayMath subject (pos - 2) |> Option.isSome
                && Scan.matchAt reBackslash subject (pos - 3) |> Option.isNone
            let isInline = Scan.matchAt reDollar subject (pos - 1) |> Option.isSome
            if isDisplay then
                matches.Remove(pos - 2) |> ignore
                matches.Remove(pos - 1) |> ignore
                addMatch (pos - 2) endChar "+display_math"
                verbatimType <- "display_math"
            elif isInline then
                matches.Remove(pos - 1) |> ignore
                addMatch (pos - 1) endChar "+inline_math"
                verbatimType <- "inline_math"
            else
                addMatch pos endChar "+verbatim"
                verbatimType <- "verbatim"
            verbatim <- endChar - pos + 1
            Some(endChar + 1)

        | '\\' ->
            addMatch pos pos "escape"
            match boundedFind reHardbreak (pos + 1) endPos with
            | Some m ->
                let endChar = Scan.lastIndex m
                match tryLastMatchBefore pos with
                | Some last when last.Annot = "str" ->
                    let mutable ep = last.Stop
                    while ep >= last.Start && (Scan.byteAt subject ep = 32 || Scan.byteAt subject ep = 9) do
                        ep <- ep - 1
                    if ep < last.Start then matches.Remove(last.Start) |> ignore
                    else addMatch last.Start ep "str"
                | _ -> ()
                addMatch (pos + 1) endChar "hardbreak"
                Some(endChar + 1)
            | None ->
                match boundedFind rePunctOrSpace (pos + 1) endPos with
                | None ->
                    addMatch pos pos "str"
                    Some(pos + 1)
                | Some m ->
                    addMatch pos pos "escape"
                    if Scan.byteAt subject (pos + 1) = 32 then addMatch (pos + 1) (Scan.lastIndex m) "nbsp"
                    else addMatch (pos + 1) (Scan.lastIndex m) "str"
                    Some(Scan.lastIndex m + 1)

        | '<' ->
            match boundedFind reUrl pos endPos with
            | None -> None
            | Some url ->
                let startUrl = url.Index
                let endUrl = Scan.lastIndex url
                let isUrl = boundedFind reUrlScheme (pos + 1) endUrl |> Option.isSome
                let isEmail = boundedFind reEmail (pos + 1) endUrl |> Option.isSome
                if isEmail then
                    addMatch startUrl startUrl "+email"
                    addMatch (startUrl + 1) (endUrl - 1) "str"
                    addMatch endUrl endUrl "-email"
                    Some(endUrl + 1)
                elif isUrl then
                    addMatch startUrl startUrl "+url"
                    addMatch (startUrl + 1) (endUrl - 1) "str"
                    addMatch endUrl endUrl "-url"
                    Some(endUrl + 1)
                else None

        | '~' -> betweenMatched "~" "subscript" "str" None pos endPos
        | '^' -> betweenMatched "^" "superscript" "str" None pos endPos

        | '[' ->
            match boundedFind reFootnoteRef (pos + 1) endPos with
            | Some m ->
                addMatch pos (Scan.lastIndex m) "footnote_reference"
                Some(Scan.lastIndex m + 1)
            | None ->
                addOpener "[" pos pos
                addMatch pos pos "str"
                Some(pos + 1)

        | ']' ->
            match openers.TryGetValue "[" with
            | true, stack when stack.Count > 0 ->
                let opener = stack.[stack.Count - 1]
                if opener.Annot = "reference_link" then
                    let isImage =
                        boundedFind reBang (opener.Start - 1) endPos |> Option.isSome
                        && boundedFind reBackslash (opener.Start - 2) endPos |> Option.isNone
                    if isImage then
                        addMatch (opener.Start - 1) (opener.Start - 1) "image_marker"
                        addMatch opener.Start opener.Stop "+imagetext"
                        addMatch opener.SubStart opener.SubStart "-imagetext"
                    else
                        addMatch opener.Start opener.Stop "+linktext"
                        addMatch opener.SubStart opener.SubStart "-linktext"
                    addMatch opener.SubStop opener.SubStop "+reference"
                    addMatch pos pos "-reference"
                    strMatches (opener.SubStop + 1) (pos - 1)
                    clearOpeners opener.Start pos
                    Some(pos + 1)
                elif boundedFind reOpenBracket (pos + 1) endPos |> Option.isSome then
                    opener.Annot <- "reference_link"
                    opener.SubStart <- pos
                    opener.SubStop <- pos + 1
                    addMatch pos (pos + 1) "str"
                    clearOpeners (opener.Start + 1) (pos - 1)
                    Some(pos + 2)
                elif boundedFind reOpenParen (pos + 1) endPos |> Option.isSome then
                    openers.["("] <- ResizeArray<Opener>()
                    opener.Annot <- "explicit_link"
                    opener.SubStart <- pos
                    opener.SubStop <- pos + 1
                    destination <- true
                    addMatch pos (pos + 1) "str"
                    clearOpeners (opener.Start + 1) (pos - 1)
                    Some(pos + 2)
                elif boundedFind reOpenBrace (pos + 1) endPos |> Option.isSome then
                    addMatch opener.Start opener.Stop "+span"
                    addMatch pos pos "-span"
                    clearOpeners opener.Start pos
                    Some(pos + 1)
                else None
            | _ -> None

        | '(' ->
            if not destination then None
            else
                addOpener "(" pos pos
                addMatch pos pos "str"
                Some(pos + 1)

        | ')' ->
            if not destination then None
            else
                match openers.TryGetValue "(" with
                | true, parens when parens.Count > 0 && parens.[parens.Count - 1].Start >= 0 ->
                    parens.RemoveAt(parens.Count - 1)
                    addMatch pos pos "str"
                    Some(pos + 1)
                | _ ->
                    match openers.TryGetValue "[" with
                    | true, stack when stack.Count > 0 && stack.[stack.Count - 1].Annot = "explicit_link" ->
                        let opener = stack.[stack.Count - 1]
                        let isImage =
                            boundedFind reBang (opener.Start - 1) endPos |> Option.isSome
                            && boundedFind reBackslash (opener.Start - 2) endPos |> Option.isNone
                        if isImage then
                            addMatch (opener.Start - 1) (opener.Start - 1) "image_marker"
                            addMatch opener.Start opener.Stop "+imagetext"
                            addMatch opener.SubStart opener.SubStart "-imagetext"
                        else
                            addMatch opener.Start opener.Stop "+linktext"
                            addMatch opener.SubStart opener.SubStart "-linktext"
                        addMatch opener.SubStop opener.SubStop "+destination"
                        addMatch pos pos "-destination"
                        destination <- false
                        strMatches (opener.SubStop + 1) (pos - 1)
                        clearOpeners opener.Start pos
                        Some(pos + 1)
                    | _ -> None

        | '_' -> betweenMatched "_" "emph" "str" None pos endPos
        | '*' -> betweenMatched "*" "strong" "str" None pos endPos

        | '{' ->
            if boundedFind reOpenMarker (pos + 1) endPos |> Option.isSome then
                addMatch pos pos "open_marker"
                Some(pos + 1)
            elif allowAttributes then
                attributeParser <- AttributeParser.Parser(subject)
                attributeStart <- pos
                attributeSlices <- ResizeArray<int * int>()
                Some(pos)
            else
                addMatch pos pos "str"
                Some(pos + 1)

        | ':' ->
            match boundedFind reSymbol pos endPos with
            | Some m ->
                addMatch m.Index (Scan.lastIndex m) "symbol"
                Some(Scan.lastIndex m + 1)
            | None ->
                addMatch pos pos "str"
                Some(pos + 1)

        | '+' ->
            betweenMatched "+" "insert" "str"
                (Some(fun p ->
                    Scan.matchAt reOpenBrace subject (p - 1) |> Option.isSome
                    || Scan.matchAt (Scan.anchor "\\}") subject (p + 1) |> Option.isSome)) pos endPos

        | '=' ->
            betweenMatched "=" "mark" "str"
                (Some(fun p ->
                    Scan.matchAt reOpenBrace subject (p - 1) |> Option.isSome
                    || Scan.matchAt (Scan.anchor "\\}") subject (p + 1) |> Option.isSome)) pos endPos

        | '\'' ->
            betweenMatched "'" "single_quoted" "right_single_quote"
                (Some(fun p ->
                    p = 0
                    || Scan.matchAt reSingleQuoteOpen subject (p - 1) |> Option.isSome)) pos endPos

        | '"' -> betweenMatched "\"" "double_quoted" "left_double_quote" None pos endPos

        | '-' ->
            if Scan.byteAt subject (pos - 1) = 123 || Scan.byteAt subject (pos + 1) = 125 then
                betweenMatched "-" "delete" "str"
                    (Some(fun p ->
                        Scan.matchAt reOpenBrace subject (p - 1) |> Option.isSome
                        || Scan.matchAt (Scan.anchor "\\}") subject (p + 1) |> Option.isSome)) pos endPos
            else
                let mutable p = pos
                let mutable ep = match Scan.matchAt reDashes subject pos with
                                 | Some m -> Scan.lastIndex m
                                 | None -> pos - 1
                if endPos < ep then ep <- endPos
                let mutable hyphens = 1 + ep - pos
                if Scan.byteAt subject (ep + 1) = 125 then hyphens <- hyphens - 1
                if hyphens = 0 then
                    // '-' immediately followed by '}' — keep it literal.
                    addMatch p (p + 1) "str"
                    Some(p + 2)
                else
                    let allEm = hyphens % 3 = 0
                    let allEn = hyphens % 2 = 0
                    while hyphens > 0 do
                        if allEm then
                            addMatch p (p + 2) "em_dash"
                            p <- p + 3
                            hyphens <- hyphens - 3
                        elif allEn then
                            addMatch p (p + 1) "en_dash"
                            p <- p + 2
                            hyphens <- hyphens - 2
                        elif hyphens >= 3 && (hyphens % 2 <> 0 || hyphens > 4) then
                            addMatch p (p + 2) "em_dash"
                            p <- p + 3
                            hyphens <- hyphens - 3
                        elif hyphens >= 2 then
                            addMatch p (p + 1) "en_dash"
                            p <- p + 2
                            hyphens <- hyphens - 2
                        else
                            addMatch p p "str"
                            p <- p + 1
                            hyphens <- hyphens - 1
                    Some p

        | '.' ->
            match boundedFind reEllipses (pos + 1) endPos with
            | Some _ ->
                addMatch pos (pos + 2) "ellipses"
                Some(pos + 3)
            | None -> None

        | _ -> None

    // ── Public-ish members ───────────────────────────────────────

    member _.LastPos = lastPos

    member _.InVerbatim() = verbatim > 0

    member internal this.ReparseAttributes() =
        let slices = attributeSlices
        if not (isNull slices) then
            allowAttributes <- false
            attributeParser <- null
            attributeStart <- -1
            for (a, b) in slices do
                this.Feed(a, b)
            allowAttributes <- true
            attributeSlices <- null

    /// Re-parse the given slices as regular inline content (used when an
    /// attribute block turns out not to be one).
    member internal this.LoadAttributeSlices(slices: ResizeArray<int * int>) =
        attributeSlices <- ResizeArray<int * int>(slices)
        this.ReparseAttributes()

    /// Feed the slice `[startPos, endPos]` (inclusive) into the parser.
    member this.Feed(startPos: int, endPos: int) =
        if firstPos < 0 || startPos < firstPos then firstPos <- startPos
        if lastPos < 0 || endPos > lastPos then lastPos <- endPos
        let mutable pos = startPos
        while pos <= endPos do
            if not (isNull attributeParser) then
                let sp = pos
                let ep2 =
                    match Scan.findFrom reSpecial subject pos with
                    | Some m when m.Index <= endPos -> m.Index
                    | _ -> endPos
                let status, ep = attributeParser.Feed(sp, ep2)
                match status with
                | AttributeStatus.Done ->
                    addMatch attributeStart attributeStart "+attributes"
                    addMatch ep ep "-attributes"
                    for m in attributeParser.GetMatches() do
                        addMatch m.Start m.Stop m.Annot
                    attributeParser <- null
                    attributeStart <- -1
                    attributeSlices <- null
                    pos <- ep + 1
                | AttributeStatus.Fail ->
                    this.ReparseAttributes()
                    pos <- sp
                | AttributeStatus.Continue ->
                    if isNull attributeSlices then attributeSlices <- ResizeArray<int * int>()
                    attributeSlices.Add(sp, ep)
                    pos <- ep + 1
            else
                let newPos =
                    match Scan.findFrom reSpecial subject pos with
                    | Some m when m.Index <= endPos -> m.Index
                    | _ -> endPos + 1
                let mutable skip = false
                if newPos > pos then
                    addMatch pos (newPos - 1) "str"
                    pos <- newPos
                    if pos > endPos then skip <- true
                if not skip then
                    let c = Scan.byteAt subject pos
                    if c = 13 || c = 10 then
                        if c = 13 && Scan.matchAt (Scan.anchor "\\n") subject (pos + 1) |> Option.isSome then
                            addMatch pos (pos + 1) "softbreak"
                            pos <- pos + 2
                        else
                            addMatch pos pos "softbreak"
                            pos <- pos + 1
                    elif verbatim > 0 then
                        if c = 96 then
                            let endChar =
                                match Scan.matchAt reBackticks subject pos with
                                | Some m -> Scan.lastIndex m
                                | None -> -1
                            if endChar >= pos && endChar - pos + 1 = verbatim then
                                let rawAttr =
                                    match Scan.matchAt reRawAttribute subject (endChar + 1) with
                                    | Some m when Scan.lastIndex m <= endPos -> Some m
                                    | _ -> None
                                match rawAttr with
                                | Some m when verbatimType = "verbatim" ->
                                    addMatch pos endChar ("-" + verbatimType)
                                    addMatch m.Index (Scan.lastIndex m) "raw_format"
                                    pos <- Scan.lastIndex m + 1
                                | _ ->
                                    addMatch pos endChar ("-" + verbatimType)
                                    pos <- endChar + 1
                                verbatim <- 0
                                verbatimType <- null
                            else
                                let endc = if endChar >= pos then endChar else endPos
                                addMatch pos endc "str"
                                pos <- endc + 1
                        else
                            addMatch pos pos "str"
                            pos <- pos + 1
                    else
                        let ch = Scan.charAt subject pos
                        match matcher ch pos endPos with
                        | Some next -> pos <- next
                        | None ->
                            addMatch pos pos "str"
                            pos <- pos + 1

    /// Return the sorted, consolidated matches for the fed region.
    member this.GetMatches() =
        if not (isNull attributeParser) then this.ReparseAttributes()
        let sorted = ResizeArray<InlineMatch>()
        let mutable lastStart, lastStop, lastAnnot = -1, -1, null
        for i in firstPos .. lastPos do
            match matches.TryGetValue i with
            | true, m ->
                if m.Annot = "str" && lastAnnot = "str" && lastStop + 1 = m.Start then
                    sorted.[sorted.Count - 1] <- { Start = lastStart; Stop = m.Stop; Annot = "str" }
                    lastStop <- m.Stop
                else
                    sorted.Add m
                    lastStart <- m.Start
                    lastStop <- m.Stop
                    lastAnnot <- m.Annot
            | _ -> ()

        if sorted.Count > 0 then
            if sorted.[sorted.Count - 1].Annot = "softbreak" then
                sorted.RemoveAt(sorted.Count - 1)
            if sorted.Count > 0 then
                let last = sorted.[sorted.Count - 1]
                if last.Annot = "str" && Scan.byteAt subject last.Stop = 32 then
                    let mutable ep = last.Stop
                    while ep > last.Start && Scan.byteAt subject ep = 32 do
                        ep <- ep - 1
                    sorted.[sorted.Count - 1] <- { last with Stop = ep }
                if verbatim > 0 then
                    let lastPos = sorted.[sorted.Count - 1].Stop
                    warn { Position = lastPos; Message = "Unclosed verbatim" }
                    sorted.Add { Start = lastPos; Stop = lastPos; Annot = "-" + verbatimType }
        sorted
