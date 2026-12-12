namespace Zest.Djot.Model

open System
open System.Collections.Generic
open Zest.Djot.Primitives

/// A node in the djot abstract syntax tree.
///
/// Absent optional fields are `null` rather than `option`: the reference
/// implementation models a node as a sparse table, and renderers treat null
/// as absent. Boxing every optional field would add allocation to the parser's
/// inner loop without changing behaviour.
/// The reference implementation stores nodes as Lua tables with a `t` tag and
/// arbitrary fields. A class with mutable properties mirrors that shape while
/// keeping the port readable: renderers and filters can inspect `Tag`,
/// `Text`, `Children` and `Attr`, and the remaining properties describe the
/// node kinds that need extra data (headings, lists, code blocks, math, …).
type Node(tag: string) =

    /// Node tag (`para`, `str`, `heading`, `list`, …). Lua's `t`.
    member val Tag = tag with get, set

    /// Text content (`str`, `code_block`, `verbatim`, `math`, …). Lua's `s`.
    member val Text: string = null with get, set

    /// Child nodes. Lua's `c` (nil and empty are equivalent for rendering).
    member val Children = ResizeArray<Node>()

    /// Attributes. Lua's `attr`.
    member val Attr: Attributes = null with get, set

    /// Link reference definitions, keyed by reference label (document node only).
    member val References: SortedDictionary<string, Node> = null with get, set

    /// Footnote definitions, keyed by label (document node only).
    member val Footnotes: SortedDictionary<string, Node> = null with get, set

    // ── Source positions ──────────────────────────────────────────
    /// Inclusive start index in the source (0-based), when sourcepos is on.
    member val StartPos: Nullable<int> = Nullable() with get, set
    /// Inclusive end index in the source (0-based), when sourcepos is on.
    member val EndPos: Nullable<int> = Nullable() with get, set
    /// Formatted `line:column:charpos` start, when sourcepos is on.
    member val PosStart: string = null with get, set
    /// Formatted `line:column:charpos` end, when sourcepos is on.
    member val PosEnd: string = null with get, set

    // ── Block data ────────────────────────────────────────────────
    member val Level = 0 with get, set
    member val StartIdx = 0 with get, set
    member val EndIdx = 0 with get, set
    member val StartMarker: string = null with get, set
    member val StyleMarker: string = null with get, set
    member val Styles: ResizeArray<string> = null with get, set
    member val Style: string = null with get, set
    member val Start: Nullable<int> = Nullable() with get, set
    /// Whether a list is tight. `HasTight` distinguishes false from absent.
    member val Tight = false with get, set
    member val HasTight = false with get, set
    member val Checkbox: string = null with get, set
    member val Lang: string = null with get, set
    member val Format: string = null with get, set

    // ── Inline data ───────────────────────────────────────────────
    member val Alias: string = null with get, set
    member val Destination: string = null with get, set
    member val Reference: string = null with get, set
    member val Display = false with get, set
    member val Align: string = null with get, set
    member val Head = false with get, set

    member this.Attributes =
        if isNull this.Attr then
            this.Attr <- Attributes.create ()
        this.Attr

/// Helpers shared by the AST builder and the renderers.
module Node =

    let addChild (parent: Node) (child: Node) = parent.Children.Add child

    let newAttributes (pairs: (string * string) list) =
        Attributes.ofSeq pairs

    let rec addStringContent (node: Node) (buffer: Text.StringBuilder) =
        if not (isNull node.Text) then buffer.Append(node.Text) |> ignore
        elif node.Tag = "softbreak" then buffer.Append('\n') |> ignore
        else
            for child in node.Children do
                addStringContent child buffer

    /// Flatten a subtree to its text content (`softbreak` becomes a newline).
    let getStringContent (node: Node) =
        let buffer = Text.StringBuilder()
        addStringContent node buffer
        buffer.ToString()

    /// Attach `#id`, `.class` and `key=value` child nodes to `target`.
    let insertAttributesFromNodes (target: Node) (nodes: ResizeArray<Node>) =
        if isNull target.Attr then target.Attr <- Attributes.create ()
        let mutable i = 0
        while i < nodes.Count do
            let child = nodes.[i]
            match child.Tag with
            | "id" | "class" -> Attributes.insert target.Attr child.Tag child.Text
            | "key" ->
                let values = Text.StringBuilder()
                let mutable j = i + 1
                while j < nodes.Count && nodes.[j].Tag = "value" do
                    let raw = if isNull nodes.[j].Text then "" else nodes.[j].Text
                    let unescaped = Text.RegularExpressions.Regex.Replace(
                                        raw, "\\\\([!-/:-@\[-`{-~])", "$1")
                    if values.Length > 0 then values.Append('\n' |> string) |> ignore
                    values.Append(unescaped) |> ignore
                    j <- j + 1
                Attributes.insert target.Attr child.Text (values.ToString())
                i <- j - 1
            | _ -> ()
            i <- i + 1

    /// Turn a list item into a definition-list item (`term` + `definition`).
    let makeDefinitionListItem (node: Node) =
        node.Tag <- "definition_list_item"
        if node.Children.Count = 0 then ()
        elif node.Children.[0].Tag = "para" then node.Children.[0].Tag <- "term"
        else node.Children.Insert(0, Node("term"))
        if node.Children.Count > 1 then
            let definition = Node("definition")
            for i in 1 .. node.Children.Count - 1 do
                definition.Children.Add node.Children.[i]
            node.Children.RemoveRange(1, node.Children.Count - 1)
            node.Children.Add definition

    /// Verbatim text with the spaces adjacent to a backtick trimmed.
    let getVerbatimContent (node: Node) =
        let text = getStringContent node
        let mutable s = text
        let leading = Text.RegularExpressions.Regex(@"^ +`", Text.RegularExpressions.RegexOptions.CultureInvariant)
        let trailing = Text.RegularExpressions.Regex(@"` +$", Text.RegularExpressions.RegexOptions.CultureInvariant)
        if leading.IsMatch s then s <- Scan.sub s 1 (s.Length - 1)
        if trailing.IsMatch s then s <- Scan.sub s 0 (s.Length - 2)
        s
