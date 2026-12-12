# Zest.Zeta

**Zeta** is a Nunjucks-compatible template engine written in F#. It supports
variables, filters, inheritance (`extends` / `block`), includes, macros,
`if` / `for` / `set` / `with`, raw blocks and safe-by-default HTML escaping.
This package is the engine on its own — it has no dependency on Zest and no
third-party dependencies.

## Install

```bash
dotnet add package Zest.Zeta
```

## Use

```fsharp
open System.Collections.Generic
open Zest.Zeta

let engine = Engine()

let context =
    Dictionary<string, obj>([
        "name", box "world"
        "items", box [| "a"; "b" |]
    ]) :> IDictionary<string, obj>

match engine.Render "Hello {{ name }}!" context with
| Ok html -> printfn "%s" html
| Error err -> eprintfn "%O" err
```

`Render` returns `Result<string, ZetaError>`, with the source line attached to
runtime errors. `RenderFile` adds an mtime-keyed file cache.

### Includes and inheritance

```fsharp
engine.SetLoadFile(fun path ->
    if System.IO.File.Exists path then Ok(System.IO.File.ReadAllText path)
    else Error("Template not found: " + path))
```

`{% include %}` and `{% extends %}` resolve through the loader; the default
loader reads the path directly. Paths are confined to the working directory by
`ZetaPaths.resolveWithinRoot`, so a template cannot read outside the site root.

### Markdown blocks

`{% markdown %}` calls an injected renderer, which keeps the engine free of a
Markdown dependency:

```fsharp
engine.SetMarkdownRenderer(fun md -> MyMarkdown.toHtml md)
```

### Filters

```fsharp
engine.RegisterFilter "upper" (fun value _ ->
    box (string value).ToUpperInvariant())
```

## Layout

| Path | Responsibility |
| --- | --- |
| `Model/` | Public `ZetaError` and `ZetaFilter` contracts. |
| `Runtime/` | Include/extends path resolution. |
| `Syntax/` | Tokens and token ranges (internal representation). |
| `Parsing/` | Tokenizer and block collector. |
| `Evaluation/` | Expression compiler and evaluator. |
| `Rendering/` | Renderer with escaping, inheritance, macros and control flow. |
| `Engine.fs` | Public engine facade (render, file loader, filters, caches). |

## Scope

The engine is host-agnostic: it does not know about Zest's layouts, includes
directories or site context. Zest layers those conventions on top in
`Zest.Compiler.Templating.ZetaHost`.

## License

Apache-2.0.
