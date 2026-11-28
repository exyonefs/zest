namespace Zest.Markup

open System
open System.IO

// ============================================================
// InlineStyle — Unified Inline Style API for .zest.fsx Templates
// ============================================================
// Provides a consistent surface for writing both Zess
// (computation-expression stylesheets) and native CSS inline
// inside <style> tags.  Users can mix Zess CE output with
// raw CSS strings using the same ergonomic API.
//
// Usage:
//   // Zess computation expression (needs `open Zest.Markup.Stylesheet.Selectors`)
//   styleZess (stylesheet { body [ bg "#000"; color "#fff" ] })
//
//   // Native CSS (with optional validation)
//   styleCss ".card { padding: 1rem; border-radius: 8px; }"
//
//   // Scoped CSS (component isolation)
//   styleScoped ".title { font-size: 2rem; }"
//
//   // External .zess file reference
//   styleExternal "css/main.zess"
// ============================================================

[<AutoOpen>]
module InlineStyle =
    open Dsl

    /// Wrap CSS in a `<style>` block. A literal `</style` anywhere in the
    /// generated CSS would end the element early, so it is rewritten to
    /// `<\/style` (still valid CSS) — the same rule
    /// `Zest.Compiler.Rendering.Elements.style` follows.
    let private styleTagOf (css: string) =
        elem "style" [] [raw (Zest.Compiler.Rendering.Escape.escapeRawTagClose "style" css)]

    // ── Zess integration ──────────────────────────────────────

    /// Inline a compiled Zess stylesheet string (the output of
    /// `stylesheet { ... }`) inside a `<style>` tag.
    ///
    /// Example:
    ///   open Zest.Markup.Stylesheet.Selectors
    ///   let myCss = stylesheet { body [ bg "#f0f0f0"; color "#333" ] }
    ///   styleZess myCss
    let styleZess (compiledCss: string) : string =
        if String.IsNullOrWhiteSpace compiledCss then ""
        else styleTagOf ("\n" + compiledCss + "\n")

    /// Compile a list of `CssRule` values directly into a `<style>` tag.
    /// Uses `compileStylesheet` under the hood (pretty-printed).
    ///
    /// Example:
    ///   open Zest.Markup.Stylesheet.Selectors
    ///   let rules = [ body [ bg "#000" ]; cls "card" [ padding "1rem" ] ]
    ///   styleFromZess rules
    let styleFromZess (cssRules: CssRule list) : string =
        if List.isEmpty cssRules then ""
        else
            let compiled = compileStylesheet cssRules
            styleTagOf ("\n" + compiled + "\n")

    /// Compile a list of `CssRule` values into a minified `<style>` tag.
    /// Uses `compileStylesheetMinified` — single line, no whitespace.
    ///
    /// Example:
    ///   styleFromZessMinified [ body [ bg "#000"; color "#fff" ] ]
    let styleFromZessMinified (cssRules: CssRule list) : string =
        if List.isEmpty cssRules then ""
        else
            let compiled = compileStylesheetMinified cssRules
            styleTagOf compiled

    // ── Native CSS integration ────────────────────────────────

    /// Inline a raw CSS string inside a `<style>` tag, with optional
    /// validation controlled by `Validator.setLevel`.
    ///
    /// Validation levels:
    ///   - `Off`    — no validation (fastest, default for production)
    ///   - `Warn`   — HTML-comment warnings prepended (default)
    ///   - `Strict` — HTML-comment errors prepended
    ///
    /// Example:
    ///   styleCss ".hero { background: #667eea; padding: 2rem; }"
    let styleCss (css: string) : string =
        if String.IsNullOrWhiteSpace css then ""
        else
            let validated = Validator.validateCss css
            styleTagOf ("\n" + validated + "\n")

    // ── Scoped CSS ────────────────────────────────────────────

    /// Generate a `<style>` tag with scoped CSS selectors and
    /// return both the tag and the scope attribute for the container.
    ///
    /// The returned tuple is `(styleTag, scopeAttribute)`.
    /// Apply `scopeAttribute` to the container element to activate isolation.
    ///
    /// Example:
    ///   let styleBlock, scopeAttr = styleScoped ".title { color: red; }"
    ///   div [attr scopeAttr ""] [  ...  ]   // scope the container
    let styleScoped (css: string) : string * string =
        if String.IsNullOrWhiteSpace css then "", ""
        else
            let styleTag, scopeAttr = Scoper.scopedStyleBlock css
            styleTag, scopeAttr

    /// Generate a scoped `<style>` tag only (no scope attribute returned).
    /// Use when you already have the scope attribute from elsewhere.
    let styleScopedOnly (css: string) : string =
        styleScoped css |> fst

    // ── Zess computation expression shortcut ──────────────────

    /// Directly accept `stylesheet { ... }` computation expression
    /// results and wrap in `<style>`.  Syntactic sugar for `styleZess`.
    ///
    /// Example:
    ///   open Zest.Markup.Stylesheet.Selectors
    ///   inlineZess <| stylesheet { body [ bg "#fff" ] }
    let inline inlineZess (compiledCss: string) : string =
        styleZess compiledCss

    // ── External stylesheet helpers ───────────────────────────

    /// Generate a `<link rel="stylesheet">` tag that references an
    /// external `.zess` file.  The extension is automatically
    /// rewritten from `.zess` → `.css`.
    ///
    /// Example:
    ///   styleExternal "css/main.zess"
    ///   → <link rel="stylesheet" href="css/main.css" />
    let styleExternal (ZessPath: string) : string =
        let cssPath =
            if ZessPath.EndsWith(".zess", StringComparison.OrdinalIgnoreCase) then
                ZessPath.[..ZessPath.Length - 6] + ".css"
            else
                ZessPath
        link "stylesheet" cssPath

    /// Load an external `.zess` file from disk, compile it, and
    /// inline the result inside a `<style>` tag.
    ///
    /// The file path is resolved relative to the build working directory.
    ///
    /// Example:
    ///   styleInlineExternal "css/theme.zess"
    let styleInlineExternal (ZessPath: string) : string =
        try
            if not (File.Exists ZessPath) then
                sprintf "<!-- Zest: stylesheet not found: %s -->" ZessPath
            else
                let content = File.ReadAllText(ZessPath)
                // Use the engine-side Zess processor if available, otherwise
                // treat as plain CSS (external .zess files are pre-compiled at build time).
                // For inline usage the file content is already CSS (Zess compilation
                // happens during the asset pipeline).
                styleTagOf ("\n" + content + "\n")
        with ex ->
            sprintf "<!-- Zest: failed to read stylesheet '%s': %s -->" ZessPath ex.Message

    // ── Critical CSS extraction helper ────────────────────────

    /// Extract "above-the-fold" / critical CSS from a full stylesheet
    /// by matching selectors against a list of known critical patterns.
    ///
    /// This is a heuristic helper for performance tuning — it does not
    /// parse the DOM, only filters by selector name.
    ///
    /// Example:
    ///   criticalCss myFullCss ["body"; ".hero"; ".header"; "h1"]
    let criticalCss (fullCss: string) (criticalSelectors: string list) : string =
        if String.IsNullOrWhiteSpace fullCss || List.isEmpty criticalSelectors then fullCss
        else
            let lines = fullCss.Split('\n')
            let result = ResizeArray<string>()
            let mutable inCriticalBlock = false
            let mutable braceDepth = 0

            for line in lines do
                let trimmed = line.Trim()
                // Detect selector line (before the opening brace)
                if not inCriticalBlock && trimmed.EndsWith("{") then
                    let sel = trimmed.[..trimmed.Length - 2].Trim()
                    inCriticalBlock <-
                        criticalSelectors
                        |> List.exists (fun cs ->
                            sel.Contains(cs, StringComparison.OrdinalIgnoreCase))
                if inCriticalBlock then
                    result.Add(line)
                    braceDepth <- braceDepth + (if trimmed.Contains("{") then 1 else 0)
                                       - (if trimmed.Contains("}") then 1 else 0)
                    if braceDepth <= 0 then
                        inCriticalBlock <- false
                        braceDepth <- 0

            result |> String.concat "\n"
