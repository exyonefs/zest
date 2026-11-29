+++
title = "第 7 章 执行层：FSI、页面求值与 hook 脚本"
+++

# 第 7 章 执行层：FSI、页面求值与 hook 脚本

**受众**：编译器维护者、写 `_prebuild.fsx` / `_finalize.fsx` 的高级用户。
**代码**：`src/Zest.Compiler/Execution/**`（9 个模块）。
**核心事实**：站点里的 F# 代码（页面、F# 布局、两个 hook）全部跑在**同一个长驻 `dotnet fsi` 进程**里。

---

## 7.1 为什么是 FSI

Zest 允许页面直接写 F#，代价是解释器冷启动 3-10 秒。`FsiSession`（`Execution/FsiSession.fs:1-12`）的设计目标就是摊薄这个成本：

- 一个长驻 `dotnet fsi --quiet --nologo --readline-` 进程，跨页面、跨布局、跨构建复用；
- 通过 **stdin 交互协议**执行脚本，而不是每次 `dotnet fsi file.fsx`；
- 脚本报错**不销毁会话**（FSI 在 `#load` 失败后仍可交互），只有崩溃或超时才重建。

---

## 7.2 会话协议

```fsharp
FsiSession.tryRunScript (scriptPath: string) : (string * string) option   // :148
FsiSession.shutdown () : unit                                            // :50
FsiSession.getColdStartMs () : int64                                     // :99
FsiSession.hasErrors (stderr: string) : bool                             // :109
FsiSession.formatError (stderr: string) : string                         // :120
```

执行一次脚本的协议（`:162-212`）：

```
stdin  ← #load @"C:\...\script.fsx";;
stdin  ← printfn "___ZEST_DONE_<guid>___";;
stdout → 逐行收集，直到出现 marker 行
       （marker 可能与最后一行输出同处一行 → 取 marker 之前的子串，避免丢最后一个字符）
stderr → 等 2×25ms 无新增后才读取（错误诊断可能晚于 marker 到达）
```

- 超时 60 秒 → `kill()` + 返回 `None`，调用方回退一次性进程（`FsiRunner.runFsiOnce`）。
- 返回值只是**原始 stdout/stderr**；是否失败由 `hasErrors` 判定：包含 `error FS`、`error:`、`stdin(` 开头、`Unhandled exception` 之一。
- `argparse`/`consoleLog` 之类打到 **stderr 的调试输出**不会被误判为失败（`hasErrors` 的过滤逻辑 + `formatError` 去掉 `warning FS` / `info :`）。

---

## 7.3 页面脚本的执行环境

### 前导代码（`FsiRunner.buildPreamble`，`:83-116`）

每个页面脚本被拼接在下面这段 preamble 之后执行：

```fsharp
#r @"<隔离目录>/Zest.Markup.dll"
#r @"<隔离目录>/Zest.Compiler.dll"
open System
open System.Text.RegularExpressions
open System.Collections.Generic
open Zest.Markup
Zest.Markup.Context.ensure(@"<context.json>") |> ignore
open Zest.Markup.Dsl
open Zest.Markup.Components
open Zest.Markup.DslSugar
open Zest.Markup.Collections
open Zest.Markup.Values
open Zest.Markup.Seo
open Zest.Markup.Feeds
let page = Zest.Compiler.Rendering.PageBuilder()   // page { … } 计算表达式
let consoleLog (message: string) = eprintfn "[DEBUG] %s" message
```

推论（写页面脚本时直接可用，无需 `open`）：
- `text` / `elem` / `attr` / 各标签助手 / `h2Class` 等 → 来自 `Dsl` + `DslSugar`
- `md`、`chunk` → `Values`
- `page()`、`pages()`、`collection()`、`get()` → `Collections`
- `metaTags`、`openGraph`、`jsonLd` → `Seo`
- `rss`、`atom`、`sitemap` → `Feeds`
- `page` → `PageBuilder` 的 `page { }` 计算表达式。**刻意用 `let` 绑定而不是 `open Zest.Compiler.Rendering`**：那个命名空间带 `[<AutoOpen>]` 的 `Elements`/`Attributes`，会遮蔽上面这些字符串版助手。CE 里隐式 yield 的字符串按 HTML 原样输出。
- `consoleLog` → **stderr**，不会污染 HTML

### 上下文文件

`FsiRunner.writeContextFile`（`:55-79`）把当前构建状态写成 JSON：

```json
{ "pages": [ {"url","title","date","updated","slug","description","tags","categories","author","category"} ],
  "includes": { "header": "<html...>" },
  "siteData": { "site.title": "...", "params.x": ... } }
```

由 `Zest.Markup.Context.ensure` 在 FSI 进程内**只解析一次**并缓存（`:98-100`）。因此：
- 页面脚本读到的 `pages()` 是**元数据阶段**的快照（此时正文尚未渲染）；
- 每次构建 `resetSession()` 会生成新文件并让 FSI 重新 `ensure`，跨构建不会读到旧数据。

### 输出与注解

- 页面脚本**不返回** HTML：任何 stdout 输出都会被当作页面内容，惯例是最后一行 `printfn "%s" body`。
- `// @key value` 注解行在编译前由 `stripHeaderLines`（`:427`）剥离，因此不会触发 F# 语法错误；同时 `PageEvaluator.extractAnnotations` 已把它们解析进 `ContentPage.Data`。

### 判定与缓存

```fsharp
FsiRunner.isPageScript (filePath: string) (text: string) : bool    // :217
```

判定顺序（`:217-239`）：

1. 文件名以 `.zest.fsx` 结尾 → `true`；
2. 扩展名是 `.fsx` 或 `.md`/`.markdown` → `false`；
3. 其它情况：取**第一个非注释、非 `#r`/`#load` 的行**，若以 `render`、`page`、`page {`、`let `、`open `、`div`/`divClass`/`divC`/`h1`..`h3`/`p`/`section`/`article`/`a`/`span`/`ul`/`ol` 开头 → `true`。

这是"看起来就是页面"的启发式，因此 `.fsx` 布局永远走布局分支，不会被误判成页面。

脚本结果缓存（`:32-42`）：键 = `scriptHash(bindings, scriptText)`，即"绑定 + 源码"共同哈希；`setCacheEnabled false` 可关闭（测试用）。

### 批量求值

```fsharp
FsiRunner.evaluatePageScriptsBatch (scripts: (string * string) list)
    : Map<string, Result<string, string>>        // :569

FsiRunner.evaluatePageScriptsBatchWithBindings (tasks: (string * string * string) list)   // :484
```

做法：把所有脚本按 `#load` 顺序写进**一个**临时脚本，各自输出包在标记之间，一次会话调用拿回全部结果。这是全站构建快的根本原因，也是"某页脚本写坏会连带同批"的风险点（错误按脚本粒度回传，不会串味）。

---

## 7.4 F# 布局

```fsharp
FsiRunner.evaluateLayoutScriptsBatch (tasks) : Map<string, Result<string, string>>   // :351
FsiRunner.evaluateLayoutScript (scriptText) (content)                                // :332
```

- 布局脚本的前导代码不同（`buildLayoutPreamble`，`:255`），绑定的是 `content`、`page` 字段而非站点上下文；`page { }` 绑定与页面脚本保持一致。
- 布局链中 `.zest.fsx` / `.fsx` 层走 FSI，其余层走 Zeta（`LayoutChain.fs:295-300`）。

---

## 7.5 `PageEvaluator`：三段式页面处理

```fsharp
PageEvaluator.extractMetaWithText (filePath) (config) (text) : ContentPage option   // :164
PageEvaluator.extractMeta (filePath) (config) : ContentPage option                  // :205
PageEvaluator.buildPage (d: IDictionary<string,obj>) (config) (filePath) : ContentPage option  // :214
PageEvaluator.evaluateWithText (config) (globalData) (page) (text) : ContentPage    // :253
PageEvaluator.evaluate (config) (globalData) (page) : ContentPage                   // :385
```

三段的职责边界：

| 段 | 输入 | 输出 | 是否渲染正文 |
| --- | --- | --- | --- |
| `extractMeta*` | 源文件文本 | `ContentPage`（`Content=""`，`Data` 已填） | ❌ |
| `buildPage` | FSI 回传的注解字典 | `ContentPage`（正文=脚本 stdout） | ✅（内容来自脚本） |
| `evaluateWithText` | 已抽取元数据的页面 + 文本 | `ContentPage`（`Content` = 渲染后 HTML） | ✅ |

`evaluateWithText` 内部（`:253-380`）：
1. 若扩展名属于 `Html` 家族且内容不含 `{{`/`{%` → 原样保留；
2. `.md` → `Markdown.toHtml`；
3. `.zeta`/`.njk` → `renderZetaContent`（注入 `site.*`、`page.*`、`includes`）；
4. 计算 `Content`，**不套布局**（布局在 `LayoutChain` 阶段做）；
5. 任何渲染异常 → `Diagnostics.warn` 并回退为纯文本/空内容，绝不让单页炸掉构建。

⚠️ 该模块内部维护 `cachedZetaSiteContext` / `registeredEngines`（`:44-80`），`resetZetaCache()`（`:48`）必须在新构建开始时调用（`BuildRunner.fs:67` 已调用）。

---

## 7.6 `PageStore`：跨模块只读视图

`Execution/PageStore.fs` 是所有"需要看到全站页面"的模块的唯一数据源，全部为模块级 `ref` 单元（`:12-37`）。

| API | 行 | 用途 |
| --- | --- | --- |
| `setAllPages` / `setDraftPages` | 17/18 | 元数据阶段写入 |
| `setIncludes` | 19 | `_includes` 内容 |
| `setGlobalData` | 37 | 站点级扁平键 |
| `getPages` / `getPagesByTag` / `getPagesByDir` / `getRecentPages` | 22-30 | 查询 |
| `getPagesByDate` / `getPagesByCollection` / `getAllTags` / `getAllCategories` | 52-66 | 归档 |
| `searchPages` / `getPagesByDateRange` | 73/78 | 搜索与区间 |
| `includePartial` | 31 | 取 include 片段 |
| `getDataString` / `getDataSection` | 40/45 | 读 globalData |
| `getPagesForZeta` / `getTagsForZeta` / `getCollectionsForZeta` | 170/178/189 | 给模板的视图（带缓存） |
| `resetZetaCache` / `resetBodyCache` | 164/129 | 缓存失效 |

注意：
- `renderedBodyCache`（`:101`，加锁）缓存"已渲染正文"，因为集合视图需要 excerpt 而不想重渲染整篇；`resetBodyCache` 必须在内容阶段结束时调用。
- `pageToZetaDict`（`:132`）是页面 → 模板字典的**唯一**转换点；`page.tags` 是 `string[]`、`page.categories` 是 list，这个不对称就在这里产生。

---

## 7.7 `_prebuild.fsx`

```fsharp
PrebuildScript.run (prebuildPath: string) (config) (globalData) : PrebuildResult   // :142
```

### 注入的 API（`PrebuildScript.fs:78-86`）

| 函数 | 签名 | 效果 |
| --- | --- | --- |
| `addGlobal` | `string -> obj -> unit` | 写入模板变量（`site.*` 同级） |
| `addFilter` | `string -> string -> unit` | 注册 Zeta 过滤器，spec 为 `"upper \| trim"` 形式的管线 |
| `addGlobalFunction` | `string -> obj -> unit` | 注入可从模板调用的全局函数 |
| `loadJson` / `loadToml` / `loadEnv` | 见 `ScriptHost.commonHelpersSource`（`:251/256/271`） | 读外部数据 |
| `consoleLog` | `string -> unit` | 打印到 stderr |
| `exec` | `string -> string list -> ExecResult` | 调用外部命令（有超时与输出捕获） |

### 示例（真实可用）

```fsharp
// _prebuild.fsx
addGlobal "buildYear" (box (System.DateTime.Now.Year))
addGlobal "repoUrl" (box "https://github.com/example/repo")

let data = loadToml "data/authors.toml"
addGlobal "authors" (box data)

addFilter "shout" "upper | trim"

consoleLog "prebuild done"
```

### 结果与失败

`PrebuildResult` 含 `Globals` / `Filters` / `Functions` / `Errors`。**prebuild 失败即构建失败**（与页面脚本的"回退"策略不同）：它决定后续所有页面的变量空间，继续执行只会产出错误站点。

---

## 7.8 `_finalize.fsx`

```fsharp
FinalizeScript.run (finalizePath) (config) (outputDir) : FinalizeResult   // :292
```

### 注入的 API（`FinalizeScript.fs:189-287`）

| 函数 | 签名 | 说明 |
| --- | --- | --- |
| `readFile` / `exists` / `listFiles` / `sizeOf` | 文件系统只读 | 路径相对输出根 |
| `toJson` | `obj -> string` | 序列化 |
| `writeFile` | `string -> string -> unit` | **只能写输出目录内** |
| `rewriteFiles` | `string -> (string -> string) -> unit` | 按扩展名批量改写（`".html"`） |
| `formatHtml` / `minifyHtml` | `string -> string` | `Formatting.formatDefault` / `minifySafe` |
| `formatCss` / `minifyCss` | `string -> string` | CSS 整形/压缩 |
| `formatJs` / `minifyJs` | `string -> string` | JS 整形/压缩 |
| `md` | `string -> string` | Markdown → HTML（与站点同一渲染器） |
| `processImages` | `ImageOptions -> ImageReport` | 图片转码/缩放（见 7.9） |
| `setFailOnError` | `bool -> unit` | `false` 时 finalize 报错只警告、不置构建失败 |
| 共享助手 | `loadJson` / `loadToml` / `loadEnv` / `consoleLog` / `exec` | 同 prebuild |

### 示例（真实可用）

```fsharp
// _finalize.fsx —— 压缩 HTML 并生成一份大小报告
rewriteFiles ".html" minifyHtml

let files = listFiles "."
let total = files |> List.sumBy sizeOf
consoleLog (sprintf "output: %d files, %d bytes" files.Length total)

writeFile "build-report.json" (toJson {| files = files.Length; bytes = total |})
```

### 重要语义

- **只在构建成功后执行**（`config.FinalizeOnError = true` 时例外，见 `BuildRunner.fs:274`）。
- `rewriteFiles` 的 `transform` 是 `string -> string`，**在 FSI 进程内**执行——所以能调用上面所有助手。
- 失败判定靠 stderr 诊断（`ScriptHost.RunResult`）；`setFailOnError false` 写一个标志文件，宿主读后降级为警告（`FinalizeScript.fs:83-86/313`）。

---

## 7.9 `DslAssembly`：程序集隔离

`Execution/DslAssembly.fs` 解决一个具体问题：FSI 自带的 `FSharp.Core` 版本可能与 `Zest.Markup.dll` 要求的版本冲突。

- `findDslDll()`（`:18`）在多个候选位置找 `Zest.Markup.dll`（程序集目录、`src/Zest.Markup/bin/{Release,Debug}/net10.0`、向上递归）；
- `getIsolatedDslDll()`（`:81`）把 `Zest.Markup.dll` **及其同目录依赖**复制到临时目录，并把该目录的 DLL 集合签名作为缓存键（`:67`）；
- 前导代码只 `#r` 隔离目录里的 DLL，`FSharp.Core` 仍由宿主 app base 解析。

> 推论：新增 Markup 的传递依赖时，隔离缓存会自动失效（签名含全部 DLL），但仍建议清理 `%TEMP%` 下旧隔离目录排查环境问题。

---

## 7.10 注意事项

1. **stdout 是 HTML 通道**：页面脚本里任何 `printfn` 都会进页面；调试请用 `consoleLog`（stderr）。
2. **页面脚本失败会静默降级**为 Markdown 模式；看到"页面内容变成源码"先查 `Script evaluation failed` 警告。
3. **单次求值 60 秒硬超时**，超时会杀掉整个会话；大循环/网络调用请拆到 `_prebuild.fsx`。
4. **FSI 进程跨构建常驻**，CLI 退出时 `finally` 必须 `FsiSession.shutdown()`，否则残留子进程。
5. **`PageStore` 是全局可变状态**，并行阶段只读；任何"写入"都必须发生在 `setAllPages` 之前或 `reset*` 之后。
6. **hook 脚本能写文件**：`writeFile` 的路径校验在注入代码里，不要在 FSI 侧绕过它直接 `File.WriteAllText`（可以，但会失去边界保护）。
7. **`addFilter` 只接受规格字符串**，不能传 F# 函数（跨进程限制）。
8. **同一个 FSI 会话里 `#r` 是永久生效的**：隔离目录变化后若未重启会话，仍加载旧程序集；`resetSession()` 只换上下文文件，不换进程。
