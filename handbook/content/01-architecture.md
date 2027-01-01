+++
title = "第 1 章 架构总览与模块拆分"
+++

# 第 1 章 架构总览与模块拆分

**写给**：编译器维护者，以及动手前需要先确认「改哪个文件」的贡献者。
**不必先读别的章节**；读完转第 3 章看流水线细节，或转第 12 章看开发流程。

---

## 1.1 一句话定位

Zest 是静态站点生成器。输入是 `content/`（Markdown、Djot、`.zeta`、`.html`、`.zest.fsx`）、`_layouts/` 和 `assets/`，输出是纯静态的 `_site/`。仓库里有 **3 个应用项目**和 **3 个可独立发布的组件库**，对外只开 CLI 一个入口。

## 1.2 项目与依赖方向

| 项目 | 语言/TFM | 角色 | 项目引用 |
| --- | --- | --- | --- |
| `src/Zest.Compiler` | F# / net10.0 | 构建管线、FSI 执行、页面模型、Zeta 宿主适配 | → `Zest.Djot`、`Zest.Zess`、`Zest.Zeta` |
| `src/Zest.Markup` | F# / net10.0 | 面向作者的 DSL（元素、样式表、查询、SEO/Feeds） | → `Zest.Compiler` |
| `src/Zest.Cli` | C# / net10.0，`PackAsTool` | 命令分发、配置加载、服务器、监听、日志、脚手架 | → `Zest.Compiler`、`Zest.Markup`、`Zest.Zess`、`Zest.Zeta` |
| `src/Zest.Djot` | F# / net10.0 | Djot 解析器、HTML/AST 渲染器、适配层 | 无（独立包） |
| `src/Zest.Zess` | F# / net10.0 | Zess CSS 编译器、缓存、目录批量编译 | 无（独立包） |
| `src/Zest.Zeta` | F# / net10.0 | Zeta 模板引擎 | 无（独立包） |

引用方向严格单向：`Zest.Cli → Zest.Markup / Zest.Compiler → Zest.Djot / Zest.Zess / Zest.Zeta`。三个组件库不能反过来引用 `Zest.Compiler` 或 `Zest.Markup`。证据在 `src/Zest.Markup/Zest.Markup.fsproj:45` 与 `src/Zest.Cli/Zest.Cli.csproj` 的 `<ProjectReference>`。

> 方向容易记反：**Markup 引用 Compiler**。`Zest.Markup` 的 `md` 助手需要 Compiler 的 `Markdown.toHtml`，`Zest.Markup.fsproj:40-45` 的注释写明了这一点。

目标框架和包元数据统一由 `Directory.Build.props` 决定：

- `TargetFramework=net10.0`；
- 所有版本来自 `.config/packages.toml`：根键 `version` 是 CLI/工具版本，`djot` / `zess` / `zeta` 是三个组件包版本；MSBuild 读出后映射为 `ZestVersion` / `ZestDjotVersion` / `ZestZessVersion` / `ZestZetaVersion`，帮助横幅也从同一份内嵌资源读取；
- `IsPackable=false` 是默认值：Compiler/Markup 随 CLI 的 `zest` 工具包分发；`Zest.Djot`、`Zest.Zess`、`Zest.Zeta` 显式设为 `true`，各自发到 NuGet。

## 1.3 编译顺序即依赖顺序

F# 自上而下编译，所以 `Zest.Compiler.fsproj` 的 `<Compile Include>` 列表就是官方模块图。这份列表被刻意切成 8 段：

```
① Primitives    SlugFormatter / TextMetrics / DateFormatter           （无依赖）
② Model         FileTypes / ContentPage / ContentMeta / BuildTypes /
                SiteConfig / SitePaths / Slug / Diagnostics
③ Media         ImageProcessor                                        （ImageSharp）
④ Templating    ZetaHost（把 Zest.Zeta 接到布局/包含目录与站点上下文）
⑤ Build(early)  PermalinkRouter / FrontMatterParser / LocaleLoader
⑥ Rendering     Escape → Elements → Attributes → Modifiers → Components →
                HtmlWriter → Formatting → Markdown → Authoring →
                PageBuilder → Pjax
⑦ Execution     FsiSession → DslAssembly → ScriptHost → PrebuildScript →
                FinalizeScript → PageStore → ZetaFilters →
                FsiRunner → PageEvaluator
⑧ Build(late)   BuildProgress → IncrementalCache → AtomicFile →
                GlobalData → AssetWriter → LayoutChain → ArchiveSupport →
                PagePipeline → TaxonomyGenerator → PaginationGenerator →
                BuildRunner
```

项目文件头注释解释了为什么有两条目录聚合规则被打破：

- `Build` 分成 early / late：`PermalinkRouter`、`FrontMatterParser`、`LocaleLoader` 必须早于管线，而管线与 `BuildRunner` 需要 `ZetaHost`；
- `ZetaHost` 放在 `Templating/`，它是 Zest 给 `Zest.Zeta` 做的宿主适配，引擎本身不在 Compiler 里。

三个组件包各有自己的编译顺序：

- `Zest.Zess`：`Syntax/Ast` → `Parsing/CoreParser` → `Evaluation/*` → `Parsing/BraceParser`/`IndentParser`/`Parser` → `Evaluation/BuiltinStyles`/`UseResolver`/`UseModules` → `Runtime/CompilationCache` → `Rendering/CssWriter` → `Parsing/DirectiveScanner` → `Evaluation/BundleCompiler` → `Engine.fs`
- `Zest.Zeta`：`Model/ZetaTypes` → `Runtime/ZetaPaths` → `Syntax/Tokens` → `Parsing/Tokenizer` → `Evaluation/ExpressionCompiler`/`Evaluator` → `Parsing/BlockCollector` → `Rendering/Renderer` → `Engine.fs`
- `Zest.Djot`：`Primitives/Scan` → `Model/*` → `Primitives/AttributeParser` → `Parsing/InlineParser`/`BlockParser`/`AstBuilder` → `Rendering/*` → `Djot.fs` → `Adapter/*`

命名空间跟目录走：`src/Zest.Compiler/Build/BuildRunner.fs` 的命名空间是 `Zest.Compiler.Build`。`Zest.Markup` 是例外，统一用 `Zest.Markup`（见 `Dsl/Dsl.fs:10` 等），因为它是给用户直接用的扁平 API；三个组件包也用根命名空间（`Zest.Djot`、`Zest.Zess`、`Zest.Zeta`）暴露公共 API。

## 1.4 分层与跨层数据

```
┌──────────────────────────────────────────────────────────────┐
│ Zest.Cli        命令 / 配置 / 服务器 / 监听 / 日志 / 脚手架      │
└───────────────┬──────────────────────────────────────────────┘
                │ SiteConfig（强类型记录）
┌───────────────▼──────────────────────────────────────────────┐
│ Zest.Markup     元素 DSL(string) / Values / Collections /     │
│                 Seo / Feeds / Values                          │
└───────────────┬──────────────────────────────────────────────┘
                │
┌───────────────▼──────────────────────────────────────────────┐
│ Zest.Compiler                                                
│  Build       BuildRunner → PagePipeline → LayoutChain →       │
│              IncrementalCache / Taxonomy / Pagination         │
│  Execution   FsiRunner / PageEvaluator / PageStore / Hooks    │
│  Zeta        Tokenizer → Renderer（模板 → HTML）                │
│  Zess        Parser → Evaluator → CssWriter（.zess → .css）     │
│  Rendering   HtmlNode / Elements / Attributes / Markdown      │
│  Model       SiteConfig / ContentPage / SitePaths             │
└──────────────────────────────────────────────────────────────┘
```

跨层流动的数据只有两类，读代码时盯住这两处，主干就清楚了：

1. **`SiteConfig`**（`Model/SiteConfig.fs:76` 起的记录）。CLI 解析 `_config.toml` 后交给 `BuildRunner.execute`，此后各阶段只读。
2. **`IDictionary<string, obj>` + 点号扁平键**。这是模板与脚本的变量空间：`site.title`、`page.title`、`params.colors.accent` 都是**扁平字符串键**，Zeta 侧按点号逐层回落查找；构建期由 `PageStore.setGlobalData` 持有（`Execution/PageStore.fs:37`）。

`ContentPage`（`Model/ContentPage.fs`）是页面的统一中间表示，Markdown 解析结果和 F# 脚本求值结果都走它。`Model/BuildTypes.fs` 的 `BuildResult` 则是构建结束时的汇报结构。

## 1.5 一次 `zest build` 的全景

入口链路是 `BuildCommand.Execute`（`src/Zest.Cli/Command/BuildCommand.cs:15`）→ `BuildDriver` → `BuildRunner.execute`（`src/Zest.Compiler/Build/BuildRunner.fs:38`）。`execute` 是 14 个有序阶段组成的线性函数：

| # | 阶段 | 位置 | 产出/副作用 |
| --- | --- | --- | --- |
| 1 | 配置规范化 + 校验 | `BuildRunner.fs:60-64` | 校验失败抛 `InvalidConfig`，在碰文件系统之前中止 |
| 2 | 重置 FSI 会话 / Zeta 缓存 | `:66-67` | `FsiRunner.resetSession`、`PageEvaluator.resetZetaCache` |
| 3 | 解析目录 | `:69-74` | `root`、`contentDir`、`outputDir`、`layoutsDir`、`dataDir`、`includesDir` |
| 4 | 注册模板搜索目录 + Markdown 渲染器 | `:80-85` | `ZetaHost` 全局状态 |
| 5 | 创建输出目录；非增量时清空 | `:89-99` | 仅在 `isSafeToClean` 为真时删除 |
| 6 | 载入布局/全局数据/包含片段 | `:101-108` | `LayoutChain.loadLayouts`、`GlobalData.loadGlobalData`、`PageStore.setIncludes` |
| 7 | 注入 `site.*` / `menu.*` / `params*` / `pjaxScript` | `:110-180` | 写入 globalData |
| 8 | 执行 `_prebuild.fsx` | `:183-197` | 全局变量、自定义过滤器、全局函数 |
| 9 | 载入 `_locales/*` | `:200-206` | `ZetaFilters.setLocales`，暴露 `locale.<lang>.<key>` |
| 10 | 载入增量缓存 | `:213-223` | `.zest-cache.log` / `.zest-deps.log` |
| 11 | 内容管线 | `:228-236` | `PagePipeline.processContent` → 页面 HTML 落盘 |
| 12 | taxonomy 归档页 | `:242-244` | `/tags/`、`/tags/<term>/` 等 |
| 13 | 分页页 | `:250-252` | `/posts/page/2/` 等 |
| 14 | 复制资产 + 保存缓存 | `:255-258` | `AssetWriter.copyAssets`、`IncrementalCache.saveCache` |
| 15 | 执行 `_finalize.fsx` | `:274-293` | 美化/压缩/校验输出树 |

> 第 15 阶段只在 `config.FinalizeOnError || errors.IsEmpty` 时执行（`:274`）。换句话说，构建已经失败了，finalize 默认仍会跑，除非配置 `finalize_on_error = false`。

**没出现在表里的阶段**：HTML/CSS/JS 的美化与压缩不在 `execute` 里。注释写得很直白，这活归 `_finalize.fsx`（`:260-265`、`PagePipeline.fs:354-356`）。新手找错地方，多半是在这里。

## 1.6 模块成熟度总表

动手前先确认自己在哪一类模块里，就不会把「未接入」当成「已生效」。

### ✅ 构建主链路实际调用

| 模块 | 入口符号 | 位置 |
| --- | --- | --- |
| `BuildRunner` | `execute` | `Build/BuildRunner.fs:38` |
| `PagePipeline` | `processContent` | `Build/PagePipeline.fs:166` |
| `LayoutChain` | `loadLayouts` / `loadIncludes` / `applyLayoutsBatched` | `Build/LayoutChain.fs:24/58/318` |
| `IncrementalCache` | `loadCache` / `saveCache` / `needsRebuildWithText` / `updateCacheWithHash` | `:384/453/495/518` |
| `TaxonomyGenerator` / `PaginationGenerator` | `generate` | `:242` 起 / `:285` |
| `AssetWriter` | `copyAssets` | `Build/AssetWriter.fs:12` |
| `AtomicFile` | `write` | `Build/AtomicFile.fs` |
| `GlobalData` | `loadGlobalData` | `Build/GlobalData.fs:97` |
| `LocaleLoader` | `loadLocales` | `Build/LocaleLoader.fs:97` |
| `PageEvaluator` | `extractMetaWithText` / `buildPage` / `evaluateWithText` | `Execution/PageEvaluator.fs:164/214/253` |
| `FsiRunner` | `evaluatePageScriptsBatch` | `Execution/FsiRunner.fs:579` |
| `PageStore` | `setAllPages` / `getPagesForZeta` | `Execution/PageStore.fs:17/170` |
| `ZetaFilters` | `registerAllFilters` | `Execution/ZetaFilters.fs:91` |
| `PrebuildScript` / `FinalizeScript` | `run` | `:142` / `:292` |
| `Zeta.Engine` | `Render` | `Zest.Zeta/Engine.fs:50` |

### ⚠️ 已编译、但主链路未接入

| 模块 | 说明 |
| --- | --- |
| `Rendering/Formatting.fs` / `Modifiers.fs` / `Components.fs` | 供 `PageBuilder` 或外部脚本使用，`BuildRunner` 不直接触达 |
| `Markup/Values`、`Markup/Seo`、`Markup/Feeds`、`Markup/Collections` | 面向 `.zest.fsx` / `_finalize.fsx` 的库；只有被脚本显式调用才生效 |

### 🔒 仅内部使用

`Zeta/BlockCollector.fs`、`Zeta/ExpressionCompiler.fs`、`Zess/{BraceParser,IndentParser,CoreParser,DirectiveScanner}`、`Build/ArchiveSupport.fs`、`Build/BuildProgress.fs`、`Execution/DslAssembly.fs`。

## 1.7 五处先弄明白的设计

1. **两套 HTML 构造 API，站点脚本默认走字符串那套。**
   `Zest.Compiler.Model.HtmlNode` + `Rendering/Elements.fs`（`text : string -> HtmlNode`）是结构化 DOM 模型；`.zest.fsx` 页面实际 `open Zest.Markup`，用的是 `Dsl.fs` 里**拼字符串**的 DSL（`let text s = htmlEncode s`、`let elem tag attrs children = sprintf ...`，`Zest.Markup/Dsl/Dsl.fs:20/34`）。两套符号重名（`div`/`text`/`br`/`title`），所以前导代码只用 `let page = Zest.Compiler.Rendering.PageBuilder()` 引入计算表达式，**不** `open Zest.Compiler.Rendering`，否则 `Elements` 会遮住字符串版。`page { … }` 里隐式 yield 的字符串按 HTML 原样输出（`Rendering/PageBuilder.fs:23-27`），因此 CE 中可以直接放字符串 DSL 的结果。
2. **页面脚本是真 F#，不是字符串模板。**
   `.zest.fsx` 交给 `dotnet fsi` 执行，`printfn` 到 stdout 的内容被当作 HTML 抓走。每页起一个进程太贵，`FsiRunner.evaluatePageScriptsBatch`（`:569`）把所有页面塞进**一个** FSI 进程批量求值。
3. **增量缓存做三重判断：内容哈希、依赖图、输入签名。**
   `needsRebuildWithText`（`IncrementalCache.fs:495`）看内容哈希；`recordDependency`（`:244`）记页面到布局/包含片段的边；`computeInputsSignature`（`:88`）覆盖配置、全局数据、过滤器与函数名。签名一变，全量重建。
4. **写入原子化，路径有出口检查。**
   `AtomicFile.write` 先写临时文件再替换；`SitePaths.assertWithinOutput`（`Model/SitePaths.fs:172`）拒绝任何逃出 `outputDir` 的路径；`isSafeToClean`（`:183`）拒绝清空非 `root` 严格子目录的目标。
5. **Zeta 的全局状态是进程级静态。**
   `ZetaHost` 持有搜索目录、共享 `Engine` 实例与缓存（`Zeta/ZetaHost.fs:30-94`）。构建一开始会 `clearSearchDirs` 再重新注册（`BuildRunner.fs:80-82`）；同一进程里连续多次构建，靠的就是这些重置，别指望状态自己变干净。

## 1.8 代码位置速查

| 想改什么 | 去哪里 |
| --- | --- |
| 命令行命令/选项 | `Zest.Cli/Program.cs:29-40`、`Cli/CliParser.cs` |
| 构建阶段顺序 | `Zest.Compiler/Build/BuildRunner.fs:38-303` |
| 内容发现/并发/写出 | `Zest.Compiler/Build/PagePipeline.fs:166-402` |
| 布局套用规则 | `Zest.Compiler/Build/LayoutChain.fs:204-380` |
| 模板语法 | `Zest.Compiler/Zest.Zeta/Rendering/Renderer.fs`、`Zeta/Tokenizer.fs` |
| 样式语法 | `Zest.Parsing/Parser.fs`、`Zess/Evaluator.fs` |
| 页面脚本可用的 API | `Zest.Compiler/Execution/FsiRunner.fs:83`（前导代码）、`Zest.Markup/**` |
| hook 脚本可用的 API | `Execution/PrebuildScript.fs:66`、`Execution/FinalizeScript.fs:126` |
| 配置键 | `Zest.Cli/Config/ConfigLoader.cs:42`、`Model/SiteConfig.fs:76-124` |

## 1.9 注意事项

- **别按目录猜依赖**：`Build/` 与 `Zeta/` 都拆成两段编译，跨段引用必须改 fsproj 顺序，否则编译器只回一句「symbol not defined」。
- **`Zest.Markup` 的 AutoOpen 会遮蔽同名符号**：`Dsl`、`DslSugar`、`Collections`、`Components` 都是 `[<AutoOpen>]`（见第 9 章的表），同名函数（如 `text`）以最后 `open` 的为准。
- **`Rendering` 与 `Markup` 各有一套同名概念**（`text`、`elem`、`style`），混用会得到 `HtmlNode` 与 `string` 的类型错误。
- **构建依赖当前工作目录**：`BuildRunner.fs:69` 直接拿 `Directory.GetCurrentDirectory()` 当 root，CLI 层负责先 `cd` 或解析路径（见第 2 章 `RootFinder`）。
