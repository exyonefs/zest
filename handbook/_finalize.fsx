// _finalize.fsx — 构建后脚本，在 _site 写完之后拿到全部产物，做两件 HTML 后处理：
//
//   1. 把 Markdown 里指向 `.md` 的交叉引用改写成真实路由。
//      手册正文大量使用 [第 3 章](03-build-pipeline.md) 这种 GitHub 上可点的写法，
//      渲染后必须指向 /03-build-pipeline/ ，否则线上全部 404。
//   2. 按 ZEST_BASE_PATH 给站内绝对链接加前缀，让同一份源码既能部署在域名根，
//      也能部署在 GitHub Pages 的项目子路径（/<repo>/）下。

open System
open System.IO
open System.Text.RegularExpressions

// -- 1. 源文件名 → 站点路由 ------------------------------------------------

let routeOfSource =
    pages
    |> List.map (fun page -> Path.GetFileName page.source, page.route)
    |> Map.ofList

// href="03-build-pipeline.md#..." → href="/03-build-pipeline/#..."
let rewriteMarkdownLinks (html: string) =
    Regex.Replace(
        html,
        "href=\"([^\":#]*?\\.md)(#[^\"]*)?\"",
        MatchEvaluator(fun m ->
            match Map.tryFind (Path.GetFileName m.Groups.[1].Value) routeOfSource with
            | Some route -> sprintf "href=\"%s%s\"" route m.Groups.[2].Value
            | None -> m.Value))

// -- 2. 部署前缀 ------------------------------------------------------------

// CI 设置 ZEST_BASE_PATH=/<repo>（项目页）；用户/组织页或自定义域名留空即可。
let basePath =
    match loadEnv "ZEST_BASE_PATH" with
    | Some value when value.Trim() <> "" && value.Trim() <> "/" ->
        let trimmed = value.Trim().Trim('/')
        if trimmed = "" then "" else "/" + trimmed
    | _ -> ""

let applyBasePath (html: string) =
    if basePath = "" then
        html
    else
        // Skip links that already carry the prefix: incremental rebuilds run this
        // hook over output files that a previous build may already have rewritten.
        let segment = Regex.Escape(basePath.TrimStart('/'))
        let attributePattern = "(href|src)=\"/(?!/|" + segment + "/)"
        let urlPattern = "url\\(/(?!/|" + segment + "/)"
        html
        |> fun h -> Regex.Replace(h, attributePattern, sprintf "$1=\"%s/" basePath)
        |> fun h -> Regex.Replace(h, urlPattern, sprintf "url(%s/" basePath)

// 注入的 minifyHtml 走 Safe 档（保留注释与空白），压不出多少体积；
// 这里直接用 Extreme 档，<pre>/<script>/<style>/<textarea> 的内容不受影响。
let minifyHtmlFull (html: string) : string =
    Zest.Compiler.Rendering.Formatting.minifyDefault html

// HTML 先改写链接、再加部署前缀，最后压缩；CSS 与 JS 各自独立处理。
rewriteFiles ".html" (fun html ->
    html
    |> rewriteMarkdownLinks
    |> applyBasePath
    |> minifyHtmlFull)

rewriteFiles ".css" minifyCss
rewriteFiles ".js" minifyJs

consoleLog (
    sprintf "handbook ready — %d pages, %d ms, base path '%s'"
        build.page_count
        build.duration_ms
        (if basePath = "" then "/" else basePath)
)
