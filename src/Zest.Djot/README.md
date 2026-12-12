# Zest.Djot

**Djot markup for .NET** — a faithful F# port of the reference
[djot.lua](https://github.com/jgm/djot.lua) parser and HTML renderer.

The library is self-contained: its only dependency is `FSharp.Core`, so it can
be used by any .NET project, with or without Zest.

## Install

```bash
dotnet add package Zest.Djot
```

## Use

```fsharp
open Zest.Djot

// Markup → HTML
let html = Djot.toHtml "This is *djot* and **this is strong**."
// <p>This is <em>djot</em> and <strong>this is strong</strong>.</p>

// Parse once, render many times
let doc = Djot.parse source
let html = Djot.renderHtml doc
let tree = Djot.renderAstPretty doc
```

Everything the reference implementation's markup pipeline exposes is available:
the block and inline parsers, attribute parsing, the AST, HTML rendering, the
pretty AST printer, and the streaming event API (`Djot.parseEvents`).

The Lua filter engine (`djot/filter.lua`) and JSON AST serialization are not
ported; the AST is exposed as strongly typed `Node` objects instead.

## Adapter contract

`Zest.Djot.Adapter` defines `IMarkupRenderer` / `MarkupFormat`, a tiny contract
that lets a static-site pipeline treat Djot as another markup dialect without
depending on Zest itself. `DjotRenderer` is the built-in implementation.

## Layout

| Path | Responsibility |
| --- | --- |
| `Primitives/` | Lua-compatible string scanning and the incremental attribute parser. |
| `Model/` | The AST node, attribute map, parser events and warnings. |
| `Parsing/` | Inline parser, block parser and AST construction. |
| `Rendering/` | HTML renderer and the pretty AST printer. |
| `Adapter/` | `IMarkupRenderer` / `MarkupFormat` and the Djot implementation. |
| `Djot.fs` | The public façade (`parse`, `renderHtml`, `parseEvents`, …). |

## Behaviour

The port is validated against the reference djot.lua test corpus (the
`test/*.test` fixtures, excluding the Lua-filter cases), so the HTML and AST
output stay compatible with the original implementation.

## License

Apache-2.0. The original djot.lua is MIT-licensed by John MacFarlane.
