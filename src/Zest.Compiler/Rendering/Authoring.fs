namespace Zest.Compiler.Rendering
open System
open System.Collections.Generic
open System.Net
open System.Text
open System.Text.RegularExpressions
open Zest.Compiler.Model
open Zest.Compiler.Zess

// ============================================================
// Authoring — helpers for use inside .zest.fsx templates
// ============================================================

module Authoring =

    /// Inline Markdown string as an HtmlNode.
    let md (markdownText: string) : HtmlNode =
        Raw(Markdown.toHtml markdownText)

    /// Alias for `md` — full name `markdown` for explicitness.
    let markdown (markdownText: string) : HtmlNode = md markdownText

    /// Compile a Zess snippet inline as a `<style>` node.
    let styleBlock (ZessSource: string) : HtmlNode =
        Element("style", [], [Raw(Zess.processText ZessSource)])

    /// Reference an external stylesheet (.zess → .css auto-rewritten).
    let stylesheet (href: string) : HtmlNode =
        let cssHref =
            if href.EndsWith(FileTypes.Zess, StringComparison.OrdinalIgnoreCase)
            then href.[..href.Length - 5] + "css"
            else href
        Element("link", ["rel", "stylesheet"; "href", cssHref], [])
