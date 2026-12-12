namespace Zest.Compiler.Rendering

open System

// ============================================================
// Djot → HTML
// ============================================================
// Zest's adapter over the standalone `Zest.Djot` package. The parser and
// renderer live in that package (and are validated against the reference
// djot.lua corpus there); this module is only the seam the page pipeline
// calls, so swapping the engine never touches the pipeline itself.
//
// `toHtml` is the single entry point used by PageEvaluator and, through it,
// `.djot` content pages — the same role `Markdown.toHtml` plays for `.md`.

module Djot =

    /// Render djot markup to HTML. An empty (or null) source renders to "".
    let toHtml (djot: string) : string =
        if String.IsNullOrEmpty djot then ""
        else global.Zest.Djot.Djot.toHtml djot
