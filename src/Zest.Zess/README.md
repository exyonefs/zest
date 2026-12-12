# Zest.Zess

**Zess** is a CSS superset: nesting, `let` bindings, math expressions, colour
functions, mixins, `@if` / `@each` / `@for`, `@use` modules and `@apply`
utilities, compiled to standard CSS. This package is the compiler on its own —
it has no dependency on Zest and no third-party dependencies.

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

## Layout

| Path | Responsibility |
| --- | --- |
| `Syntax/` | The Zess AST (`ZessNode`, `Declaration`, `SourcePos`). |
| `Parsing/` | Shared scanning helpers, brace-mode parser, indentation-mode parser, and the mode-detecting entry point. |
| `Evaluation/` | Value resolution, colour pipeline, math evaluator, built-in functions, built-in stylesheets, `@use` resolution. |
| `Rendering/` | The CSS writer and source-map builder. |
| `Runtime/` | The mtime + SHA-256 compilation cache with `@use` dependency tracking. |
| `Zess.fs` | Public compiler facade. |
| `Bundle.fs` | Directory-level batch compilation helper. |

## Scope

The compiler is deliberately host-agnostic: it does not know about `_site`,
`assets` or Zest's build pipeline. `Bundle.compileDirectory` only preserves
relative paths; choosing where the output tree lives is the host's job.

## License

Apache-2.0.
