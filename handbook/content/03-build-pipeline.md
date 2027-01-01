+++
title = "第 3 章 构建流水线"
+++

# 第 3 章 构建流水线

**写给**：编译器维护者，以及要查「这个页面为什么没更新 / 更新错了」的人。
**先读**：第 1 章、第 4 章（模型与路由）。
**代码**：`src/Zest.Compiler/Build/**`（11 个模块）。

本章顺着执行顺序走完一次 `BuildRunner.execute`。所有行号都指 `src/Zest.Compiler/Build/BuildRunner.fs`，另行标注的除外。

---

## 3.1 入口、返回值与语义

```fsharp
// BuildRunner.fs:38
let execute (config: SiteConfig) : BuildResult
```

`execute` 是**纯函数式编排**：整个构建外面没有 `try/with`；每个阶段自己把错误收进 `errors: ResizeArray<string>`，最后统一汇报。

`BuildResult`（`Model/BuildTypes.fs:40`）的关键字段：

| 字段 | 语义 | 谁写 |
| --- | --- | --- |
| `TotalPages` | 本次纳入管线的页面总数 | 阶段 11 |
| `ProcessedPages` | 真正重新求值并写盘的页面数（不含 taxonomy/分页） | 阶段 11 |
| `CachedPages` | 被增量缓存跳过、复用的页面数 | 阶段 11 |
| `AssetsCopied` | 复制/编译的资产文件数 | 阶段 14 |
| `DurationMs` / `OutputDir` | 耗时与输出绝对路径 | 收尾 |
| `Errors` | 致命错误；非空 → `Success = false`，CLI 退出码 1 | 各阶段 |

打印成人能读的摘要，是 CLI 侧 `BuildDriver` 的事（`src/Zest.Cli/Runtime/BuildDriver.cs`）。

### 阶段 1-3：配置规范化、状态重置、目录解析

```fsharp
BuildRunner.fs:60   let config = config.Normalize()      // base_url 去尾斜杠、默认值补齐
BuildRunner.fs:62   config.Validate()                   // 失败抛 SiteConfigException(InvalidConfig)
BuildRunner.fs:66   FsiRunner.resetSession ()
BuildRunner.fs:67   PageEvaluator.resetZetaCache ()
BuildRunner.fs:69   let root = Directory.GetCurrentDirectory()
```

- `Normalize` / `Validate` 都在**碰文件系统之前**执行，配置写错不会留下半成品输出。
- 目录全部交给 `SitePaths` 解析（`:70-74`）：`contentDir`、`outputDir`、`layoutsDir`、`dataDir`、`includesDir`。
  → 语义见 [第 4 章 4.2](04-content-model.md)。

### 阶段 4：注册模板环境

```fsharp
BuildRunner.fs:80-85
ZetaHost.clearSearchDirs ()
ZetaHost.addSearchDir layoutsDir
ZetaHost.addSearchDir includesDir
ZetaHost.setMarkdownRenderer Markdown.toHtml
```

`ZetaHost` 是**进程级单例**。任何「跳过某阶段」的优化，都必须保证它被重置，否则上一次构建的搜索目录会留在里面。

### 阶段 5：输出目录与安全清空

```fsharp
BuildRunner.fs:89-99
if not (Directory.Exists outputDir) then Directory.CreateDirectory outputDir
if not config.EnableIncrementalBuild then
    if SitePaths.isSafeToClean root outputDir then 清空
    else warn "refusing to clean ..."
```

`isSafeToClean`（`Model/SitePaths.fs:183`）要求 `outputDir` 是 `root` 的严格子目录、非空、且不等于 `root`。这是挡住 `rm -rf /` 的最后一道闸。

### 阶段 6-8：载入布局 / 全局数据 / 包含片段，然后注入

```fsharp
BuildRunner.fs:101  let layouts    = LayoutChain.loadLayouts layoutsDir
BuildRunner.fs:102  let globalData = GlobalData.loadGlobalData dataDir
BuildRunner.fs:103  let includes   = LayoutChain.loadIncludes includesDir
BuildRunner.fs:107  LayoutChain.setIncludesSignature (computeIncludesSignature includes)
BuildRunner.fs:108  PageStore.setIncludes includes
```

载入的 `_layouts` 只有**一个**（`SiteConfig.LayoutsDir`），代码里没有「主题目录合并」这回事。`models` 注释中提到的 theme，仅指 `_data/params.toml` 的取值优先级（`BuildRunner.fs:133-139`）。

随后把站点级变量写进 `globalData`（`:110-180`）。模板里能直接读到的 `site.*`，只有这一个来源：

| 键 | 来源 |
| --- | --- |
| `site.title/description/url/author/language` | `SiteConfig` |
| `site.<任意 params>` | `[params]` 逐层展开（`params.colors.accent` → `site.params.colors.accent`） |
| `menu.<name>` | `[menu.<name>]` 数组表 |
| `pjaxScript` | 由 `Rendering.Pjax` 生成的 `<script>` 片段 |
| `site.locales` | 阶段 9 之后补写 |

### 阶段 9-10：prebuild 与 locales

```fsharp
BuildRunner.fs:183-197  PrebuildScript.run prebuildPath config globalData
BuildRunner.fs:200-206  LocaleLoader.loadLocales localesDir |> ZetaFilters.setLocales
```

- `_prebuild.fsx` 里可以 `addFilter` / `addGlobal` / `addGlobalFunction`，这些调用会**改变增量缓存签名**（见 3.5）。
- `_locales/<lang>/*.{toml,json}` 会展开成 `locale.<lang>.<key>`。

### 阶段 11：内容管线

```fsharp
BuildRunner.fs:228-236
let result = PagePipeline.processContent contentDir outputDir config globalData layouts includes progress
errors.AddRange result.Errors
```

细节见 3.2 至 3.6。

### 阶段 12-13：taxonomy 与分页

```fsharp
BuildRunner.fs:242-244  TaxonomyGenerator.generate contentDir outputDir config globalData layouts includes ctx
BuildRunner.fs:250-252  PaginationGenerator.generate ... paginateFiles
```

两者都排在内容管线**之后**，因为它们要用 `PageStore` 里已经填好的页面集合。细节见 3.7。

### 阶段 14-15：资产、缓存、finalize

```fsharp
BuildRunner.fs:255  AssetWriter.copyAssets root outputDir config
BuildRunner.fs:258  IncrementalCache.saveCache outputDir config globalData (prebuild filters) (locale 数)
BuildRunner.fs:274  if config.FinalizeOnError || errors.IsEmpty then FinalizeScript.run ...
```

**这里不做 HTML/CSS/JS 的美化或压缩。** 源码注释（`:260-265`）说得很明白：输出整形归 `_finalize.fsx` 管，因为那里看到的是完整输出树，而不是单页的临时结果。

---

## 3.2 `PagePipeline`：五个命名阶段

`PagePipeline.fs:166` 的 `processContent` 被刻意拆成五段。文件头注释（`:1-10`）给了理由：增量判定如果散落四处，迟早会漂移。

```fsharp
// PagePipeline.fs:166
let internal processContent (contentDir) (outputDir) (config) (globalData)
                            (layouts) (includes) (progress) : ContentPipelineResult
```

返回 `ContentPipelineResult`（`PagePipeline.fs:25`）：`TotalFiles` / `Processed` / `Cached` / `Pages` / `Errors`。

### 阶段 A：发现（一次遍历，内存分区）

```fsharp
PagePipeline.fs:187-203
Directory.EnumerateFiles(contentDir, "*.*", AllDirectories)
|> 过滤 FileTypes.isReservedFile        // _config.toml、_prebuild.fsx、_finalize.fsx 等
|> 过滤 SitePaths.isExcludedWithConfig  // include/exclude glob
|> Array.partition (isHtml)             // .html/.htm → 原生 Zeta 通道
```

路由扩展名白名单在 `:46-48`：`.zeta`、`.njk`、`.md`、`.markdown`，外加整名匹配的 `.zest.fsx`（`:57-59`）。
- `page.fsx` **不会**被路由，只有 `page.zest.fsx` 算页面。原因是 `Path.GetExtension "page.zest.fsx"` 返回 `".fsx"`，光看扩展名分不出来（注释 `:53-55`）。

### 阶段 B：`*.html` 原生 Zeta 预处理

`processHtmlFiles`（`:96` 起）对每个 `assets` 之外的 `.html` 文件：

- 含 `{{` 或 `{%` → 用 Zeta 渲染（注入 `site.*`、`page.title`、`page.<frontmatter>`、`pages/tags/collections`）；
- 否则**原字节拷贝**，不做任何编码转换；
- 输出路径经 `SitePaths.normalizeOutputRel` 与 `assertWithinOutput` 校验。

### 阶段 C：元数据抽取（求值前置，可并行，供集合 API 使用）

```fsharp
PagePipeline.fs:211-245
allFiles |> mapFiles (fun f -> f, extractMetaWithText f config text)
```

- `mapFiles`（`:220`）在 `[build] parallel = true` 时是 `Array.Parallel.map`，否则是 `Array.map`。两者签名一致，阶段体因此不用写两份。
- 失败必须**报错，不能丢页**（注释 `:230-233`）：静默少一个页面，结果就是「构建成功但内容缺了」。
- 草稿（`page.Draft = true`）被排除；声明了 `@paginate` 的文件也排除，因为它的 URL 归 `PaginationGenerator` 独占（`:238-242`、`:248`）。
- 结果一次性写进 `PageStore.setAllPages metaPages`（`:244`），紧接着 `FsiRunner.resetSession ()`（`:245`）。批量求值需要一个干净的 FSI 会话。

### 阶段 D：求值（Markdown 并行 / F# 批量）

```fsharp
PagePipeline.fs:263-286  Markdown：Parallel.ForEach，逐文件 needsRebuild 判定
PagePipeline.fs:288-320  F# 页面：filter 后 FsiRunner.evaluatePageScriptsBatch（:296）
PagePipeline.fs:322-350  F# 页面回退：脚本失败 → 改走 Markdown 模式（带 warn）
```

这里的 `Parallel.ForEach` 都带 `parallelOptions config`（`:67`）：`[build] parallel = false` 时 `MaxDegreeOfParallelism = 1`，等于退回串行；默认 `true` 则用调度器自己的上限。

**这段回退逻辑值得留意**：F# 脚本求值失败不会让构建失败，而是 `Diagnostics.warn` 之后按 Markdown 模式再求值一次（`:323`）。所以「页面变成了 markdown 渲染结果」通常意味着上游 F# 报了错，去日志里找 `Script evaluation failed`。

### 阶段 E：写盘（一次批量套布局 + 原子写）

```fsharp
PagePipeline.fs:332-396
LayoutChain.applyLayoutsBatched tasks layouts includes config globalData   // 一次批量
for page in rebuildPages:
    assertWithinOutput → mkdir → AtomicFile.write → IncrementalCache.updateCacheWithHash
```

写盘的同时完成**依赖登记**（`:362-369`）：布局链每一层的文件路径，加上该层引用到的 include 文件绝对路径，都通过 `IncrementalCache.recordDependency` 记到当前页面名下。后续「改布局只重建相关页面」能不能成立，全看这一步。

> 单页写失败只计入 `errors`，不中断整个构建（注释 `:378`）。

---

## 3.3 页面来源与求值分支

| 源文件 | 分支 | 求值函数 | 布局来源 |
| --- | --- | --- | --- |
| `*.md` / `*.markdown` | Markdown | `PageEvaluator.evaluateWithText`（`Execution/PageEvaluator.fs:253`） | front matter `layout` |
| `*.zeta` / `*.njk` | 模板 | 同上（内容当 Markdown/原样处理，走 Zeta 渲染） | 同上 |
| `*.zest.fsx` | F# 脚本 | `FsiRunner.evaluatePageScriptsBatch`（`:569`）→ `PageEvaluator.buildPage`（`:214`） | `// @layout` |
| `*.html` / `*.htm` | 原生 | `processHtmlFiles` 内联 Zeta | 无（不套布局） |
| `*.zess` / `*.css` / `*.js` / 图片 | 资产 | `AssetWriter.copyAssets` | 无 |

**页面脚本的输出方式**：脚本把 HTML `printfn` 到 stdout，`FsiRunner` 在标记之间截取整段 stdout 当页面 HTML；`// @title` 等注解行在编译前就被剥掉（`FsiRunner.fs` 的 `stripHeaderLines`）。换句话说，`printfn` 之外的任何 stdout 输出——比如随手加的调试打印——都会被拼进 HTML。

---

## 3.4 `LayoutChain`：布局链、包含片段与批量套用

这个模块干的事：把「布局名」解析成「从内到外的布局链」，再对每层做两件事——替换 `{{ include name }}` 文本，执行 Zeta 渲染（或 FSI 求值）。

### 加载规则

```fsharp
LayoutChain.fs:15-18   允许的布局扩展名：.html .htm .zeta .njk .zest.fsx .fsx
LayoutChain.fs:24      loadLayouts  → Map<去扩展名后的名字, (路径, 全文)>
LayoutChain.fs:58      loadIncludes → IDictionary<文件名, 全文>
```

- **每次构建都重新读盘**，不按时间戳缓存：编辑器保存有可能不改 mtime（注释 `:20-23`）。
- 遇到同名冲突（`a/page.html` 与 `b/page.html`），按路径排序取第一个，被遮住的打一条 `WARN`（`:41-47`、`:69-74`）。

### 链解析

```fsharp
LayoutChain.fs:181  nestedLayoutOf：三种嵌套写法
                    +++ layout = "base" +++        （TOML front matter）
                    <!-- @layout base -->          （HTML 注释）
                    // @layout base                （F# 注释）
LayoutChain.fs:204  layoutChain：返回 (name, path, isFsx) list，顶部布局在前
```

- 深度上限 10，并用 `visited` 去重，防止 A→B→A 绕成死循环（`:209-210`）。
- **`.zest.fsx` / `.fsx` 布局走 FSI**，其余一律走 Zeta（`:295-300`）。判定只看扩展名，不看配置。

### 渲染单层（非 F#）

`renderNonFsx`（`:227`）注入这些变量：

| 键 | 说明 |
| --- | --- |
| `content` / `page.content` | 内层 HTML |
| `page.*` | front matter 全字段；`page.tags` 是 **string[]**，`page.categories` 是 list |
| `page.categories_csv` / `page.updated` | 便捷字符串 |
| `includes` 中的每个键 | 直接以文件名作为变量名 |
| `site.<k>` 与裸 `<k>` | globalData 的原生对象（数组/字典可继续遍历） |
| `pages` / `tags` / `collections` | `PageStore` 的只读快照 |

渲染失败不抛异常，而是输出 `<!-- Template error: ... -->` 并写 stderr（`:285-287`）。

### 批量套用

```fsharp
LayoutChain.fs:318  applyLayoutsBatched tasks layouts includes config globalData : Map<SourcePath, html>
```

算法（`:329-364`）：先给每页解析链，求出最大层级数，然后**按层级**迭代。每一层把需要 FSI 的页面合并成一次 `evaluateLayoutScriptsBatch`，Zeta 层在进程内渲染。它取代了「每页进一次 FSI」，是全站构建最主要的性能手段。

### 缓存

- `applyLayoutCached`（`:162`）：键 = `路径 | 布局内容哈希 | include 集合签名`，省掉重复的 include 替换。
- `setIncludesSignature`（`:156`）：include 集合签名一变，清空这份缓存。
- Zeta 过滤器对每个 `Engine` 实例只注册一次（`registeredLayoutEngines`，`:173`），因为页面是并行渲染的。

---

## 3.5 增量缓存

**位置**：`Build/IncrementalCache.fs`（模块注释 `:9-29` 是权威说明）。缓存写在**输出目录**里：

| 文件 | 内容 |
| --- | --- |
| `<output>/.zest-cache.log` | 每页：时间戳、输出路径、内容哈希 |
| `<output>/.zest-deps.log` | `# templates` 段（模板→哈希）+ `# deps` 段（模板→依赖它的页面） |

Zess 片段缓存不在输出目录，而在 `<project>/.zest/cache/v2/zess`，以内容寻址产物库保存；入口文件、模块接口和片段键的规则见第 6 章。

### 三重判定

```fsharp
IncrementalCache.fs:495  needsRebuildWithText config outputDir path text
```

1. **输入签名**（`:88 computeInputsSignature`）：`config`、`globalData`、prebuild 的过滤器/函数名、locale 集合。任何一项变了，全量重建——缓存头部 token 对不上就整体作废。
2. **引擎签名**：`Zest.Compiler.dll` 的 mtime+size，写在缓存首行。升级或多一次重编译，都会自动全量重建（`:25-29`）。
3. **页面级**：内容哈希（`:69 contentHashOf`，SHA-256 前 8 字节 hex）加依赖图。改一个布局，只重建依赖它的页面。

### 关键 API

| 符号 | 行 | 用途 |
| --- | --- | --- |
| `loadCache` | `:384` | 构建开始载入两个文件 |
| `saveCache` | `:453` | 构建结束写回 |
| `needsRebuildWithText` | `:495` | 单页是否需要重建 |
| `updateCacheWithHash` | `:518` | 写盘后登记 `(时间戳, 输出路径, 内容哈希)` |
| `recordDependency` | `:244` | 记录 `页面 → 模板/包含文件` |
| `computeIncludesSignature` | `:77` | include 集合签名 |
| `clearDiskCache` / `clearCache` | `:352` / `:340` | `zest clean` 与测试用 |

### 使用示例

```bash
zest build              # 默认增量
zest build --no-incremental   # 强制全量（等价 EnableIncrementalBuild=false）
zest clean              # 删除输出目录与缓存
```

### 注意事项

- **时间戳只是快速提示**，真相在内容哈希（`:18-23`）。只 `touch` 文件不会触发重建。
- 缓存字段做 TSV 转义（`\t`、`\n`、`,` → `\c`，`:99-111`），别手写解析。
- 缓存头部是版本化的：`CACHE_FORMAT_VERSION = 4`（`:36`）。改格式必须递增，否则旧缓存会被误读。

---

## 3.6 资产复制与 Zess 集成

`AssetWriter.copyAssets / copyAssetsWith / copyLayeredAssets`（`src/Zest.Compiler/Build/AssetWriter.fs`）负责 `<root>/assets/**` → `<outputDir>/assets/**`，但两类文件走不同路径：

- **普通资产**：按相对路径复制，仍用 `force` 或“源文件比目标新”决定是否覆盖；
- **`.zess` 入口**：所有非 `_` 开头的文件交给 `ZessBuilder.BuildTo(entries, dst)`，在同一个构建会话里并行编译；`_name.zess` 是模块/片段，只参与 `@use` 或 `@bundle`，不单独产出 CSS。

集成细节：

- `ZessBuildOptions.RootDirectory = assets/`，因此 Zess 相对路径不能逃出资产目录；
- 磁盘缓存位于 `<project>/.zest/cache/v2/zess`，由内容哈希判断复用，不再依赖 `.zess-cache.log`；
- 入口文件可使用 `@use`（只取定义）、`@forward`、`@bundle`（组装 CSS、分层、glob、去重）；这正是 Starter 样式的构建路径；
- 资源模式保持 `Preserve`，普通资产复制后与原 CSS 的相对 `url()` 关系仍成立；
- 失败入口不会写出新的 CSS，诊断以 `[Zess CODE] file:line message` 写到 stderr。

独立命令 `zest zess <in> [-o out] [--map]` 仍保留旧的单文件 API（`Zess.processTextWithMap` / `processFile`），用于不需要打包图的单文件场景；站点构建不再走它。

---

## 3.7 taxonomy 与分页生成器

### `TaxonomyGenerator.generate`

```fsharp
// TaxonomyGenerator.fs:242 起
generate contentDir outputDir config globalData layouts includes ctx
```

- 归档页路径：`/<plural>/<term-slug>/index.html`；索引页：`/<plural>/index.html`。
- 模板查找顺序（见文件内 `resolveTemplate`）：`_layouts/<singular>.<ext>` → `_layouts/<taxonomy>.<ext>` → 内置默认模板；索引页用 `<plural>` → `terms`。
- **内容页优先**：内容目录里已经有这个路径，就不覆盖。
- 外面再套一层 `base` 布局（若存在），没有就用 `DefaultLayout`。
- 渲染与写盘复用 `ArchiveSupport.batchRenderAndWrite`。

### `PaginationGenerator.generate`

```fsharp
// PaginationGenerator.fs:285 起
generate ... (paginateFiles: ConcurrentDictionary<string,bool>)
```

- 第 1 页沿用原 URL，第 2 页起写成 `<原路径>page/<n>/index.html`。
- 模板里能用 `pagination.items` / `pagination.page` / `pagination.total_pages` / `pagination.prev_url` / `pagination.next_url`（走注入的字典绑定，真实用法见 `Zest.Cli/Starter/content/index.zest.fsx`）。
- 每页数量来自 front matter `@paginate N` 或 `[pagination] per_page`。

`ArchiveSupport`（`Build/ArchiveSupport.fs`）是两者的共用底座：构造 `tags`/`collections` 的 Zeta 视图、批量渲染并原子写出、统一收错误。它是 🔒 内部模块，可一旦改动，taxonomy 与分页会同时受影响，属于高风险区。

---

## 3.8 原子写与路径安全

| 能力 | 符号 | 位置 |
| --- | --- | --- |
| 原子写文件（临时文件 + 替换） | `AtomicFile.write` | `Build/AtomicFile.fs` |
| 输出路径规范化 | `SitePaths.normalizeOutputRel` | `Model/SitePaths.fs:158` |
| 禁止逃出输出目录 | `SitePaths.assertWithinOutput` | `Model/SitePaths.fs:172` |
| 安全清空判定 | `SitePaths.isSafeToClean` | `Model/SitePaths.fs:183` |

页面脚本和 hook 脚本都能写文件，所以**每个写入口都必须过 `assertWithinOutput`**。这是唯一可靠的出口检查点。

---

## 3.9 进度与耗时

- `BuildProgress`（`Build/BuildProgress.fs`）持有 `Phase`、`TotalFiles`、`Processed`、`Cached`、`Errors`，CLI 的 `BuildAnimator` 轮询它来画进度条。
- 阶段枚举：`BuildPhase.Discovering → Evaluating → Writing → PostProcessing`（`PagePipeline.fs:215/258/338` 与 `BuildRunner` 中设置）。
- `TotalFiles` 包含 `*.html`，而且每个生成文件都打一次 tick，进度条才和总数对得上（`PagePipeline.fs:159-161`）。

---

## 3.10 注意事项

1. **多线程阶段别共享非线程安全集合。** 管线把 `globalData`/`includes` 复制进 `ConcurrentDictionary`（`PagePipeline.fs:179-180`），就是为了避免 `Dictionary` 在并发枚举时崩掉。
2. **`PageStore` 是全局可变状态。** 每次构建前由 `setAllPages` 重置；并行阶段只读。
3. **布局链在渲染前静态解析。** 链一次算好，不代表运行时还能换布局。
4. **`_` 开头的 `.zess` 不产物**，但 `_layouts/_xxx.zeta` **仍然会**被 `loadLayouts` 载入并按名字可用——布局这边没有下划线约定。
5. **构建失败也可能跑 finalize**（`FinalizeOnError` 默认 `true`）。写 `_finalize.fsx` 时，不要假设 `_site` 是完整的。
6. **别在 `PagePipeline` 里加美化/压缩**。它和 `_finalize.fsx` 的分工是刻意的（`PagePipeline.fs:354-356`）。
