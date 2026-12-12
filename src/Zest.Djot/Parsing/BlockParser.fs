namespace Zest.Djot.Parsing

open System
open System.Collections.Generic
open System.Text.RegularExpressions
open Zest.Djot.Model
open Zest.Djot.Primitives

// ============================================================
// Block parser
// ============================================================
// Turns a djot source string into the stream of annotated events that the
// AST builder consumes: `+para` / `-para`, `str`, `+list_item|-`, `blankline`
// and so on. The structure is a line-oriented loop over container specs; a
// stack of open containers decides which spec continues on each line.
//
// This is a direct port of `djot/block.lua`, including the streaming event
// order, so `Djot.parseEvents` is comparable with the reference CLI's `-m`.

// The parser keeps a mutable cursor and container stack: it is a line-oriented
// streaming scanner and the reference implementation's state machine, so the
// hot path mutates in place instead of allocating a new state per line.
type internal ContentKind =
    | CkNone
    | CkBlock
    | CkInline
    | CkText
    | CkCells
    | CkAttributes

type internal BlockSpec =
    { Name: string
      IsPara: bool
      Content: ContentKind
      Open: BlockParser -> BlockSpec -> bool
      Continue: BlockParser -> Container -> bool
      Close: BlockParser -> Container -> unit }

and internal Container(spec: BlockSpec) =
    member val Spec = spec
    member val Indent = 0 with get, set
    member val Inline: InlineParser = null with get, set
    member val NoteLabel: string = null with get, set
    member val Level = 0 with get, set
    member val Border: string = null with get, set
    member val EndFenceSp = -1 with get, set
    member val EndFenceEp = -1 with get, set
    member val FenceLength = 0 with get, set
    member val StartPos = -1 with get, set
    member val Slices = ResizeArray<int * int>()
    member val AttributeParser: AttributeParser.Parser = null with get, set
    member val Status = AttributeStatus.Continue with get, set

and internal BlockParser(subject: string, warn: (Warning -> unit) option) =

    let warn = defaultArg warn (fun _ -> ())
    let subject =
        if subject.EndsWith("\n", StringComparison.Ordinal) || subject.EndsWith("\r", StringComparison.Ordinal)
        then subject
        else subject + "\n"

    let matches = ResizeArray<Event>()
    let containers = ResizeArray<Container>()

    let mutable indent = 0
    let mutable startLine = 0
    let mutable startEol = 0
    let mutable endEol = 0
    let mutable pos = 0
    let mutable lastMatchedContainer = 0
    let mutable finishedLine = false
    let mutable specList: ResizeArray<BlockSpec> = null

    // ── Patterns ─────────────────────────────────────────────────
    static let reNonSpaceTab = Scan.compiled "[^ \t]"
    static let reNonSpace = Scan.anchor "[^ \t\n\r\f\v]"
    static let reNonSpaceAny = Scan.compiled "[^ \t\n\r\f\v]"
    static let reEol = Scan.compiled "\\r?\\n"
    static let reAtEol = Scan.anchor "\\r?\\n"
    static let reWordSpace = Scan.anchor "[A-Za-z]+[ \t\n\r\f\v]"
    static let reCaption = Scan.anchor "\\^[ \t]+"
    static let reBlockquote = Scan.anchor ">[ \t\n\r\f\v]"
    static let reFootnote = Scan.anchor "\\[\\^([^\\]]+)\\]:[ \t\n\r\f\v]"
    static let reThematic = Scan.anchor "[-*][ \t]*[-*][ \t]*[-*][-* \t]*\\r?\\n"
    static let reTask = Scan.anchor "[*+-] \\[[Xx ]\\][ \t\n\r\f\v]"
    static let reRefOpen = Scan.anchor "\\[([^\\]\\r\\n]*)\\]:[ \t]*([^ \t\n\r\f\v]*)"
    static let reRefContinue = Scan.anchor "([^ \t\n\r\f\v]+)"
    static let reHeadingOpen = Scan.anchor "#+"
    static let reHeadingContinue = Scan.anchor "#+[ \t\n\r\f\v]"
    static let reWhite = Scan.anchor "[ \t\n\r\f\v]"
    static let reDivFence = Scan.anchor "(:{3,})[ \t]*"
    static let reDivClose = Scan.anchor "(:{3,})[ \t]*\\r?\\n"
    static let reDivClass = Scan.anchor "[A-Za-z0-9_-]*"
    static let reDivEol = Scan.anchor "[ \t]*\\r?\\n"
    static let reTableRow = Scan.anchor "\\|[^\\r\\n]*\\|"
    static let reTableEol = Scan.anchor "[ \t]*\\r?\\n"
    static let reSeparator = Scan.anchor "(:?)-+(:?)([ \t]*\\|[ \t]*)"
    static let reCellStart = Scan.anchor "[^|\\r\\n]*\\|"
    static let reBlockAttrStart = Scan.anchor "\\{"

    // List-marker patterns, tried in the reference implementation's order.
    static let listPatterns =
        [| Scan.anchor "[-*+:][ \t\n\r\f\v]"
           Scan.anchor "[0-9]+[.)][ \t\n\r\f\v]"
           Scan.anchor "\\([0-9]+\\)[ \t\n\r\f\v]"
           Scan.anchor "[ivxlcdmIVXLCDM]+[.)][ \t\n\r\f\v]"
           Scan.anchor "\\([ivxlcdmIVXLCDM]+\\)[ \t\n\r\f\v]"
           Scan.anchor "[A-Za-z][.)][ \t\n\r\f\v]"
           Scan.anchor "\\([A-Za-z]\\)[ \t\n\r\f\v]" |]

    // ── Small helpers ────────────────────────────────────────────
    let addMatch (s: int) (e: int) (annot: string) =
        matches.Add { Start = s; Stop = e; Annot = annot }

    let popContainer () =
        if containers.Count > 0 then containers.RemoveAt(containers.Count - 1)

    let findAt (re: Regex) = Scan.matchAt re subject pos

    let findFromPos (re: Regex) = Scan.findFrom re subject pos

    let skipSpace () =
        match Scan.findFrom reNonSpaceTab subject pos with
        | Some m ->
            indent <- m.Index - startLine
            pos <- m.Index
        | None -> ()

    let getInlineMatches () =
        if containers.Count > 0 then
            let inlineParser = containers.[containers.Count - 1].Inline
            if not (isNull inlineParser) then
                for m in inlineParser.GetMatches() do
                    addMatch m.Start m.Stop m.Annot

    let getEol () =
        match Scan.findFrom reEol subject pos with
        | Some m ->
            startEol <- m.Index
            endEol <- Scan.lastIndex m
        | None ->
            startEol <- subject.Length - 1
            endEol <- subject.Length - 1

    // ── Table row parsing ────────────────────────────────────────
    let parseTableRow (sp: int) (ep: int) : bool =
        let origMatches = matches.Count
        let startPos = pos
        addMatch sp sp "+row"
        pos <-
            match Scan.findFrom reNonSpaceAny subject (sp + 1) with
            | Some m -> m.Index
            | None -> sp + 1
        let seps = ResizeArray<int * int * string>()
        let mutable p = pos
        let mutable sepFound = false
        let mutable searching = true
        while searching && not sepFound do
            match Scan.matchAt reSeparator subject p with
            | Some m ->
                let left = m.Groups.[1].Value
                let right = m.Groups.[2].Value
                let trailing = m.Groups.[3].Value
                let st =
                    if left.Length > 0 && right.Length > 0 then "separator_center"
                    elif right.Length > 0 then "separator_right"
                    elif left.Length > 0 then "separator_left"
                    else "separator_default"
                seps.Add((m.Index, Scan.lastIndex m - trailing.Length, st))
                p <- Scan.lastIndex m + 1
                if p = startEol then sepFound <- true
            | None -> searching <- false

        if sepFound && seps.Count > 0 then
            for (a, b, st) in seps do addMatch a b st
            addMatch (startEol - 1) (startEol - 1) "-row"
            pos <- startEol
            finishedLine <- true
            true
        else
            let mutable inlineParser = InlineParser(subject, Some warn)
            addMatch sp sp "+cell"
            let mutable completeCell = false
            let mutable stopLoop = false
            while pos <= ep && not stopLoop do
                // Feed inline content until an unescaped `|` outside verbatim
                // content closes the cell.
                let mutable bar = -1
                let mutable scanning = true
                while scanning do
                    match Scan.matchAt reCellStart subject pos with
                    | None -> scanning <- false
                    | Some m ->
                        let candidate = Scan.lastIndex m
                        if Scan.charAt subject (candidate - 1) = '\\' then
                            inlineParser.Feed(pos, candidate)
                            pos <- candidate + 1
                        else
                            inlineParser.Feed(pos, candidate - 1)
                            if inlineParser.InVerbatim() then
                                inlineParser.Feed(candidate, candidate)
                                pos <- candidate + 1
                            else
                                pos <- candidate + 1
                                bar <- candidate
                                scanning <- false

                if bar < 0 then
                    completeCell <- false
                    stopLoop <- true
                else
                    completeCell <- true
                    let cellMatches = Seq.toArray (inlineParser.GetMatches())
                    for i in 0 .. cellMatches.Length - 1 do
                        let m = cellMatches.[i]
                        let mutable e = m.Stop
                        if i = cellMatches.Length - 1 && m.Annot = "str" then
                            while Scan.byteAt subject e = 32 && e >= m.Start do
                                e <- e - 1
                        addMatch m.Start e m.Annot
                    addMatch bar bar "-cell"
                    if bar < ep then
                        inlineParser <- InlineParser(subject, Some warn)
                        addMatch bar bar "+cell"
                        pos <-
                            match Scan.findFrom reNonSpaceAny subject pos with
                            | Some m -> m.Index
                            | None -> pos

            if not completeCell then
                pos <- startPos
                if matches.Count > origMatches then
                    matches.RemoveRange(origMatches, matches.Count - origMatches)
                false
            else
                addMatch pos pos "-row"
                pos <- startEol
                finishedLine <- true
                true

    // ── List helpers ─────────────────────────────────────────────
    let replaceAll (re: Regex) (replacement: string) (s: string) = re.Replace(s, replacement)

    let getListStyles (marker: string) : ResizeArray<string> =
        let result = ResizeArray<string>()
        if marker = "+" || marker = "-" || marker = "*" || marker = ":" then result.Add marker
        elif Scan.matchAt (Scan.anchor "[*+-] \\[[Xx ]\\]") marker 0 |> Option.isSome then result.Add "X"
        elif Scan.matchAt (Scan.anchor "\\(?[0-9]+[).]") marker 0 |> Option.isSome then
            result.Add(replaceAll (Regex("[0-9]+")) "1" marker)
        elif Scan.matchAt (Scan.anchor "\\(?[ivxlcdm][).]") marker 0 |> Option.isSome then
            result.Add(replaceAll (Regex("[A-Za-z]+")) "i" marker)
            result.Add(replaceAll (Regex("[A-Za-z]+")) "a" marker)
        elif Scan.matchAt (Scan.anchor "\\(?[IVXLCDM][).]") marker 0 |> Option.isSome then
            result.Add(replaceAll (Regex("[A-Za-z]+")) "I" marker)
            result.Add(replaceAll (Regex("[A-Za-z]+")) "A" marker)
        elif Scan.matchAt (Scan.anchor "\\(?[a-z][).]") marker 0 |> Option.isSome then
            result.Add(replaceAll (Regex("[a-z]")) "a" marker)
        elif Scan.matchAt (Scan.anchor "\\(?[A-Z][).]") marker 0 |> Option.isSome then
            result.Add(replaceAll (Regex("[A-Z]")) "A" marker)
        elif Scan.matchAt (Scan.anchor "\\(?[ivxlcdm]+[).]") marker 0 |> Option.isSome then
            result.Add(replaceAll (Regex("[A-Za-z]+")) "i" marker)
        elif Scan.matchAt (Scan.anchor "\\(?[IVXLCDM]+[).]") marker 0 |> Option.isSome then
            result.Add(replaceAll (Regex("[A-Za-z]+")) "I" marker)
        result

    // ── Specs ────────────────────────────────────────────────────
    member private this.AddMatch(s: int, e: int, annot: string) = addMatch s e annot
    member private this.PopContainer() = popContainer ()
    member private this.GetInlineMatches() = getInlineMatches ()
    member private this.GetListStyles(marker: string) = getListStyles marker
    member private this.ParseTableRow(sp: int, ep: int) = parseTableRow sp ep

    member internal this.Subject = subject
    member internal this.Warn = warn
    member internal this.Indent
        with get () = indent
        and set v = indent <- v
    member internal this.StartLine
        with get () = startLine
        and set v = startLine <- v
    member internal this.StartEol
        with get () = startEol
        and set v = startEol <- v
    member internal this.EndEol
        with get () = endEol
        and set v = endEol <- v
    member internal this.Pos
        with get () = pos
        and set v = pos <- v
    member internal this.LastMatched
        with get () = lastMatchedContainer
        and set v = lastMatchedContainer <- v
    member internal this.FinishedLine
        with get () = finishedLine
        and set v = finishedLine <- v
    member internal this.Events = matches
    member internal this.OpenContainers = containers
    member internal this.SpecList
        with get () = specList
        and set v = specList <- v

    member private this.FindAt(re: Regex) = findAt re
    member private this.SkipSpace() = skipSpace ()

    /// Push a container onto the stack, closing any containers that cannot
    /// contain it (either below the last matched container or not block-level).
    member private this.AddContainer(c: Container) =
        while containers.Count > lastMatchedContainer
              || (containers.Count > 0 && containers.[containers.Count - 1].Spec.Content <> CkBlock) do
            let tip = containers.[containers.Count - 1]
            tip.Spec.Close this tip
        containers.Add c

    member private this.Specs() : ResizeArray<BlockSpec> =
        let specs = ResizeArray<BlockSpec>()

        // para
        specs.Add
            { Name = "para"
              IsPara = true
              Content = CkInline
              Continue = (fun p _ -> p.FindAt reNonSpace |> Option.isSome)
              Open =
                (fun p spec ->
                    let container = Container(spec)
                    container.Inline <- InlineParser(subject, Some warn)
                    p.AddContainer container
                    p.AddMatch(p.Pos, p.Pos, "+para")
                    true)
              Close =
                (fun p c ->
                    p.GetInlineMatches()
                    let last =
                        if matches.Count > 0 then matches.[matches.Count - 1]
                        else { Start = p.Pos; Stop = p.Pos; Annot = "" }
                    p.AddMatch(last.Stop + 1, last.Stop + 1, "-para")
                    p.PopContainer()) }

        // caption
        specs.Add
            { Name = "caption"
              IsPara = false
              Content = CkInline
              Continue = (fun p _ -> p.FindAt reNonSpace |> Option.isSome)
              Open =
                (fun p spec ->
                    match Scan.matchAt reCaption subject p.Pos with
                    | Some m ->
                        p.Pos <- Scan.lastIndex m + 1
                        let container = Container(spec)
                        container.Inline <- InlineParser(subject, Some warn)
                        p.AddContainer container
                        p.AddMatch(p.Pos, p.Pos, "+caption")
                        true
                    | None -> false)
              Close =
                (fun p _ ->
                    p.GetInlineMatches()
                    p.AddMatch(p.Pos - 1, p.Pos - 1, "-caption")
                    p.PopContainer()) }

        // blockquote
        specs.Add
            { Name = "blockquote"
              IsPara = false
              Content = CkBlock
              Continue =
                (fun p _ ->
                    match Scan.matchAt reBlockquote subject p.Pos with
                    | Some _ ->
                        p.Pos <- p.Pos + 1
                        true
                    | None -> false)
              Open =
                (fun p spec ->
                    match Scan.matchAt reBlockquote subject p.Pos with
                    | Some _ ->
                        p.AddContainer(Container(spec))
                        p.AddMatch(p.Pos, p.Pos, "+blockquote")
                        p.Pos <- p.Pos + 1
                        true
                    | None -> false)
              Close =
                (fun p _ ->
                    p.AddMatch(p.Pos, p.Pos, "-blockquote")
                    p.PopContainer()) }

        // footnote
        specs.Add
            { Name = "footnote"
              IsPara = false
              Content = CkBlock
              Continue =
                (fun p c ->
                    (p.Indent > c.Indent) || (p.FindAt reAtEol |> Option.isSome))
              Open =
                (fun p spec ->
                    match Scan.matchAt reFootnote subject p.Pos with
                    | Some m ->
                        let sp = m.Index
                        let ep = Scan.lastIndex m
                        let label = m.Groups.[1].Value
                        let container = Container(spec)
                        container.NoteLabel <- label
                        container.Indent <- p.Indent
                        p.AddContainer container
                        p.AddMatch(sp, sp, "+footnote")
                        p.AddMatch(sp + 2, ep - 3, "note_label")
                        p.Pos <- ep
                        true
                    | None -> false)
              Close =
                (fun p _ ->
                    p.AddMatch(p.Pos, p.Pos, "-footnote")
                    p.PopContainer()) }

        // thematic_break
        specs.Add
            { Name = "thematic_break"
              IsPara = false
              Content = CkNone
              Continue = (fun _ _ -> false)
              Open =
                (fun p spec ->
                    match Scan.matchAt reThematic subject p.Pos with
                    | Some m ->
                        p.AddContainer(Container(spec))
                        p.AddMatch(m.Index, Scan.lastIndex m, "thematic_break")
                        p.Pos <- Scan.lastIndex m
                        true
                    | None -> false)
              Close = (fun p _ -> p.PopContainer()) }

        // list_item
        specs.Add
            { Name = "list_item"
              IsPara = false
              Content = CkBlock
              Continue =
                (fun p c ->
                    (p.Indent > c.Indent) || (p.FindAt reAtEol |> Option.isSome))
              Open =
                (fun p spec ->
                    let mutable found = None
                    for re in listPatterns do
                        if found.IsNone then
                            match Scan.matchAt re subject p.Pos with
                            | Some m -> found <- Some m
                            | None -> ()
                    match found with
                    | None -> false
                    | Some m ->
                        let sp = m.Index
                        let ep = Scan.lastIndex m
                        let mutable marker = Scan.sub subject sp (ep - 1)
                        let mutable checkbox = null
                        match Scan.matchAt reTask subject p.Pos with
                        | Some _ ->
                            marker <- Scan.sub subject sp (sp + 4)
                            checkbox <- Scan.sub subject (sp + 3) (sp + 3)
                        | None -> ()
                        let styles = p.GetListStyles marker
                        if styles.Count = 0 then false
                        else
                            let container = Container(spec)
                            container.Indent <- p.Indent
                            p.AddContainer container
                            let mutable annot = "+list_item"
                            for style in styles do annot <- annot + "|" + style
                            p.AddMatch(sp, ep - 1, annot)
                            p.Pos <- ep
                            if not (isNull checkbox) then
                                if checkbox = " " then p.AddMatch(sp + 2, sp + 4, "checkbox_unchecked")
                                else p.AddMatch(sp + 2, sp + 4, "checkbox_checked")
                                p.Pos <- sp + 5
                            true)
              Close =
                (fun p _ ->
                    p.AddMatch(p.Pos, p.Pos, "-list_item")
                    p.PopContainer()) }

        // reference_definition
        specs.Add
            { Name = "reference_definition"
              IsPara = false
              Content = CkNone
              Continue =
                (fun p c ->
                    if c.Indent >= p.Indent then false
                    else
                        match Scan.matchAt reRefContinue subject p.Pos with
                        | Some m when p.StartEol = Scan.lastIndex m + 1 ->
                            let rest = m.Value
                            p.AddMatch(Scan.lastIndex m - rest.Length + 1, Scan.lastIndex m, "reference_value")
                            p.Pos <- Scan.lastIndex m + 1
                            true
                        | _ -> false)
              Open =
                (fun p spec ->
                    match Scan.matchAt reRefOpen subject p.Pos with
                    | Some m when p.StartEol = Scan.lastIndex m + 1 ->
                        let sp = m.Index
                        let ep = Scan.lastIndex m
                        let label = m.Groups.[1].Value
                        let rest = m.Groups.[2].Value
                        let container = Container(spec)
                        container.Indent <- p.Indent
                        p.AddContainer container
                        p.AddMatch(sp, sp, "+reference_definition")
                        p.AddMatch(sp, sp + label.Length + 1, "reference_key")
                        if rest.Length > 0 then
                            p.AddMatch(ep - rest.Length + 1, ep, "reference_value")
                        p.Pos <- ep + 1
                        true
                    | _ -> false)
              Close =
                (fun p _ ->
                    p.AddMatch(p.Pos, p.Pos, "-reference_definition")
                    p.PopContainer()) }

        // heading
        specs.Add
            { Name = "heading"
              IsPara = false
              Content = CkInline
              Continue =
                (fun p c ->
                    match Scan.matchAt reHeadingContinue subject p.Pos with
                    | Some m when c.Level = Scan.lastIndex m - m.Index ->
                        p.Pos <- Scan.lastIndex m
                        true
                    | _ -> false)
              Open =
                (fun p spec ->
                    match Scan.matchAt reHeadingOpen subject p.Pos with
                    | Some m when Scan.matchAt reWhite subject (Scan.lastIndex m + 1) |> Option.isSome ->
                        let sp = m.Index
                        let ep = Scan.lastIndex m
                        let container = Container(spec)
                        container.Level <- ep - sp + 1
                        container.Inline <- InlineParser(subject, Some warn)
                        p.AddContainer container
                        p.AddMatch(sp, ep, "+heading")
                        p.Pos <- ep + 1
                        true
                    | _ -> false)
              Close =
                (fun p _ ->
                    p.GetInlineMatches()
                    let last =
                        if matches.Count > 0 then matches.[matches.Count - 1]
                        else { Start = p.Pos; Stop = p.Pos; Annot = "" }
                    p.AddMatch(last.Stop + 1, last.Stop + 1, "-heading")
                    p.PopContainer()) }

        // code_block
        specs.Add
            { Name = "code_block"
              IsPara = false
              Content = CkText
              Continue =
                (fun p c ->
                    let ch = c.Border.[0]
                    let re = Regex("\\G(" + Regex.Escape(c.Border) + Regex.Escape(string ch) + "*)[ \t]*\\r?\\n",
                                   RegexOptions.CultureInvariant)
                    match Scan.matchAt re subject p.Pos with
                    | Some m ->
                        c.EndFenceSp <- m.Index
                        c.EndFenceEp <- m.Index + m.Groups.[1].Length - 1
                        p.Pos <- Scan.lastIndex m
                        p.FinishedLine <- true
                        false
                    | None -> true)
              Open =
                (fun p spec ->
                    let mutable found = None
                    for re in [| Scan.anchor "(~{3,})([ \t]*)([^ \t\n\r\f\v]*)[ \t]*\\r?\\n"
                                 Scan.anchor "(`{3,})([ \t]*)([^ \t\n\r\f\v`]*)[ \t]*\\r?\\n" |] do
                        if found.IsNone then
                            match Scan.matchAt re subject p.Pos with
                            | Some m -> found <- Some m
                            | None -> ()
                    match found with
                    | None -> false
                    | Some m ->
                        let sp = m.Index
                        let ep = Scan.lastIndex m
                        let border = m.Groups.[1].Value
                        let ws = m.Groups.[2].Value
                        let lang = m.Groups.[3].Value
                        let isRaw = lang.StartsWith("=", StringComparison.Ordinal)
                        let container = Container(spec)
                        container.Border <- border
                        container.Indent <- p.Indent
                        p.AddContainer container
                        p.AddMatch(sp, sp + border.Length - 1, "+code_block")
                        if lang.Length > 0 then
                            let langStart = sp + border.Length + ws.Length
                            if isRaw then p.AddMatch(langStart, langStart + lang.Length - 1, "raw_format")
                            else p.AddMatch(langStart, langStart + lang.Length - 1, "code_language")
                        p.Pos <- ep
                        p.FinishedLine <- true
                        true)
              Close =
                (fun p c ->
                    let sp = if c.EndFenceSp >= 0 then c.EndFenceSp else p.Pos
                    let ep = if c.EndFenceEp >= 0 then c.EndFenceEp else p.Pos
                    p.AddMatch(sp, ep, "-code_block")
                    if sp = ep then warn { Position = p.Pos; Message = "Unclosed code block" }
                    p.PopContainer()) }

        // fenced_div
        specs.Add
            { Name = "fenced_div"
              IsPara = false
              Content = CkBlock
              Continue =
                (fun p c ->
                    if containers.Count > 0 && containers.[containers.Count - 1].Spec.Name = "code_block" then true
                    else
                        match Scan.matchAt reDivClose subject p.Pos with
                        | Some m when m.Groups.[1].Length >= c.FenceLength ->
                            c.EndFenceSp <- m.Index
                            c.EndFenceEp <- m.Index + m.Groups.[1].Length - 1
                            p.Pos <- Scan.lastIndex m
                            false
                        | None -> true
                        | Some _ -> true)
              Open =
                (fun p spec ->
                    match Scan.matchAt reDivFence subject p.Pos with
                    | None -> false
                    | Some m1 ->
                        let ep1 = Scan.lastIndex m1
                        let classStart, classEnd =
                            match Scan.matchAt reDivClass subject (ep1 + 1) with
                            | Some c -> c.Index, Scan.lastIndex c
                            | None -> ep1 + 1, ep1
                        match Scan.matchAt reDivEol subject (classEnd + 1) with
                        | None -> false
                        | Some eol ->
                            let container = Container(spec)
                            container.FenceLength <- m1.Groups.[1].Length
                            p.AddContainer container
                            p.AddMatch(m1.Index, classEnd, "+div")
                            if classEnd >= classStart then p.AddMatch(classStart, classEnd, "class")
                            p.Pos <- Scan.lastIndex eol + 1
                            p.FinishedLine <- true
                            true)
              Close =
                (fun p c ->
                    let sp = if c.EndFenceSp >= 0 then c.EndFenceSp else p.Pos
                    let ep = if c.EndFenceEp >= 0 then c.EndFenceEp else p.Pos
                    p.AddMatch(sp, ep, "-div")
                    if sp = ep then warn { Position = p.Pos; Message = "Unclosed div" }
                    p.PopContainer()) }

        // table
        specs.Add
            { Name = "table"
              IsPara = false
              Content = CkCells
              Continue =
                (fun p _ ->
                    match Scan.matchAt reTableRow subject p.Pos with
                    | Some m ->
                        let sp = m.Index
                        let ep = Scan.lastIndex m
                        match Scan.matchAt reTableEol subject (ep + 1) with
                        | Some _ -> p.ParseTableRow(sp, ep)
                        | None -> false
                    | None -> false)
              Open =
                (fun p spec ->
                    match Scan.matchAt reTableRow subject p.Pos with
                    | Some m ->
                        let sp = m.Index
                        let ep = Scan.lastIndex m
                        let before = matches.Count
                        p.AddContainer(Container(spec))
                        p.AddMatch(sp, sp, "+table")
                        if p.ParseTableRow(sp, ep) then true
                        else
                            p.PopContainer()
                            if matches.Count > before then
                                matches.RemoveRange(before, matches.Count - before)
                            false
                    | None -> false)
              Close =
                (fun p _ ->
                    p.AddMatch(p.Pos, p.Pos, "-table")
                    p.PopContainer()) }

        // attributes
        specs.Add
            { Name = "attributes"
              IsPara = false
              Content = CkAttributes
              Open =
                (fun p spec ->
                    match Scan.matchAt reBlockAttrStart subject p.Pos with
                    | None -> false
                    | Some _ ->
                        let parser = AttributeParser.Parser(subject)
                        let status, ep = parser.Feed(p.Pos, p.EndEol)
                        if status = AttributeStatus.Fail || ep + 1 < p.EndEol then false
                        else
                            let container = Container(spec)
                            container.Status <- status
                            container.Indent <- p.Indent
                            container.StartPos <- p.Pos
                            container.AttributeParser <- parser
                            container.Slices.Add(p.Pos, p.EndEol)
                            p.AddContainer container
                            p.Pos <- p.StartEol
                            true)
              Continue =
                (fun p c ->
                    let mutable keepGoing = false
                    if p.Indent > c.Indent then
                        c.Slices.Add(p.Pos, p.EndEol)
                        let status, ep = c.AttributeParser.Feed(p.Pos, p.EndEol)
                        c.Status <- status
                        if status <> AttributeStatus.Fail || ep + 1 < p.EndEol then
                            p.Pos <- p.StartEol
                            keepGoing <- true
                    if keepGoing then true
                    elif c.Status = AttributeStatus.Done then false
                    else
                        // Attribute parsing failed: reparse the text as a
                        // paragraph, without consuming it as block attributes.
                        let paraSpec = p.SpecList.[0]
                        let para = Container(paraSpec)
                        para.Inline <- InlineParser(subject, Some warn)
                        p.AddMatch(c.StartPos, c.StartPos, "+para")
                        containers.[containers.Count - 1] <- para
                        para.Inline.LoadAttributeSlices(c.Slices)
                        p.Pos <- para.Inline.LastPos + 1
                        true)
              Close =
                (fun p c ->
                    let attrMatches = Seq.toArray (c.AttributeParser.GetMatches())
                    p.AddMatch(c.StartPos, c.StartPos, "+block_attributes")
                    for m in attrMatches do p.AddMatch(m.Start, m.Stop, m.Annot)
                    p.AddMatch(p.Pos, p.Pos, "-block_attributes")
                    p.PopContainer()) }

        specs

    // ── Event loop ───────────────────────────────────────────────
    member this.ParseEvents() : ResizeArray<Event> =
        let specs = this.Specs()
        this.SpecList <- specs
        let paraSpec = specs.[0]
        let subjectLen = subject.Length

        while pos < subjectLen do
            indent <- 0
            startLine <- pos
            finishedLine <- false
            getEol ()

            lastMatchedContainer <- 0
            let mutable idx = 0
            let mutable stop = false
            while idx < containers.Count && not stop do
                let container = containers.[idx]
                skipSpace ()
                if container.Spec.Continue this container then
                    lastMatchedContainer <- idx + 1
                    idx <- idx + 1
                else stop <- true

            if finishedLine then
                while containers.Count > lastMatchedContainer do
                    let c = containers.[containers.Count - 1]
                    c.Spec.Close this c

            if not finishedLine then
                skipSpace ()
                let mutable isBlank = pos = startEol
                let mutable newStarts = false
                let lastMatch = if lastMatchedContainer > 0 then Some containers.[lastMatchedContainer - 1] else None
                let mutable checkStarts =
                    not isBlank
                    && (lastMatch.IsNone || lastMatch.Value.Spec.Content = CkBlock)
                    && (Scan.matchAt reWordSpace subject pos |> Option.isNone)

                while checkStarts do
                    checkStarts <- false
                    let mutable opened = false
                    for spec in specs do
                        if not opened && not spec.IsPara then
                            if spec.Open this spec then
                                opened <- true
                                lastMatchedContainer <- containers.Count
                                if not finishedLine then
                                    skipSpace ()
                                    newStarts <- true
                                    checkStarts <- spec.Content = CkBlock

                if not finishedLine then
                    skipSpace ()
                    isBlank <- pos = startEol
                    let isLazy =
                        not isBlank
                        && not newStarts
                        && lastMatchedContainer < containers.Count
                        && containers.[containers.Count - 1].Spec.Content = CkInline
                    if not isLazy then
                        while containers.Count > 0 && containers.Count > lastMatchedContainer do
                            let c = containers.[containers.Count - 1]
                            c.Spec.Close this c

                    let mutable tip = if containers.Count > 0 then Some containers.[containers.Count - 1] else None

                    match tip with
                    | None ->
                        if isBlank then
                            if not newStarts then addMatch pos endEol "blankline"
                        else
                            paraSpec.Open this paraSpec |> ignore
                        tip <- if containers.Count > 0 then Some containers.[containers.Count - 1] else None
                    | Some t when t.Spec.Content = CkBlock ->
                        if isBlank then
                            if not newStarts then addMatch pos endEol "blankline"
                        else
                            paraSpec.Open this paraSpec |> ignore
                        tip <- if containers.Count > 0 then Some containers.[containers.Count - 1] else None
                    | _ -> ()

                    match tip with
                    | Some t when t.Spec.Content = CkText ->
                        let mutable startPos = pos
                        if t.Indent >= 0 && indent > t.Indent then startPos <- startPos - (indent - t.Indent)
                        addMatch startPos endEol "str"
                    | Some t when t.Spec.Content = CkInline ->
                        if not isBlank then t.Inline.Feed(pos, endEol)
                    | _ -> ()

            pos <- endEol + 1

        // Close unmatched containers.
        while containers.Count > 0 do
            let c = containers.[containers.Count - 1]
            c.Spec.Close this c

        matches
