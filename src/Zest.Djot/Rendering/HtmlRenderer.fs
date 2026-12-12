namespace Zest.Djot.Rendering

open System
open System.Collections.Generic
open System.Text
open Zest.Djot.Model
open Zest.Djot.Primitives

module PrimitiveScan = Scan

// ============================================================
// HTML renderer
// ============================================================
// Renders the AST to HTML with the same tag shapes, attribute order and
// whitespace as `djot/html.lua`: block elements end with a newline, tight
// lists omit `<p>`, ordered lists carry `start`/`type`, task items get
// `class="checked"`, and footnotes are collected into a
// `<section role="doc-endnotes">` after the document body.

/// Renderer state. One instance per rendered document.
type private Renderer() =
    let out = StringBuilder()
    let footnoteIndex = Dictionary<string, int>(StringComparer.Ordinal)
    let mutable nextFootnoteIndex = 1
    let mutable tight = false
    let mutable references: SortedDictionary<string, Node> = null
    let mutable footnotes: SortedDictionary<string, Node> = null

    let escapeHtml (s: string) =
        if isNull s then ""
        elif s.IndexOfAny([| '<'; '>'; '&' |]) < 0 then s
        else
            let sb = StringBuilder(s.Length + 16)
            for c in s do
                match c with
                | '<' -> sb.Append("&lt;") |> ignore
                | '>' -> sb.Append("&gt;") |> ignore
                | '&' -> sb.Append("&amp;") |> ignore
                | _ -> sb.Append(c) |> ignore
            sb.ToString()

    let escapeHtmlAttribute (s: string) =
        if isNull s then ""
        elif s.IndexOfAny([| '<'; '>'; '&'; '"' |]) < 0 then s
        else
            let sb = StringBuilder(s.Length + 16)
            for c in s do
                match c with
                | '<' -> sb.Append("&lt;") |> ignore
                | '>' -> sb.Append("&gt;") |> ignore
                | '&' -> sb.Append("&amp;") |> ignore
                | '"' -> sb.Append("&quot;") |> ignore
                | _ -> sb.Append(c) |> ignore
            sb.ToString()

    let rec toText (node: Node) =
        if node.Tag = "str" then (if isNull node.Text then "" else node.Text)
        elif node.Tag = "nbsp" then "\160"
        elif node.Tag = "softbreak" then " "
        elif node.Children.Count > 0 then
            node.Children |> Seq.map toText |> String.concat ""
        else ""

    let writeAttrs (attr: Attributes option) (startPos: string) (endPos: string) =
        match attr with
        | Some a ->
            for kv in a do
                out.Append(' ').Append(kv.Key).Append("=\"").Append(escapeHtmlAttribute kv.Value).Append('"') |> ignore
        | None -> ()
        if not (isNull startPos) then
            out.Append(" data-startpos=\"").Append(startPos)
               .Append("\" data-endpos=\"").Append(endPos).Append('"') |> ignore

    let renderTag (tag: string) (node: Node) =
        out.Append('<').Append(tag) |> ignore
        writeAttrs (if isNull node.Attr then None else Some node.Attr) node.PosStart node.PosEnd
        out.Append('>') |> ignore

    let addBacklink (nodes: Node) (i: int) =
        let backlink = Node("link")
        backlink.Destination <- "#fnref" + string i
        backlink.Attr <- Node.newAttributes [ "role", "doc-backlink" ]
        let arrow = Node("str")
        arrow.Text <- "↩︎︎"
        Node.addChild backlink arrow
        if nodes.Children.Count > 0 && nodes.Children.[nodes.Children.Count - 1].Tag = "para" then
            Node.addChild nodes.Children.[nodes.Children.Count - 1] backlink
        else
            let para = Node("para")
            Node.addChild para backlink
            Node.addChild nodes para

    member _.Out = out

    member this.Render(doc: Node) =
        references <- doc.References
        footnotes <- doc.Footnotes
        this.Node doc

    member this.Node(node: Node) =
        match node.Tag with
        | "doc" ->
            this.RenderChildren node
            if nextFootnoteIndex > 1 then
                let ordered = Dictionary<int, Node>()
                if not (isNull footnotes) then
                    for kv in footnotes do
                        match footnoteIndex.TryGetValue kv.Key with
                        | true, idx -> ordered.[idx] <- kv.Value
                        | _ -> ()
                out.Append("<section role=\"doc-endnotes\">\n<hr>\n<ol>\n") |> ignore
                for i in 1 .. ordered.Count do
                    match ordered.TryGetValue i with
                    | true, note ->
                        out.AppendFormat("<li id=\"fn{0}\">\n", i) |> ignore
                        addBacklink note i
                        this.RenderChildren note
                        out.Append("</li>\n") |> ignore
                    | _ -> ()
                out.Append("</ol>\n</section>\n") |> ignore

        | "raw_block" ->
            if node.Format = "html" then out.Append(node.Text) |> ignore

        | "para" ->
            if not tight then renderTag "p" node
            this.RenderChildren node
            if not tight then out.Append("</p>") |> ignore
            out.Append('\n') |> ignore

        | "blockquote" ->
            renderTag "blockquote" node
            out.Append('\n') |> ignore
            this.RenderChildren node
            out.Append("</blockquote>\n") |> ignore

        | "div" ->
            renderTag "div" node
            out.Append('\n') |> ignore
            this.RenderChildren node
            out.Append("</div>\n") |> ignore

        | "section" ->
            renderTag "section" node
            out.Append('\n') |> ignore
            this.RenderChildren node
            out.Append("</section>\n") |> ignore

        | "heading" ->
            renderTag ("h" + string node.Level) node
            this.RenderChildren node
            out.Append("</h").Append(node.Level).Append(">\n") |> ignore

        | "thematic_break" ->
            renderTag "hr" node
            out.Append('\n') |> ignore

        | "code_block" ->
            renderTag "pre" node
            out.Append("<code") |> ignore
            if not (isNull node.Lang) && node.Lang.Length > 0 then
                out.Append(" class=\"language-").Append(node.Lang).Append('"') |> ignore
            out.Append('>') |> ignore
            out.Append(escapeHtml node.Text) |> ignore
            out.Append("</code></pre>\n") |> ignore

        | "table" ->
            renderTag "table" node
            out.Append('\n') |> ignore
            this.RenderChildren node
            out.Append("</table>\n") |> ignore

        | "row" ->
            renderTag "tr" node
            out.Append('\n') |> ignore
            this.RenderChildren node
            out.Append("</tr>\n") |> ignore

        | "cell" ->
            let tag = if node.Head then "th" else "td"
            let attr = Attributes.copy node.Attr
            if not (isNull node.Align) then
                Attributes.insert attr "style" ("text-align: " + node.Align + ";")
            out.Append('<').Append(tag) |> ignore
            writeAttrs (Some attr) null null
            out.Append('>') |> ignore
            this.RenderChildren node
            out.Append("</").Append(tag).Append(">\n") |> ignore

        | "caption" ->
            renderTag "caption" node
            this.RenderChildren node
            out.Append("</caption>\n") |> ignore

        | "list" ->
            let style = node.Style
            if style = "*" || style = "+" || style = "-" then
                renderTag "ul" node
                out.Append('\n') |> ignore
                this.RenderChildren node
                out.Append("</ul>\n") |> ignore
            elif style = "X" then
                let attr = Attributes.copy node.Attr
                match Attributes.tryGet attr "class" with
                | Some cls -> attr.["class"] <- "task-list " + cls
                | None -> Attributes.insert attr "class" "task-list"
                out.Append("<ul") |> ignore
                writeAttrs (Some attr) null null
                out.Append(">\n") |> ignore
                this.RenderChildren node
                out.Append("</ul>\n") |> ignore
            elif style = ":" then
                renderTag "dl" node
                out.Append('\n') |> ignore
                this.RenderChildren node
                out.Append("</dl>\n") |> ignore
            else
                out.Append("<ol") |> ignore
                if node.Start.HasValue && node.Start.Value > 1 then
                    out.Append(" start=\"").Append(node.Start.Value).Append('"') |> ignore
                let listType = if isNull style then "" else PrimitiveScan.stripPunctuation style
                if listType <> "1" then
                    out.Append(" type=\"").Append(listType).Append('"') |> ignore
                writeAttrs (if isNull node.Attr then None else Some node.Attr) node.PosStart node.PosEnd
                out.Append(">\n") |> ignore
                this.RenderChildren node
                out.Append("</ol>\n") |> ignore

        | "list_item" ->
            match node.Checkbox with
            | "checked" -> out.Append("<li class=\"checked\">") |> ignore
            | "unchecked" -> out.Append("<li class=\"unchecked\">") |> ignore
            | _ -> renderTag "li" node
            out.Append('\n') |> ignore
            this.RenderChildren node
            out.Append("</li>\n") |> ignore

        | "term" ->
            renderTag "dt" node
            this.RenderChildren node
            out.Append("</dt>\n") |> ignore

        | "definition" ->
            renderTag "dd" node
            out.Append('\n') |> ignore
            this.RenderChildren node
            out.Append("</dd>\n") |> ignore

        | "definition_list_item" -> this.RenderChildren node

        | "reference_definition" -> ()

        | "footnote_reference" ->
            let label = if isNull node.Text then "" else node.Text
            let index =
                match footnoteIndex.TryGetValue label with
                | true, i -> i
                | _ ->
                    let i = nextFootnoteIndex
                    footnoteIndex.[label] <- i
                    nextFootnoteIndex <- nextFootnoteIndex + 1
                    i
            out.AppendFormat("<a id=\"fnref{0}\" href=\"#fn{0}\" role=\"doc-noteref\"><sup>{0}</sup></a>", index) |> ignore

        | "raw_inline" ->
            if node.Format = "html" then out.Append(node.Text) |> ignore

        | "str" ->
            if isNull node.Attr then
                out.Append(escapeHtml node.Text) |> ignore
            else
                renderTag "span" node
                out.Append(escapeHtml node.Text) |> ignore
                out.Append("</span>") |> ignore

        | "softbreak" -> out.Append('\n') |> ignore
        | "hardbreak" -> out.Append("<br>\n") |> ignore
        | "nbsp" -> out.Append("&nbsp;") |> ignore

        | "verbatim" ->
            renderTag "code" node
            out.Append(escapeHtml node.Text) |> ignore
            out.Append("</code>") |> ignore

        | "link" | "url" | "email" ->
            let attrs = Attributes.create ()
            let mutable resolved = false
            if not (isNull node.Reference) && not (isNull references) then
                match references.TryGetValue node.Reference with
                | true, ref ->
                    if not (isNull ref.Attr) then Attributes.copyInto attrs ref.Attr
                    Attributes.insert attrs "href" ref.Destination
                    resolved <- true
                | _ -> ()
            if not resolved && not (isNull node.Destination) then
                Attributes.insert attrs "href" node.Destination
            Attributes.copyInto attrs node.Attr
            out.Append("<a") |> ignore
            writeAttrs (Some attrs) null null
            out.Append('>') |> ignore
            this.RenderChildren node
            out.Append("</a>") |> ignore

        | "image" ->
            let attrs = Attributes.create ()
            let altText = toText node
            if altText.Length > 0 then Attributes.insert attrs "alt" altText
            let mutable resolved = false
            if not (isNull node.Reference) && not (isNull references) then
                match references.TryGetValue node.Reference with
                | true, ref ->
                    if not (isNull ref.Attr) then Attributes.copyInto attrs ref.Attr
                    Attributes.insert attrs "src" ref.Destination
                    resolved <- true
                | _ -> ()
            if not resolved && not (isNull node.Destination) then
                Attributes.insert attrs "src" node.Destination
            Attributes.copyInto attrs node.Attr
            out.Append("<img") |> ignore
            writeAttrs (Some attrs) null null
            out.Append('>') |> ignore

        | "span" ->
            renderTag "span" node
            this.RenderChildren node
            out.Append("</span>") |> ignore

        | "mark" ->
            renderTag "mark" node
            this.RenderChildren node
            out.Append("</mark>") |> ignore

        | "insert" ->
            renderTag "ins" node
            this.RenderChildren node
            out.Append("</ins>") |> ignore

        | "delete" ->
            renderTag "del" node
            this.RenderChildren node
            out.Append("</del>") |> ignore

        | "subscript" ->
            renderTag "sub" node
            this.RenderChildren node
            out.Append("</sub>") |> ignore

        | "superscript" ->
            renderTag "sup" node
            this.RenderChildren node
            out.Append("</sup>") |> ignore

        | "emph" ->
            renderTag "em" node
            this.RenderChildren node
            out.Append("</em>") |> ignore

        | "strong" ->
            renderTag "strong" node
            this.RenderChildren node
            out.Append("</strong>") |> ignore

        | "double_quoted" ->
            out.Append("&ldquo;") |> ignore
            this.RenderChildren node
            out.Append("&rdquo;") |> ignore

        | "single_quoted" ->
            out.Append("&lsquo;") |> ignore
            this.RenderChildren node
            out.Append("&rsquo;") |> ignore

        | "left_double_quote" -> out.Append("&ldquo;") |> ignore
        | "right_double_quote" -> out.Append("&rdquo;") |> ignore
        | "left_single_quote" -> out.Append("&lsquo;") |> ignore
        | "right_single_quote" -> out.Append("&rsquo;") |> ignore
        | "ellipses" -> out.Append("&hellip;") |> ignore
        | "em_dash" -> out.Append("&mdash;") |> ignore
        | "en_dash" -> out.Append("&ndash;") |> ignore

        | "symbol" -> out.Append(':').Append(node.Alias).Append(':') |> ignore

        | "math" ->
            let cls = if isNull node.Attr then null else (match Attributes.tryGet node.Attr "class" with Some c -> c | None -> null)
            let isDisplay = not (isNull cls) && cls.Contains "display"
            renderTag "span" node
            out.Append(if isDisplay then "\\[" else "\\(") |> ignore
            out.Append(escapeHtml node.Text) |> ignore
            out.Append(if isDisplay then "\\]" else "\\)") |> ignore
            out.Append("</span>") |> ignore

        | _ -> ()

    member this.RenderChildren(node: Node) =
        let oldTight = tight
        if node.HasTight then tight <- node.Tight
        for child in node.Children do
            this.Node child
        if node.HasTight then tight <- oldTight

module HtmlRenderer =

    /// Render an AST document to HTML.
    let render (doc: Node) : string =
        let renderer = Renderer()
        renderer.Render doc
        renderer.Out.ToString()
