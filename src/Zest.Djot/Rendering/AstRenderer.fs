namespace Zest.Djot.Rendering

open System
open System.Text
open Zest.Djot.Model
open Zest.Djot.Primitives

// ============================================================
// Pretty AST renderer
// ============================================================
// Produces the indented, human-readable tree printed by the reference
// implementation (`djot.render_ast_pretty`). Fields are quoted with Lua's
// `%q` and sorted by name, so the output is deterministic and diffable.

module AstRenderer =

    let rec private renderNode (node: Node) (handle: StringBuilder) (indent: int) =
        handle.Append(' ', indent) |> ignore
        if indent > 128 then
            handle.Append("(((DEEPLY NESTED CONTENT OMITTED)))\n") |> ignore
        else
            handle.Append(node.Tag) |> ignore
            if not (isNull node.PosStart) then
                handle.Append(" (").Append(node.PosStart).Append('-').Append(node.PosEnd).Append(')') |> ignore

            let fields = ResizeArray<string * string>()
            let add name value = fields.Add(name, value)

            if not (isNull node.Alias) then add "alias" node.Alias
            if not (isNull node.Align) then add "align" node.Align
            if not (isNull node.Checkbox) then add "checkbox" node.Checkbox
            if not (isNull node.Destination) then add "destination" node.Destination
            if node.Tag = "math" then add "display" (if node.Display then "true" else "false")
            if not (isNull node.Format) then add "format" node.Format
            if node.Head then add "head" "true"
            if not (isNull node.Lang) then add "lang" node.Lang
            if node.Tag = "heading" then add "level" (string node.Level)
            if not (isNull node.Reference) then add "reference" node.Reference
            if node.Start.HasValue then add "start" (string node.Start.Value)
            if not (isNull node.Style) then add "style" node.Style
            if not (isNull node.Text) then add "text" node.Text
            if node.HasTight then add "tight" (if node.Tight then "true" else "false")

            fields.Sort(fun (a, _) (b, _) -> String.CompareOrdinal(a, b))
            for (key, value) in fields do
                handle.Append(' ').Append(key).Append('=').Append(Scan.quote value) |> ignore

            if not (isNull node.Attr) then
                for kv in node.Attr do
                    handle.Append(' ').Append(kv.Key).Append('=').Append(Scan.quote kv.Value) |> ignore

            handle.Append('\n') |> ignore
            for child in node.Children do
                renderNode child handle (indent + 2)

    /// Render an AST as an indented tree.
    let render (doc: Node) : string =
        let handle = StringBuilder()
        renderNode doc handle 0
        if not (isNull doc.References) && doc.References.Count > 0 then
            handle.Append("references\n") |> ignore
            for kv in doc.References do
                handle.Append("  [").Append(Scan.quote kv.Key).Append("] =\n") |> ignore
                renderNode kv.Value handle 4
        if not (isNull doc.Footnotes) && doc.Footnotes.Count > 0 then
            handle.Append("footnotes\n") |> ignore
            for kv in doc.Footnotes do
                handle.Append("  [").Append(Scan.quote kv.Key).Append("] =\n") |> ignore
                renderNode kv.Value handle 4
        handle.ToString()
