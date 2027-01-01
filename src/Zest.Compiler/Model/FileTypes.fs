namespace Zest.Compiler.Model
open System.IO

// ============================================================
// FileTypes — Central registry of file types
// ============================================================
// Single source of truth for all file extensions recognized by
// the Zest build pipeline. Replaces scattered hardcoded strings
// across FrontMatterParser, LayoutChain, PageEvaluator, etc.
//
// Usage: reference these constants instead of literal ".zeta" /
// ".zess" / etc. to keep extension handling consistent and
// discoverable. F# [<Literal>] values are usable in pattern matches.
// ============================================================

/// File extension constants grouped by category.
module FileTypes =

    // ── Template / content extensions ──────────────────────

    /// Zest Page — the only F# script extension that receives a route.
    /// Files ending in this suffix are discovered as Zest pages.
    [<Literal>]
    let ZestScript = ".zest.fsx"

    /// Generic F# script. Never routed: discovery ignores plain `.fsx`
    /// entirely, so helper/build scripts can live beside pages.
    [<Literal>]
    let FSharpScript = ".fsx"

    /// Standard Markdown.
    [<Literal>]
    let Markdown = ".md"

    /// Long-form Markdown extension.
    [<Literal>]
    let MarkdownLong = ".markdown"

    /// Djot markup — rendered by the bundled Zest.Djot engine.
    [<Literal>]
    let Djot = ".djot"

    /// Short Djot suffix — the form djot.net's own tooling produces.
    /// Treated exactly like `.djot` everywhere in the build.
    [<Literal>]
    let DjotShort = ".dj"

    /// Plain HTML (Zeta-preprocessed when template syntax detected).
    [<Literal>]
    let Html = ".html"

    /// HTML alternate extension.
    [<Literal>]
    let HtmlLong = ".htm"

    /// Zeta template — Zest's template language. `.zeta` is the native
    /// extension for layouts, includes and templated pages.
    [<Literal>]
    let Zeta = ".zeta"

    /// Nunjucks-compatible template. Zeta is a separate F# engine that
    /// implements Nunjucks syntax, so `.njk` files are rendered by Zeta
    /// rather than by Nunjucks itself.
    [<Literal>]
    let Nunjucks = ".njk"

    // ── Style extensions ───────────────────────────────────

    /// Zess stylesheet (CSS superset with nesting/vars).
    [<Literal>]
    let Zess = ".zess"

    /// Plain CSS.
    [<Literal>]
    let Css = ".css"

    /// Prefix that marks a stylesheet as a partial. `_name.zess` is a fragment
    /// inlined by the `@use` of an entry sheet, so it is never compiled into a
    /// stylesheet of its own.
    [<Literal>]
    let PartialPrefix = "_"

    // ── Data / config extensions ───────────────────────────

    /// TOML (site config & global data). Zest has no YAML format.
    [<Literal>]
    let Toml = ".toml"

    // ── Script / asset extensions ──────────────────────────

    /// Client-side JavaScript (copied as-is to output).
    [<Literal>]
    let JavaScript = ".js"

    // ── Image extensions ───────────────────────────────────

    [<Literal>]
    let Png = ".png"

    [<Literal>]
    let Jpg = ".jpg"

    [<Literal>]
    let Jpeg = ".jpeg"

    [<Literal>]
    let Svg = ".svg"

    [<Literal>]
    let Gif = ".gif"

    [<Literal>]
    let Webp = ".webp"

    // ── Aggregate sets ─────────────────────────────────────

    /// Every extension rendered by the Zeta engine: `.html` first, then the
    /// native `.zeta` and the Nunjucks-compatible `.njk` (an HTML file is a
    /// template whenever it carries `{{ }}` / `{% %}` syntax). This is also
    /// the extension lookup order used when a template refers to another one
    /// by bare name (`{% extends "base" %}`), so the two roles share one list.
    let ZetaFamily =
        [ Html; Zeta; Nunjucks ]

    /// Every suffix the Djot engine renders. Both spellings are content;
    /// keeping them in one list is what stops `.dj` from being discovered
    /// but silently dropped.
    let DjotExtensions = [ Djot; DjotShort ]

    /// All content extensions processed by the build pipeline.
    /// Includes Zest Pages, Markdown, `.htm`, and the Zeta family (which
    /// already carries `.html`).
    /// Plain `.fsx` is deliberately absent — those scripts are not content.
    let Content =
        [ ZestScript; Markdown; MarkdownLong; Djot; DjotShort; HtmlLong ]
        @ ZetaFamily

    /// All asset extensions (copied or lightly processed, not rendered as pages).
    let Assets =
        [ Zess; Css; JavaScript; Png; Jpg; Jpeg; Svg; Gif; Webp ]

    /// <summary>Check if a path has one of the Zeta-family extensions.</summary>
    /// <param name="path">File path to check (case-insensitive).</param>
    let isZetaFamily (path: string) =
        ZetaFamily
        |> List.exists (fun ext -> path.EndsWith(ext, System.StringComparison.OrdinalIgnoreCase))

    /// <summary>Check if a path is a content/template file.</summary>
    /// <param name="path">File path to check (case-insensitive).</param>
    let isContent (path: string) =
        Content
        |> List.exists (fun ext -> path.EndsWith(ext, System.StringComparison.OrdinalIgnoreCase))

    /// <summary>Check if a path carries a Djot suffix (<c>.djot</c> or <c>.dj</c>).</summary>
    /// <param name="path">File path or bare extension to check (case-insensitive).</param>
    let isDjot (path: string) =
        not (isNull path) &&
        DjotExtensions
        |> List.exists (fun ext -> path.EndsWith(ext, System.StringComparison.OrdinalIgnoreCase))

    /// <summary>Check if a path is an asset file.</summary>
    /// <param name="path">File path to check (case-insensitive).</param>
    let isAsset (path: string) =
        Assets
        |> List.exists (fun ext -> path.EndsWith(ext, System.StringComparison.OrdinalIgnoreCase))

    /// <summary>True when a stylesheet is a partial (<c>_name.zess</c>).</summary>
    /// <remarks>
    /// The asset writer compiles every <c>.zess</c> it finds into a same-named
    /// <c>.css</c>. A partial is only ever a fragment of the entry sheet that
    /// imports it, so it is skipped instead of published — the same
    /// underscore-means-private rule the content pipeline applies to paths.
    /// </remarks>
    let isZessPartial (path: string) =
        not (isNull path) &&
        Path.GetFileName(path).StartsWith(PartialPrefix, System.StringComparison.Ordinal)

    // ── Routing guards ──────────────────────────────────────

    /// Site configuration file name (project root).
    [<Literal>]
    let ConfigFileName = "_config.toml"

    /// Pre-build script file name (project root, exact match).
    [<Literal>]
    let PrebuildScriptFileName = "_prebuild.fsx"

    /// Post-build script file name (project root, exact match).
    [<Literal>]
    let FinalizeScriptFileName = "_finalize.fsx"

    /// Compatibility spelling for the post-build script. Identical to
    /// `_finalize.fsx`; providing both is a warning and suppresses the stage.
    [<Literal>]
    let PostbuildScriptFileName = "_postbuild.fsx"

    /// Every special file Zest recognises. All live at the project root, are
    /// read directly by the CLI/build engine, and must never be discovered,
    /// evaluated, or routed as pages.
    ///
    ///   `_config.toml`    — declarative site configuration
    ///   `_prebuild.fsx`   — dynamic pre-build script (global data, hooks)
    ///   `_finalize.fsx`   — dynamic post-build script (validate, index)
    ///   `_postbuild.fsx`  — compatibility alias for `_finalize.fsx`
    let ReservedFileNames =
        set [ ConfigFileName; PrebuildScriptFileName; FinalizeScriptFileName; PostbuildScriptFileName ]

    /// <summary>True when the file is a Zest Page (<c>*.zest.fsx</c>).</summary>
    /// <remarks>
    /// Matches the whole file name rather than <c>Path.GetExtension</c>, because
    /// the extension of "page.zest.fsx" is ".fsx" — an extension-only test
    /// cannot tell a Zest page from an ordinary F# script.
    /// </remarks>
    let isZestPage (path: string) =
        not (isNull path) &&
        path.EndsWith(ZestScript, System.StringComparison.OrdinalIgnoreCase)

    /// <summary>True when the file is an ordinary F# script (<c>*.fsx</c>),
    /// i.e. not a Zest Page. These files get no route.</summary>
    let isPlainFSharpScript (path: string) =
        not (isNull path) &&
        path.EndsWith(FSharpScript, System.StringComparison.OrdinalIgnoreCase) &&
        not (isZestPage path)

    /// <summary>True when the file is one of the two reserved special files
    /// (<c>_config.toml</c> or <c>_prebuild.fsx</c>). Never routed.</summary>
    let isReservedFile (path: string) =
        not (isNull path) &&
        ReservedFileNames.Contains(Path.GetFileName(path).ToLowerInvariant())
