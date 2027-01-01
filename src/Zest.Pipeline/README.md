# Zest.Pipeline

Zest's internal shared library for ordered document, media and runtime operations. It is compiled into the `zest` tool and is not published as a separate package. A pipeline owns only stage order and failure position; the host owns site layout, script names, root binding and release policy.

```fsharp
open Zest.Pipeline

type Site = { Root: string; Pages: int }

let pipeline =
    Pipeline.Empty
        .Then("rewrite-html", fun site ->
            Files.rewriteFiles site.Root ".html" Formatting.minifySafe
            Ok site)
        .ThenTransform("count-pages", fun site ->
            { site with Pages = (Files.listFiles site.Root "").Length })

match pipeline.Run { Root = outputDir; Pages = 0 } with
| Ok state -> printfn "finished: %d pages" state.Pages
| Error failure ->
    printfn "stage '%s' failed after %A: %s"
        failure.FailedStage failure.CompletedStages failure.Message
```

The helpers remain directly usable when a pipeline is unnecessary:

```fsharp
let html = Formatting.formatDefault sourceHtml
let css = Formatting.minifyCss sourceCss
let fragment = Markdown.toHtml "## Heading"

Files.writeFile outputDir "search.json" (Data.toJson index)

let report =
    ImageProcessor.defaults outputDir sourceDir
    |> fun options -> ImageProcessor.processImages { options with Quality = 75 }
```

## Modules

| API | Responsibility |
|---|---|
| `Pipeline` | Ordered typed stages, state passing and structured failure reporting |
| `Formatting` | HTML, CSS and JavaScript formatting and minification |
| `Markdown` | Markdig-backed Markdown rendering with URL sanitisation |
| `ImageProcessor` | Resize, re-encode, variant and rewrite image references |
| `Files` | Rooted read/list/size/write helpers and extension rewrites |
| `Data` | JSON, flat TOML, environment variables and JSON serialisation |
| `Processes` | Captured external command execution |
| `Logging` | Tagged diagnostic output |

`Files.writeFile` refuses targets outside the supplied output root. ImageSharp is pinned to the 3.1 line, the last Apache-2.0 release line.
