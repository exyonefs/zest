namespace Zest.Pipeline

open System

/// Public output-shaping API. HTML, CSS and JavaScript implementations live in
/// their own files; this module keeps the stable entry points hosts and
/// finalize scripts call.
module Formatting =

    /// Minify HTML using the supplied formatting options.
    let minify (options: HtmlFormatOptions) (html: string) : string =
        HtmlFormatting.minify options html

    let minifyDefault (html: string) : string = HtmlFormatting.minifyDefault html
    let minifySafe (html: string) : string = HtmlFormatting.minifySafe html
    let minifyAggressive (html: string) : string = HtmlFormatting.minifyAggressive html

    /// Pretty-print HTML with the supplied indentation options.
    let format (options: HtmlFormatOptions) (html: string) : string =
        HtmlFormatting.format options html

    let formatDefault (html: string) : string = HtmlFormatting.formatDefault html
    let formatWithIndent (indentSize: int) (html: string) : string =
        HtmlFormatting.formatWithIndent indentSize html

    /// Apply the configured HTML optimization level.
    let optimize (options: HtmlFormatOptions) (html: string) : string =
        HtmlFormatting.optimize options html

    /// Conservative, single-pass CSS minification.
    let minifyCss (css: string) : string = CssFormatting.minify css

    /// Single-pass CSS pretty-printing.
    let formatCss (indentSize: int) (css: string) : string =
        CssFormatting.format indentSize css

    /// ASI-safe, single-pass JavaScript minification.
    let minifyJs (js: string) : string = JsFormatting.minify js

    /// Pretty-print JavaScript using cached indentation strings.
    let formatJs (indentSize: int) (js: string) : string =
        JsFormatting.format indentSize js

    /// Pick a CSS or JavaScript minifier from the content's shape.
    let minifyAsset (content: string) : string =
        if String.IsNullOrEmpty content then ""
        else
            let trimmed = content.TrimStart()
            if trimmed.StartsWith("<script", StringComparison.OrdinalIgnoreCase) ||
               trimmed.Contains("function ") || trimmed.Contains("=>") ||
               trimmed.Contains("const ") || trimmed.Contains("let ") || trimmed.Contains("var ") then
                minifyJs content
            else
                minifyCss content
