# Zest.Zess

**Zess** is a CSS superset and stylesheet build engine: nesting, `let` bindings,
math expressions, colour functions, mixins, `@if` / `@each` / `@for`, definition
modules, `@bundle` composition and `@apply` utilities, compiled to standard CSS.
This package is the compiler on its own — it has no dependency on Zest and no
third-party dependencies. It emits expanded CSS only; minification is a
post-compilation concern owned by `Zest.Pipeline`.

## Install

```bash
dotnet add package Zest.Zess
```

## Use

```fsharp
open Zest.Zess

// Source text → CSS
let css = Zess.processText """
let primary = #3b82f6
.a { color: $primary; }
"""

// Source text → (CSS with inline source map, source map JSON)
let cssWithMap, mapJson = Zess.processTextWithMap "style.zess" source

// A file → CSS string, using the on-disk compilation cache
let css = Zess.processFile "assets/style.zess"

// A file → CSS written next to the target
Zess.processFileTo "assets/style.zess" "_site/assets/style.css" |> ignore

// A whole tree → the same relative tree of .css files
let compiled = Bundle.compileDirectory "assets" "_site/assets"
```

`processTextWithBase` resolves `@use` imports relative to an explicit base
directory when the source did not come from a file. `clearCaches` resets the
in-memory result and file caches.

### Bundled builds

`ZessBuilder` compiles one or more entries through a shared, content-addressed
build graph. `@use` imports definitions without emitting the module's CSS;
`@bundle` is the only directive that places another file's CSS into the output.
Bundles accept globs, exclusions, cascade layers and recursive references.

```zess
@use "./tokens.zess" as tokens with ($primary: #0f766e);

@bundle "./reset.css" into layer(reset);
@bundle "./components/*.zess" except "**/_*.zess" into layer(components);
```

```fsharp
let options = {
    ZessBuildOptions.Create("assets/styles") with
        CacheDirectory = Some ".zess-cache"
        AssetMode = RootRelative
}

let builder = ZessBuilder(options)
let result = builder.BuildTo([ "site.zess" ], "_site/assets/styles")

if not result.Success then
    for diagnostic in result.Diagnostics do
        eprintfn "%s %s:%d %s" diagnostic.Code diagnostic.File diagnostic.Line diagnostic.Message
```

Each entry produces one CSS file. `RootRelative` rewrites relative `url()`
values against the file that declared them; `BuildTo` copies referenced assets
under the same project-relative path. Rebuilding unchanged content reuses
compiled fragments in memory and, when `CacheDirectory` is set, across
processes. Source content is hashed, so preserving timestamps cannot produce a
stale stylesheet.

## Layout

The directory layout follows the same layered structure as `Zest.Zeta`:

| Path | Responsibility |
| --- | --- |
| `Model/` | Public build contracts: options, diagnostics, results, assets. |
| `Runtime/` | Path globbing, content-addressed artifact storage, and legacy file caches. |
| `Syntax/` | The Zess AST (`ZessNode`, `Declaration`, `SourcePos`). |
| `Parsing/` | Shared scanning helpers, block parsers, top-level directive scanning. |
| `Evaluation/` | Values, colours, math, built-ins, module interfaces, bundle evaluation. |
| `Rendering/` | The CSS writer and source-map builder. |
| `Engine.fs` | Build orchestration and the public `ZessBuilder` / `Zess` entry points. |

## Scope

The compiler is deliberately host-agnostic: it does not know about `_site`,
`assets` or Zest's build pipeline. `Bundle.compileDirectory` only preserves
relative paths; choosing where the output tree lives is the host's job.

## License

Apache-2.0.
