namespace Zest.Compiler.Rendering
open System
open System.Collections.Generic
open System.Net
open System.Text
open System.Text.RegularExpressions
open Zest.Compiler.Model
open Zest.Zess
open Zest.Pipeline

// ============================================================
// Authoring — the single implementation of the inline content DSL
// ============================================================
// `raw`, `md`/`markdown` and `js`/`javascript` are exposed in three places:
// the string DSL (Zest.Markup), here as HtmlNode helpers, and the `page { }`
// computation expression. Every surface delegates here so the five names
// have exactly one behaviour: one dedent rule, one Markdown pipeline, one
// script escape.

module Authoring =

    // ── Shared text preparation ──────────────────────────────────

    /// Strip the common leading whitespace from every non-blank line of a
    /// triple-quoted string. Blank lines are preserved (and trimmed) but do
    /// not count toward the minimum indent. Returns the input unchanged when
    /// there is nothing to strip.
    let dedent (text: string) : string =
        if String.IsNullOrEmpty text then ""
        else
            let lines = text.Split([| "\r\n"; "\n"; "\r" |], StringSplitOptions.None)
            let leadingWs (line: string) =
                if String.IsNullOrWhiteSpace line then Int32.MaxValue
                else line.Length - line.TrimStart().Length
            let nonBlank = lines |> Array.filter (fun l -> not (String.IsNullOrWhiteSpace l))
            if nonBlank.Length = 0 then text.Trim() else
            let minIndent = nonBlank |> Array.map leadingWs |> Array.fold (fun a b -> if a < b then a else b) Int32.MaxValue
            if minIndent = Int32.MaxValue || minIndent = 0 then text
            else
                lines
                |> Array.map (fun line ->
                    if String.IsNullOrWhiteSpace line then line.Trim()
                    elif line.Length >= minIndent then line.[minIndent..]
                    else line.TrimStart())
                |> String.concat "\n"

    // ── Raw HTML ─────────────────────────────────────────────────

    /// Pre-escaped HTML emitted verbatim. This is the explicit escape hatch;
    /// ordinary text must go through `Elements.text` instead.
    let raw (html: string) : HtmlNode = Elements.raw html

    // ── Markdown ─────────────────────────────────────────────────

    /// Render an inline Markdown string as an HtmlNode. Triple-quoted bodies
    /// are dedented first so indented F# source does not break ATX headings
    /// or fenced code blocks.
    let md (markdownText: string) : HtmlNode =
        Raw(Markdown.toHtml (dedent markdownText))

    /// Alias for `md` — the full name for explicitness.
    let markdown (markdownText: string) : HtmlNode = md markdownText

    // ── Djot ─────────────────────────────────────────────────────

    /// Render an inline Djot string as an HtmlNode. Triple-quoted bodies are
    /// dedented first, exactly like `md`.
    let djot (djotText: string) : HtmlNode =
        Raw(Djot.toHtml (dedent djotText))

    // ── Inline JavaScript ────────────────────────────────────────

    let private scriptNode (attrs: (string * string) list) (code: string) : HtmlNode =
        Element("script", attrs, [Raw(Escape.jsSafe (dedent code))])

    /// Inline JavaScript as an HtmlNode. Dedented and passed through the
    /// shared `jsSafe` escape so `</`, U+2028 and U+2029 cannot terminate the
    /// script block early.
    let js (code: string) : HtmlNode = scriptNode [] code

    /// Alias for `js` — the full name for explicitness.
    let javascript (code: string) : HtmlNode = js code

    /// Like `js`, but emits `<script type="module">`.
    let jsModule (code: string) : HtmlNode = scriptNode [ "type", "module" ] code

    // ── Zess styles ──────────────────────────────────────────────

    /// Compile a Zess snippet and emit it as an inline `<style>` node.
    /// Triple-quoted bodies are dedented first, like `md` and `djot`.
    let zess (zessSource: string) : HtmlNode =
        Element("style", [], [Raw(Zess.processText (dedent zessSource))])

    /// Alias for `zess`, retained for the previous name.
    let styleBlock (zessSource: string) : HtmlNode = zess zessSource

    /// Reference an external stylesheet (.zess → .css auto-rewritten).
    let stylesheet (href: string) : HtmlNode =
        let cssHref =
            if href.EndsWith(FileTypes.Zess, StringComparison.OrdinalIgnoreCase)
            then href.[..href.Length - 5] + "css"
            else href
        Element("link", ["rel", "stylesheet"; "href", cssHref], [])
