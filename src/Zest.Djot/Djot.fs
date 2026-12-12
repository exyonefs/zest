namespace Zest.Djot

open System
open System.Text
open Zest.Djot.Model
open Zest.Djot.Parsing
open Zest.Djot.Rendering

/// Public entry point: parse djot markup, render HTML, inspect the AST or
/// stream the parser events.
///
/// The API mirrors the reference Lua module (`djot.parse`,
/// `djot.render_html`, `djot.render_ast_pretty`, `djot.parse_events`), with
/// F#-idiomatic names alongside them.
module Djot =

    /// Version of this port. The parser tracks the reference djot.lua 0.2.1;
    /// the package version moves independently for port-only fixes.
    [<Literal>]
    let Version = "0.2.2"

    /// Parse a document, reporting warnings through `warn`.
    let parseWith (warn: Warning -> unit) (source: string) : Node =
        let parser = BlockParser(source, Some warn)
        AstBuilder.build parser false

    /// Parse a document, discarding warnings.
    let parse (source: string) : Node = parseWith ignore source

    /// Parse a document and record `line:column:charpos` ranges on every node.
    let parseWithSourcePos (warn: Warning -> unit) (source: string) : Node =
        let parser = BlockParser(source, Some warn)
        AstBuilder.build parser true

    /// Render a parsed document to HTML.
    let renderHtml (doc: Node) : string = HtmlRenderer.render doc

    /// Render a parsed document as an indented, human-readable tree.
    let renderAstPretty (doc: Node) : string = AstRenderer.render doc

    /// Parse and render in one step.
    let toHtml (source: string) : string = source |> parse |> renderHtml

    /// Parse and render in one step, collecting warnings.
    let toHtmlWith (warn: Warning -> unit) (source: string) : string =
        source |> parseWith warn |> renderHtml

    /// Stream the parser events as `(start, end, annotation)` triples with
    /// 1-based character positions. For ASCII input (the format's reference
    /// corpus) these equal the reference implementation's byte offsets.
    let parseEvents (source: string) : (int * int * string) seq =
        let parser = BlockParser(source, None)
        parser.ParseEvents() |> Seq.map (fun ev -> ev.Start + 1, ev.Stop + 1, ev.Annot)

    let private quote (s: string) =
        let sb = StringBuilder("\"")
        for c in s do
            match c with
            | '"' -> sb.Append("\\\"") |> ignore
            | '\\' -> sb.Append("\\\\") |> ignore
            | '\n' -> sb.Append("\\\n") |> ignore
            | c -> sb.Append(c) |> ignore
        sb.Append('"') |> ignore
        sb.ToString()

    /// Render one event as a JSON array, as the reference CLI does.
    let renderEvent (startPos: int) (endPos: int) (annotation: string) =
        "[" + quote annotation + "," + string startPos + "," + string endPos + "]"

    /// Parse a document and render its event stream as a JSON array.
    let parseAndRenderEvents (source: string) : string =
        let sb = StringBuilder()
        let mutable index = 0
        for (startPos, endPos, annotation) in parseEvents source do
            index <- index + 1
            sb.Append(if index = 1 then "[" else ",") |> ignore
            sb.Append(renderEvent startPos endPos annotation).Append('\n') |> ignore
        sb.Append("]\n") |> ignore
        sb.ToString()
