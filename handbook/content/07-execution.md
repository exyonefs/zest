+++
title = "第 7 章 执行层：FSI、页面求值与 hook 脚本"
+++

# 第 7 章 执行层：FSI、页面求值与 hook 脚本

**写给**：编译器维护者，以及要写 `_prebuild.fsx` / `_finalize.fsx` 的高级用户。
**代码**：`src/Zest.Compiler/Execution/**`（9 个模块）。
**先记住一件事**：站点里的 F# 代码——页面、F# 布局、两个 hook——全跑在**同一个长驻 `dotnet fsi` 进程**里。

---

## 7.1 为什么用 FSI

页面能直接写 F#，代价是解释器冷启动要 3 到 10 秒。`FsiSession`（`Execution/FsiSession.fs:1-12`）就是为摊薄这笔开销设计的：

- 起一个长驻的 `dotnet fsi --quiet --nologo --readline-` 进程，跨页面、跨布局、跨构建复用；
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

执行一个脚本的协议（`:162-212`）：

```
stdin  ← #load @"C:\...\script.fsx";;
stdin  ← printfn "___ZEST_DONE_<guid>___";;
stdout → 逐行收集，直到出现 marker 行
       （marker 可能与最后一行输出同处一行 → 取 marker 之前的子串，避免丢最后一个字符）
stderr → 等 2×25ms 无新增后才读取（错误诊断可能晚于 marker 到达）
```

- 超过 60 秒 → `kill()` 并返回 `None`，调用方改走一次性进程（`FsiRunner.runFsiOnce`）。
- 返回值只是**原始 stdout/stderr**，失败与否由 `hasErrors` 判断：命中 `error FS`、`error:`、`stdin(` 开头、`Unhandled exception` 之一。
- `argparse`/`consoleLog` 这类打到 **stderr 的调试输出**不会被误判成失败（`hasErrors` 的过滤逻辑，加上 `formatError` 去掉 `warning FS` / `info :`）。

---

## 7.3 页面脚本的执行环境

### 前导代码（`FsiRunner.buildPreamble`，`:83-116`）

每个页面脚本都拼接在这段 preamble 之后执行：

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

由此可以直接推出：写页面脚本时这些随时可用，不用自己 `open`。

- `text` / `elem` / `attr` / 各标签助手 / `h2Class` 等 → 来自 `Dsl` 与 `DslSugar`
- `md`、`chunk` → `Values`
- `page()`、`pages()`、`collection()`、`get()` → `Collections`
- `metaTags`、`openGraph`、`jsonLd` → `Seo`
- `rss`、`atom`、`sitemap` → `Feeds`
- `page` → `PageBuilder` 的 `page { }` 计算表达式。这里**刻意用 `let` 绑定，而不是 `open Zest.Compiler.Rendering`**：那个命名空间带着 `[<AutoOpen>]` 的 `Elements`/`Attributes`，会把上面这些字符串版助手盖掉。CE 里隐式 yield 的字符串按 HTML 原样输出。
- `consoleLog` → 走 **stderr**，不会污染 HTML

### 上下文文件

`FsiRunner.writeContextFile`（`:55-79`）把当前构建状态写成 JSON：

```json
{ "pages": [ {"url","title","date","updated","slug","description","tags","categories","author","category"} ],
  "includes": { "header": "<html...>" },
  "siteData": { "site.title": "...", "params.x": ... } }
```

`Zest.Markup.Context.ensure` 在 FSI 进程内**只解析一次**并缓存（`:98-100`）。于是有两条推论：

- 页面脚本读到的 `pages()` 是**元数据阶段**的快照，那时正文还没渲染；
- 每次构建 `resetSession()` 都会生成新文件、让 FSI 重新 `ensure`，跨构建读不到旧数据。

### 输出与注解

- 页面脚本**不返回** HTML：stdout 上输出什么，什么就是页面内容，惯例是最后一行 `printfn "%s" body`。
- `// @key value` 注解行在编译前被 `stripHeaderLines`（`:427`）剥掉，不会触发 F# 语法错误；同时 `PageEvaluator.extractAnnotations` 早已把它们解析进 `ContentPage.Data`。

### 判定与缓存

```fsharp
FsiRunner.isPageScript (filePath: string) (text: string) : bool    // :217
```

判定顺序（`:217-239`）：

1. 文件名以 `.zest.fsx` 结尾 → `true`；
2. 扩展名是 `.fsx` 或 `.md`/`.markdown` → `false`；
3. 其余情况：取**第一个非注释、非 `#r`/`#load` 的行**，若以 `render`、`page`、`page {`、`let `、`open `、`div`/`divClass`/`divC`/`h1`..`h3`/`p`/`section`/`article`/`a`/`span`/`ul`/`ol` 开头 → `true`。

这是「看着像页面」的启发式判断。也正因如此，`.fsx` 布局永远走布局分支，不会被误判成页面。

脚本结果缓存（`:32-42`）：键是 `scriptHash(bindings, scriptText)`，也就是「绑定 + 源码」一起哈希；测试时可 `setCacheEnabled false` 关掉。

### 批量求值

```fsharp
FsiRunner.evaluatePageScriptsBatch (scripts: (string * string) list)
    : Map<string, Result<string, string>>        // :569

FsiRunner.evaluatePageScriptsBatchWithBindings (tasks: (string * string * string) list)   // :484
```

做法很直接：把所有脚本按 `#load` 顺序写进**一个**临时脚本，各自的输出包在标记之间，一次会话调用拿回全部结果。全站构建快，根子在这里；风险也在这里——某页脚本写坏会拖累同批，好在错误按脚本粒度回传，不会串。

---

## 7.4 F# 布局

```fsharp
FsiRunner.evaluateLayoutScriptsBatch (tasks) : Map<string, Result<string, string>>   // :351
FsiRunner.evaluateLayoutScript (scriptText) (content)                                // :332
```

- 布局脚本的前导代码是另一份（`buildLayoutPreamble`，`:255`），绑定 `content` 与 `page` 字段，而不是站点上下文；`page { }` 的绑定与页面脚本保持一致。
- 布局链里 `.zest.fsx` / `.fsx` 层走 FSI，其余层走 Zeta（`LayoutChain.fs:295-300`）。

---

## 7.5 `PageEvaluator`：三段式页面处理

```fsharp
PageEvaluator.extractMetaWithText (filePath) (config) (text) : ContentPage option   // :164
PageEvaluator.extractMeta (filePath) (config) : ContentPage option                  // :205
PageEvaluator.buildPage (d: IDictionary<string,obj>) (config) (filePath) : ContentPage option  // :214
PageEvaluator.evaluateWithText (config) (globalData) (page) (text) : ContentPage    // :253
PageEvaluator.evaluate (config) (globalData) (page) : ContentPage                   // :385
```

三段各管什么：

| 段 | 输入 | 输出 | 是否渲染正文 |
| --- | --- | --- | --- |
| `extractMeta*` | 源文件文本 | `ContentPage`（`Content=""`，`Data` 已填） | ❌ |
| `buildPage` | FSI 回传的注解字典 | `ContentPage`（正文=脚本 stdout） | ✅（内容来自脚本） |
| `evaluateWithText` | 已抽取元数据的页面 + 文本 | `ContentPage`（`Content` = 渲染后 HTML） | ✅ |

`evaluateWithText` 内部（`:253-380`）按顺序做五件事：

1. 扩展名属于 `Html` 家族且内容不含 `{{`/`{%` → 原样保留；
2. `.md` → `Markdown.toHtml`；
3. `.zeta`/`.njk` → `renderZetaContent`（注入 `site.*`、`page.*`、`includes`）；
4. 算出 `Content`，**不套布局**（布局归 `LayoutChain` 阶段）；
5. 任何渲染异常 → `Diagnostics.warn` 之后退回纯文本或空内容，绝不让单页炸掉整次构建。

⚠️ 模块内部维护 `cachedZetaSiteContext` / `registeredEngines`（`:44-80`），`resetZetaCache()`（`:48`）必须在新构建开始时调用；`BuildRunner.fs:67` 已经调了。

---

## 7.6 `PageStore`：跨模块只读视图

`Execution/PageStore.fs` 是所有「要看全站页面」的模块的唯一数据源，内部全是模块级 `ref` 单元（`:12-37`）。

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

两点要注意：

- `renderedBodyCache`（`:101`，加锁）缓存「已渲染正文」。集合视图只需要 excerpt，不想重渲染整篇。内容阶段结束时必须调 `resetBodyCache`。
- `pageToZetaDict`（`:132`）是页面转模板字典的**唯一**转换点。`page.tags` 是 `string[]`、`page.categories` 是 list，这个不对称就是在这儿产生的。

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

`PrebuildResult` 含 `Globals` / `Filters` / `Functions` / `Errors`。**prebuild 失败就是构建失败**，这一点与页面脚本的「回退」策略不同：它决定了后面所有页面的变量空间，硬着头皮跑下去只会产出一个错站点。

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
| `setFailOnError` | `bool -> unit` | `false` 时 finalize 报错只警告，不置构建失败 |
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

- **默认只在构建成功后执行**，`config.FinalizeOnError = true` 时例外（见 `BuildRunner.fs:274`）。
- `rewriteFiles` 的 `transform` 是 `string -> string`，**在 FSI 进程内**执行，所以上面那些助手它都能调。
- 失败与否看 stderr 诊断（`ScriptHost.RunResult`）；`setFailOnError false` 会写一个标志文件，宿主读到后降级为警告（`FinalizeScript.fs:83-86/313`）。

---

## 7.9 `DslAssembly`：程序集隔离

`Execution/DslAssembly.fs` 解决的是一个很具体的问题：FSI 自带的 `FSharp.Core` 版本，可能与 `Zest.Markup.dll` 要求的版本打架。

- `findDslDll()`（`:18`）在几个候选位置找 `Zest.Markup.dll`：程序集目录、`src/Zest.Markup/bin/{Release,Debug}/net10.0`、逐级向上递归；
- `getIsolatedDslDll()`（`:81`）把 `Zest.Markup.dll` **连同同目录依赖**复制到临时目录，并用该目录的 DLL 集合签名作缓存键（`:67`）；
- 前导代码只 `#r` 隔离目录里的 DLL，`FSharp.Core` 仍由宿主 app base 解析。

> 由此可以推论：新增 Markup 的传递依赖时，隔离缓存会自动失效（签名含全部 DLL）。不过排查环境问题时，仍建议先清 `%TEMP%` 下的旧隔离目录。

---

## 7.10 注意事项

1. **stdout 是 HTML 通道**：页面脚本里任何 `printfn` 都会进页面；调试请用 `consoleLog`（stderr）。
2. **页面脚本失败会静默降级**成 Markdown 模式。看到「页面内容变成源码」，先去查 `Script evaluation failed` 警告。
3. **单次求值有 60 秒硬超时**，超时会杀掉整个会话；大循环、网络调用请挪到 `_prebuild.fsx`。
4. **FSI 进程跨构建常驻**，CLI 退出时 `finally` 必须调 `FsiSession.shutdown()`，否则会留下子进程。
5. **`PageStore` 是全局可变状态**，并行阶段只读；任何写入都必须发生在 `setAllPages` 之前或 `reset*` 之后。
6. **hook 脚本能写文件**：`writeFile` 的路径校验在注入代码里。你在 FSI 侧绕过它直接 `File.WriteAllText` 当然可以，但那层保护也就没了。
7. **`addFilter` 只收规格字符串**，传不了 F# 函数（跨进程的限制）。
8. **同一个 FSI 会话里 `#r` 是永久生效的**：隔离目录变了而会话没重启，加载的还是旧程序集。`resetSession()` 只换上下文文件，不换进程。
