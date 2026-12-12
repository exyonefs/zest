namespace Zest.Djot.Parsing

open System
open System.Collections.Generic
open System.Text.RegularExpressions
open Zest.Djot.Model
open Zest.Djot.Primitives

// ============================================================
// AST construction
// ============================================================
// Consumes the block/inline event stream and builds the document tree:
// tight/loose lists, definition lists, tables with alignment, block
// attributes, heading identifiers and sections, references and footnotes.
//
// Ported from `to_ast` in `djot/ast.lua`; the order of every mutation is
// preserved because later passes (sections, footnotes) depend on it.

// The tree is assembled by mutating nodes as their closing event arrives,
// mirroring the reference implementation; this keeps construction single-pass.
module internal AstBuilder =

    let private ignorable =
        HashSet<string>([| "image_marker"; "escape"; "blankline" |], StringComparer.Ordinal)

    let private blockTags =
        HashSet<string>(
            [| "heading"; "div"; "list"; "list_item"; "code_block"; "para"; "blockquote"
               "table"; "thematic_break"; "raw_block"; "reference_definition"; "footnote" |],
            StringComparer.Ordinal)

    let private romanDigits =
        dict [ 'i', 1; 'v', 5; 'x', 10; 'l', 50; 'c', 100; 'd', 500; 'm', 1000 ]

    let private romanToNumber (s: string) =
        let mutable total = 0
        let mutable prev = 0
        for i in s.Length - 1 .. -1 .. 0 do
            match romanDigits.TryGetValue(Char.ToLowerInvariant s.[i]) with
            | true, n ->
                if n < prev then total <- total - n else total <- total + n
                prev <- n
            | _ -> invalidArg "s" ("Encountered bad character in roman numeral " + s)
        total

    let private getListStart (marker: string) (style: string) =
        let numType = Scan.stripPunctuation style
        let s = Scan.stripPunctuation marker
        let parsed =
            match numType with
            | "1" ->
                match Int32.TryParse s with
                | true, n -> Some n
                | _ -> None
            | "A" -> if s.Length > 0 then Some(int s.[0] - int 'A' + 1) else None
            | "a" -> if s.Length > 0 then Some(int s.[0] - int 'a' + 1) else None
            | "I" | "i" -> Some(romanToNumber s)
            | _ -> None
        parsed

    /// Resolve the ambiguous list style to the highest-priority candidate.
    let private resolveStyle (list: Node) =
        let styles = list.Styles
        if not (isNull styles) && styles.Count > 0 then
            list.Style <- styles.[0]
        else
            list.Style <- null
        list.Styles <- null
        let marker = list.StartMarker
        list.StartMarker <- null
        match list.Style with
        | null -> list.Start <- Nullable()
        | style ->
            match getListStart marker style with
            | Some n -> list.Start <- Nullable n
            | None -> list.Start <- Nullable()

    let private makeSourcePosMap (input: string) =
        let n = input.Length
        let line = Array.zeroCreate<int> (n + 1)
        let col = Array.zeroCreate<int> (n + 1)
        let charPos = Array.zeroCreate<int> (n + 1)
        let mutable l = 1
        let mutable c = 0
        let mutable cp = 0
        let mutable i = 0
        while i < n do
            c <- c + 1
            cp <- cp + 1
            let isHighSurrogate = Char.IsHighSurrogate input.[i] && i + 1 < n
            line.[i] <- l
            col.[i] <- c
            charPos.[i] <- cp
            if isHighSurrogate then
                line.[i + 1] <- l
                col.[i + 1] <- c
                charPos.[i + 1] <- cp
                i <- i + 2
            else
                i <- i + 1
            if input.[i - 1] = '\n' then
                l <- l + 1
                c <- 0
        line.[n] <- l + 1
        col.[n] <- 1
        charPos.[n] <- cp + 1
        (line, col, charPos)

    /// Build an AST from a parser's event stream.
    let build (parser: BlockParser) (sourcePositions: bool) : Node =
        let subject = parser.Subject
        let warn = parser.Warn
        let sourceMap = if sourcePositions then Some(makeSourcePosMap subject) else None
        let references = SortedDictionary<string, Node>(StringComparer.Ordinal)
        let footnotes = SortedDictionary<string, Node>(StringComparer.Ordinal)
        let identifiers = HashSet<string>(StringComparer.Ordinal)

        let formatSourcePos (bytePos: int) =
            match sourceMap with
            | Some (line, col, charPos) ->
                String.Format("{0}:{1}:{2}", line.[bytePos], col.[bytePos], charPos.[bytePos])
            | None -> null

        let setStartPos (node: Node) (pos: int) =
            if sourcePositions then node.PosStart <- formatSourcePos pos

        let setEndPos (node: Node) (pos: int) =
            if sourcePositions && not (isNull node.PosStart) then
                node.PosEnd <- formatSourcePos pos

        let getIdentifier (s: string) =
            let stripped =
                s |> String.filter (fun ch ->
                        not ("[]~!@#$%^&*(){}`,.<>\\|=+/?".IndexOf ch >= 0))
            let trimmed = stripped.Trim([| ' '; '\t'; '\n'; '\r'; '\011'; '\012' |])
            let baseName = Regex.Replace(trimmed, "[ \t\n\r\f\v]+", "-")
            let mutable i = 0
            let mutable baseValue = baseName
            let mutable ident = baseValue
            while ident = "" || identifiers.Contains ident do
                i <- i + 1
                if baseValue = "" then baseValue <- "s"
                ident <- baseValue + "-" + string i
            identifiers.Add ident |> ignore
            ident

        let addChild (parent: Node) (child: Node) = parent.Children.Add child

        let mutable blockAttributes: ResizeArray<ResizeArray<Node>> = null

        let addBlockAttributes (node: Node) =
            let tag = let idx = node.Tag.IndexOf '|' in if idx >= 0 then node.Tag.Substring(0, idx) else node.Tag
            if not (isNull blockAttributes) && blockTags.Contains tag then
                for attrs in blockAttributes do
                    Node.insertAttributesFromNodes node attrs
                if not (isNull node.Attr) then
                    match Attributes.tryGet node.Attr "id" with
                    | Some id -> identifiers.Add id |> ignore
                    | None -> ()
                blockAttributes <- null

        // Tight/loose list bookkeeping. `tags` is 1-based like the reference
        // implementation: index 0 is a placeholder.
        let tags = ResizeArray<string>()
        tags.Add ""
        let mutable matchIdx = 0

        let tagAt i = if i >= 1 && i < tags.Count then tags.[i] else ""

        let isTight (startIdx: int) (endIdx: int) (isLastItem: bool) =
            let mutable e = endIdx
            if isLastItem then
                while e >= 0 && (tagAt e = "blankline" || tagAt e = "-list_item") do
                    e <- e - 1
            let mutable blanklines = 0
            for i in startIdx .. e do
                if tagAt i = "blankline" then
                    let next = tagAt (i + 1)
                    let next2 = tagAt (i + 2)
                    let suppress =
                        next.Contains "+list_item"
                        || (next.Contains "-list_item" && (isLastItem || next2.Contains "-list_item"))
                    if not suppress then blanklines <- blanklines + 1
            blanklines = 0

        let addChildToTip (containers: ResizeArray<Node>) (child: Node) =
            let rec add (containers: ResizeArray<Node>) (child: Node) =
                if containers.Count > 0 then
                    let tip = containers.[containers.Count - 1]
                    if tip.Tag = "list" && child.Tag <> "list_item" && child.Tag <> "definition_list_item" then
                        // Close the list first, then continue with the original
                        // child against the parent. The reference implementation
                        // closes the list and falls through to the same add.
                        containers.RemoveAt(containers.Count - 1)
                        add containers tip
                        add containers child
                    else
                        if child.Tag = "list" then
                            if not (isNull child.PosStart) && child.Children.Count > 0 then
                                child.PosEnd <- child.Children.[child.Children.Count - 1].PosEnd
                            let mutable tight = true
                            for i in 0 .. child.Children.Count - 1 do
                                let item = child.Children.[i]
                                tight <- tight && isTight item.StartIdx item.EndIdx (i = child.Children.Count - 1)
                                item.StartIdx <- 0
                                item.EndIdx <- 0
                            child.Tight <- tight
                            child.HasTight <- true
                            resolveStyle child
                        containers.[containers.Count - 1].Children.Add child
            add containers child

        // ── Event handling ───────────────────────────────────────
        let handleMatch (containers: ResizeArray<Node>) (ev: Event) =
            matchIdx <- matchIdx + 1
            let annot = ev.Annot
            let modifier =
                if annot.StartsWith("+", StringComparison.Ordinal) || annot.StartsWith("-", StringComparison.Ordinal)
                then annot.Substring(0, 1) else ""
            let tag = if modifier = "" then annot else annot.Substring(1)
            tags.Add annot

            if not (ignorable.Contains tag) then
                if modifier = "+" then
                    // ── Open ────────────────────────────────────
                    let node = Node(tag)
                    setStartPos node ev.Start
                    addBlockAttributes node

                    if tag = "heading" then
                        node.Level <- ev.Stop - ev.Start + 1
                    elif tag.StartsWith("list_item", StringComparison.Ordinal) then
                        node.Tag <- "list_item"
                        node.StartIdx <- matchIdx
                        let pipe = tag.IndexOf '|'
                        let styleMarker = if pipe >= 0 then tag.Substring pipe else null
                        let styles = ResizeArray<string>()
                        if not (isNull styleMarker) then
                            for part in styleMarker.Split('|') do
                                if part.Length > 0 then styles.Add part
                        node.StyleMarker <- styleMarker
                        let marker =
                            match Scan.matchAt (Scan.anchor "[^ \t\n\r\f\v]+") subject ev.Start with
                            | Some m -> m.Value
                            | None -> ""
                        let tip = containers.[containers.Count - 1]
                        let createList (containers: ResizeArray<Node>) =
                            let list = Node("list")
                            setStartPos list ev.Start
                            list.Styles <- ResizeArray<string>(styles)
                            list.Attr <- node.Attr
                            list.StartMarker <- marker
                            node.Attr <- null
                            containers.Add list
                        if tip.Tag <> "list" then
                            createList containers
                        else
                            let matched = ResizeArray<string>()
                            let mutable hasMatch = false
                            for style in styles do
                                if not (isNull tip.Styles) && tip.Styles.Contains style then
                                    hasMatch <- true
                                    matched.Add style
                            if hasMatch then
                                tip.Styles <- matched
                            else
                                containers.RemoveAt(containers.Count - 1)
                                addChildToTip containers tip
                                createList containers
                    containers.Add node

                elif modifier = "-" then
                    // ── Close ───────────────────────────────────
                    if containers.[containers.Count - 1].Tag = "list" then
                        let listNode = containers.[containers.Count - 1]
                        containers.RemoveAt(containers.Count - 1)
                        addChildToTip containers listNode

                    if containers.Count > 0 && tag = containers.[containers.Count - 1].Tag then
                        let node = containers.[containers.Count - 1]
                        containers.RemoveAt(containers.Count - 1)
                        setEndPos node ev.Stop
                        let mutable attach = true

                        if node.Tag = "block_attributes" then
                            if isNull blockAttributes then blockAttributes <- ResizeArray()
                            blockAttributes.Add(ResizeArray<Node>(node.Children))
                            attach <- false
                        elif node.Tag = "attributes" then
                            let tip = containers.[containers.Count - 1]
                            let prevNode =
                                if tip.Children.Count > 0 then Some tip.Children.[tip.Children.Count - 1]
                                else None
                            match prevNode with
                            | Some prev0 ->
                                let mutable prev = prev0
                                let mutable endsWithSpace = false
                                if prev.Tag = "str" then
                                    let m = Regex.Match(prev.Text, "[^ \t\n\r\f\v]+$")
                                    if not m.Success then endsWithSpace <- true
                                    elif m.Index > 0 then
                                        let newNode = Node("str")
                                        newNode.Text <- prev.Text.Substring m.Index
                                        prev.Text <- prev.Text.Substring(0, m.Index)
                                        addChildToTip containers newNode
                                        prev <- newNode
                                if node.Children.Count > 0 && not endsWithSpace then
                                    Node.insertAttributesFromNodes prev node.Children
                                else
                                    warn { Position = ev.Start; Message = "Ignoring unattached attribute" }
                            | None ->
                                warn { Position = ev.Start; Message = "Ignoring unattached attribute" }
                            attach <- false
                        elif tag = "reference_definition" then
                            let mutable destination = ""
                            let mutable key = null
                            for child in node.Children do
                                if child.Tag = "reference_key" then key <- child.Text
                                if child.Tag = "reference_value" then destination <- destination + child.Text
                            let reference = Node("reference")
                            reference.Destination <- destination
                            if not (isNull node.Attr) then reference.Attr <- node.Attr
                            if not (isNull key) then references.[key] <- reference
                            attach <- false
                        elif tag = "footnote" then
                            let label =
                                if node.Children.Count > 0 && node.Children.[0].Tag = "note_label" then
                                    let l = node.Children.[0].Text
                                    node.Children.RemoveAt 0
                                    Some l
                                else None
                            match label with
                            | Some l -> footnotes.[l] <- node
                            | None -> ()
                            attach <- false
                        elif tag = "table" then
                            let aligns = ResizeArray<string>()
                            let mutable i = 0
                            while i < node.Children.Count do
                                if node.Children.[i].Tag = "row" then
                                    let row = node.Children.[i].Children
                                    let mutable allSeparators = row.Count > 0
                                    let mutable j = 0
                                    while j < row.Count && allSeparators do
                                        if row.[j].Tag.StartsWith("separator_", StringComparison.Ordinal) then
                                            while aligns.Count <= j do aligns.Add "default"
                                            aligns.[j] <- row.[j].Tag.Substring("separator_".Length)
                                            j <- j + 1
                                        else
                                            allSeparators <- false
                                    if allSeparators then
                                        if i - 1 >= 0 && node.Children.[i - 1].Tag = "row" then
                                            let prevRow = node.Children.[i - 1]
                                            prevRow.Head <- true
                                            for k in 0 .. prevRow.Children.Count - 1 do
                                                prevRow.Children.[k].Head <- true
                                                if k < aligns.Count && aligns.[k] <> "default" then
                                                    prevRow.Children.[k].Align <- aligns.[k]
                                        node.Children.RemoveAt i
                                    else
                                        if aligns.Count > 0 then
                                            let cells = node.Children.[i].Children
                                            for l in 0 .. cells.Count - 1 do
                                                if l < aligns.Count && aligns.[l] <> "default" then
                                                    cells.[l].Align <- aligns.[l]
                                        i <- i + 1
                                else
                                    i <- i + 1
                        elif tag = "code_block" then
                            if node.Children.Count > 0 then
                                if node.Children.[0].Tag = "code_language" then
                                    node.Lang <- node.Children.[0].Text
                                    node.Children.RemoveAt 0
                                elif node.Children.[0].Tag = "raw_format" then
                                    let raw = node.Children.[0].Text
                                    node.Children.RemoveAt 0
                                    node.Tag <- "raw_block"
                                    node.Format <- (if isNull raw || raw.Length = 0 then "" else raw.Substring 1)
                            node.Text <- Node.getStringContent node
                            node.Children.Clear()
                        elif tag.StartsWith("list_item", StringComparison.Ordinal) then
                            node.Tag <- "list_item"
                            node.EndIdx <- matchIdx
                            if node.StyleMarker = "|:" then Node.makeDefinitionListItem node
                            if node.StyleMarker = "|X" && node.Children.Count > 0 then
                                if node.Children.[0].Tag = "checkbox_checked" then
                                    node.Checkbox <- "checked"
                                    node.Children.RemoveAt 0
                                elif node.Children.[0].Tag = "checkbox_unchecked" then
                                    node.Checkbox <- "unchecked"
                                    node.Children.RemoveAt 0
                            node.StyleMarker <- null
                        elif tag = "inline_math" then
                            node.Tag <- "math"
                            node.Text <- Node.getVerbatimContent node
                            node.Children.Clear()
                            node.Display <- false
                            node.Attr <- Node.newAttributes [ "class", "math inline" ]
                        elif tag = "display_math" then
                            node.Tag <- "math"
                            node.Text <- Node.getVerbatimContent node
                            node.Children.Clear()
                            node.Display <- true
                            node.Attr <- Node.newAttributes [ "class", "math display" ]
                        elif tag = "imagetext" then
                            node.Tag <- "image"
                        elif tag = "linktext" then
                            node.Tag <- "link"
                        elif tag = "div" then
                            if node.Children.Count > 0 && node.Children.[0].Tag = "class" then
                                if isNull node.Attr then node.Attr <- Attributes.create ()
                                Attributes.insert node.Attr "class" (Node.getStringContent node.Children.[0])
                                node.Children.RemoveAt 0
                        elif tag = "verbatim" then
                            node.Text <- Node.getVerbatimContent node
                            node.Children.Clear()
                        elif tag = "url" then
                            node.Destination <- Node.getStringContent node
                        elif tag = "email" then
                            node.Destination <- "mailto:" + Node.getStringContent node
                        elif tag = "caption" then
                            let tip = containers.[containers.Count - 1]
                            let prevNode =
                                if tip.Children.Count > 0 then Some tip.Children.[tip.Children.Count - 1] else None
                            match prevNode with
                            | Some p when p.Tag = "table" -> p.Children.Insert(0, node)
                            | _ -> warn { Position = ev.Start; Message = "Ignoring caption without preceding table" }
                            attach <- false
                        elif tag = "heading" then
                            let headingStr =
                                Node.getStringContent node
                                |> fun s -> s.Trim([| ' '; '\t'; '\n'; '\r'; '\011'; '\012' |])
                            if isNull node.Attr then node.Attr <- Attributes.create ()
                            match Attributes.tryGet node.Attr "id" with
                            | Some _ -> ()
                            | None -> Attributes.insert node.Attr "id" (getIdentifier headingStr)
                            if not (references.ContainsKey headingStr) then
                                let reference = Node("reference")
                                reference.Destination <- "#" + node.Attr.["id"]
                                references.[headingStr] <- reference
                        elif tag = "destination" then
                            let tip = containers.[containers.Count - 1]
                            let prev =
                                if tip.Children.Count > 0 then Some tip.Children.[tip.Children.Count - 1] else None
                            match prev with
                            | Some p when p.Tag = "image" || p.Tag = "link" ->
                                p.Destination <- Regex.Replace(Node.getStringContent node, "\\r?\\n", "")
                            | _ -> ()
                            attach <- false
                        elif tag = "reference" then
                            let tip = containers.[containers.Count - 1]
                            let prev =
                                if tip.Children.Count > 0 then Some tip.Children.[tip.Children.Count - 1] else None
                            match prev with
                            | Some p when p.Tag = "image" || p.Tag = "link" ->
                                let raw =
                                    if node.Children.Count > 0 then Node.getStringContent node
                                    else Node.getStringContent p
                                p.Reference <- Regex.Replace(raw, "\\r?\\n", " ")
                            | _ -> ()
                            attach <- false
                        else
                            ()

                        if attach then addChildToTip containers node

                else
                    // ── Leaf ────────────────────────────────────
                    let node = Node(tag)
                    addBlockAttributes node
                    setStartPos node ev.Start
                    setEndPos node ev.Stop
                    let mutable addNode = true

                    if tag = "softbreak" then node.Text <- null
                    elif tag = "reference_key" then node.Text <- Scan.sub subject (ev.Start + 1) (ev.Stop - 1)
                    elif tag = "footnote_reference" then node.Text <- Scan.sub subject (ev.Start + 2) (ev.Stop - 1)
                    elif tag = "symbol" then node.Alias <- Scan.sub subject (ev.Start + 1) (ev.Stop - 1)
                    elif tag = "raw_format" then
                        let tip = containers.[containers.Count - 1]
                        let prev =
                            if tip.Children.Count > 0 then Some tip.Children.[tip.Children.Count - 1] else None
                        match prev with
                        | Some p when p.Tag = "verbatim" ->
                            let text = Node.getStringContent p
                            p.Tag <- "raw_inline"
                            p.Text <- text
                            p.Children.Clear()
                            p.Format <- Scan.sub subject (ev.Start + 2) (ev.Stop - 1)
                            addNode <- false
                        | _ -> node.Text <- Scan.sub subject ev.Start ev.Stop
                    else
                        node.Text <- Scan.sub subject ev.Start ev.Stop

                    if addNode then addChildToTip containers node

        // ── Drive the event stream ───────────────────────────────
        let doc = Node("doc")
        let containers = ResizeArray<Node>()
        containers.Add doc
        for ev in parser.ParseEvents() do
            handleMatch containers ev

        // Close any containers that are still open.
        while containers.Count > 1 do
            let node = containers.[containers.Count - 1]
            containers.RemoveAt(containers.Count - 1)
            addChildToTip containers node
            if sourcePositions && not (isNull containers.[containers.Count - 1].PosStart) then
                containers.[containers.Count - 1].PosEnd <- node.PosEnd

        // Split the document into sections at headings.
        let sectioned =
            if doc.Children.Count = 0 then doc
            else
                let newAst = Node("doc")
                let secs = ResizeArray<Node * int>()
                secs.Add(newAst, 0)
                for node in Seq.toArray doc.Children do
                    if node.Tag = "heading" then
                        let level = node.Level
                        let curLevel = snd secs.[secs.Count - 1]
                        if curLevel >= level then
                            while snd secs.[secs.Count - 1] >= level do
                                let sec = fst secs.[secs.Count - 1]
                                secs.RemoveAt(secs.Count - 1)
                                addChild (fst secs.[secs.Count - 1]) sec
                        let newSec = Node("section")
                        let attrs = Attributes.create ()
                        match (if isNull node.Attr then None else Attributes.tryGet node.Attr "id") with
                        | Some id -> attrs.["id"] <- id
                        | None -> ()
                        newSec.Attr <- attrs
                        if not (isNull node.Attr) then node.Attr.Remove "id" |> ignore
                        addChild newSec node
                        secs.Add(newSec, level)
                    else
                        addChild (fst secs.[secs.Count - 1]) node
                while secs.Count > 1 do
                    let sec = fst secs.[secs.Count - 1]
                    secs.RemoveAt(secs.Count - 1)
                    addChild (fst secs.[secs.Count - 1]) sec
                newAst

        sectioned.References <- references
        sectioned.Footnotes <- footnotes
        sectioned
