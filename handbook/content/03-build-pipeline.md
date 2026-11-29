+++
title = "第 3 章 构建流水线"
+++

# 第 3 章 构建流水线

**受众**：编译器维护者、排查「为什么这个页面没更新 / 更新错了」的人。
**前置**：第 1 章、第 4 章（模型与路由）。
**代码**：`src/Zest.Compiler/Build/**`（11 个模块）。

本章按执行顺序讲完一次 `BuildRunner.execute` 的全部阶段。所有行号指向 `src/Zest.Compiler/Build/BuildRunner.fs`，除非另行标注。

---

## 3.1 入口、返回值与语义

```fsharp
// BuildRunner.fs:38
let execute (config: SiteConfig) : BuildResult
```

`execute` 是**纯函数式编排**：没有任何 `try/with` 包住整个构建；每个阶段自己收集错误到 `errors: ResizeArray<string>`，最后统一汇报。

`BuildResult`（`Model/BuildTypes.fs:40`）关键字段：

| 字段 | 语义 | 谁写 |
| --- | --- | --- |
| `TotalPages` | 本次纳入管线的页面总数 | 阶段 11 |
| `ProcessedPages` | 真正重新求值并写盘的页面数（不含 taxonomy/分页） | 阶段 11 |
| `CachedPages` | 被增量缓存跳过、复用的页面数 | 阶段 11 |
| `AssetsCopied` | 复制/编译的资产文件数 | 阶段 14 |
| `DurationMs` / `OutputDir` | 耗时与输出绝对路径 | 收尾 |
| `Errors` | 致命错误；非空 → `Success = false`，CLI 退出码 1 | 各阶段 |

CLI 侧 `BuildDriver` 负责把 `BuildResult` 打印成人类可读摘要（`src/Zest.Cli/Runtime/BuildDriver.cs`）。

### 阶段 1-3：配置规范化、状态重置、目录解析

```fsharp
BuildRunner.fs:60   let config = config.Normalize()      // base_url 去尾斜杠、默认值补齐
BuildRunner.fs:62   config.Validate()                   // 失败抛 SiteConfigException(InvalidConfig)
BuildRunner.fs:66   FsiRunner.resetSession ()
BuildRunner.fs:67   PageEvaluator.resetZetaCache ()
BuildRunner.fs:69   let root = Directory.GetCurrentDirectory()
```

- `Normalize` / `Validate` 在**碰文件系统之前**执行——配置错误不会产生半成品输出。
- 目录全部由 `SitePaths` 解析（`:70-74`）：`contentDir`、`outputDir`、`layoutsDir`、`dataDir`、`includesDir`。
  → 语义见 [第 4 章 4.2](04-content-model.md)。

### 阶段 4：注册模板环境

```fsharp
BuildRunner.fs:80-85
EngineHost.clearSearchDirs ()
EngineHost.addSearchDir layoutsDir
EngineHost.addSearchDir includesDir
EngineHost.setMarkdownRenderer Markdown.toHtml
```

`EngineHost` 是**进程级单例**，所以任何"跳过某阶段"的优化都必须保证它被重置，否则上一次构建的搜索目录会残留。

### 阶段 5：输出目录与安全清空

```fsharp
BuildRunner.fs:89-99
if not (Directory.Exists outputDir) then Directory.CreateDirectory outputDir
if not config.EnableIncrementalBuild then
    if SitePaths.isSafeToClean root outputDir then 清空
    else warn "refusing to clean ..."
```

`isSafeToClean`（`Model/SitePaths.fs:183`）要求 `outputDir` 是 `root` 的严格子目录、非空、且不等于 `root`。这是防 `rm -rf /` 的最后一道闸。

### 阶段 6-8：载入布局 / 全局数据 / 包含片段，然后注入

```fsharp
BuildRunner.fs:101  let layouts    = LayoutChain.loadLayouts layoutsDir
BuildRunner.fs:102  let globalData = GlobalData.loadGlobalData dataDir
BuildRunner.fs:103  let includes   = LayoutChain.loadIncludes includesDir
BuildRunner.fs:107  LayoutChain.setIncludesSignature (computeIncludesSignature includes)
BuildRunner.fs:108  PageStore.setIncludes includes
```

只有**一个** `_layouts` 目录被载入（`SiteConfig.LayoutsDir`），代码中不存在"主题目录合并"机制；`models` 注释里提到 theme 的地方仅指 `_data/params.toml` 的取值优先级（`BuildRunner.fs:133-139`）。

随后把站点级变量写入 `globalData`（`:110-180`），这是模板里能直接读到 `site.*` 的唯一来源：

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

- `_prebuild.fsx` 可以 `addFilter` / `addGlobal` / `addGlobalFunction`，这些会**改变增量缓存签名**（见 3.7）。
- `_locales/<lang>/*.{toml,json,yaml}` 会被展开成 `locale.<lang>.<key>`。

### 阶段 11：内容管线

```fsharp
BuildRunner.fs:228-236
let result = PagePipeline.processContent contentDir outputDir config globalData layouts includes progress
errors.AddRange result.Errors
```

细节见 3.2 — 3.6。

### 阶段 12-13：taxonomy 与分页

```fsharp
BuildRunner.fs:242-244  TaxonomyGenerator.generate contentDir outputDir config globalData layouts includes ctx
BuildRunner.fs:250-252  PaginationGenerator.generate ... paginateFiles
```

两者都在内容管线**之后**，因为它们需要 `PageStore` 里已经填好的页面集合。细节见 3.8。

### 阶段 14-15：资产、缓存、finalize

```fsharp
BuildRunner.fs:255  AssetWriter.copyAssets root outputDir config
BuildRunner.fs:258  IncrementalCache.saveCache outputDir config globalData (prebuild filters) (locale 数)
BuildRunner.fs:274  if config.FinalizeOnError || errors.IsEmpty then FinalizeScript.run ...
```

**这里没有 HTML/CSS/JS 美化或压缩。** 源码注释（`:260-265`）明确：输出整形属于 `_finalize.fsx` 的职责，因为它看到的是完整输出树而不是单页临时结果。

---

## 3.2 `PagePipeline`：五个命名阶段

`PagePipeline.fs:166` 的 `processContent` 被刻意拆成五个阶段（文件头注释 `:1-10` 说明了拆分原因：避免增量判定散落四处导致漂移）。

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

路由扩展名白名单（`:46-48`）：`.zeta`、`.njk`、`.md`、`.markdown`，外加整名匹配的 `.zest.fsx`（`:57-59`）。
- `page.fsx` **不会**被路由；只有 `page.zest.fsx` 才是页面。原因是 `Path.GetExtension "page.zest.fsx"` 返回 `".fsx"`，无法区分（注释 `:53-55`）。

### 阶段 B：`*.html` 原生 Zeta 预处理

`processHtmlFiles`（`:96` 起）对每个 `assets`-外的 `.html` 文件：
- 含 `{{` 或 `{%` → 用 Zeta 渲染（注入 `site.*`、`page.title`、`page.<frontmatter>`、`pages/tags/collections`）；
- 否则**原字节拷贝**（不做任何编码转换）；
- 输出路径经 `SitePaths.normalizeOutputRel` + `assertWithinOutput` 校验。

### 阶段 C：元数据抽取（求值前置，可并行，供集合 API 使用）

```fsharp
PagePipeline.fs:211-245
allFiles |> mapFiles (fun f -> f, extractMetaWithText f config text)
```

- `mapFiles`（`:220`）在 `[build] parallel = true` 时是 `Array.Parallel.map`，否则是 `Array.map`——两者签名相同，所以阶段体不用复制一份。
- 失败必须**报错而不是丢弃**（注释 `:230-233`）：静默丢页会产出"绿色构建 + 缺内容"。
- 草稿（`page.Draft = true`）被排除；声明了 `@paginate` 的文件也被排除，因为 `PaginationGenerator` 独占它的 URL（`:238-242`、`:248`）。
- 结果一次性写入 `PageStore.setAllPages metaPages`（`:244`），然后 `FsiRunner.resetSession ()`（`:245`）——批量求值需要一个干净的 FSI 会话。

### 阶段 D：求值（Markdown 并行 / F# 批量）

```fsharp
PagePipeline.fs:263-286  Markdown：Parallel.ForEach，逐文件 needsRebuild 判定
PagePipeline.fs:288-320  F# 页面：filter 后 FsiRunner.evaluatePageScriptsBatch（:296）
PagePipeline.fs:322-350  F# 页面兜底：脚本失败 → 回退 Markdown 模式（带 warn）
```

这里的 `Parallel.ForEach` 都带 `parallelOptions config`（`:67`）：`[build] parallel = false` 时 `MaxDegreeOfParallelism = 1`，即退化为串行；默认 `true` 用调度器自己的上限。

**兜底逻辑很重要**：F# 脚本求值失败不会让构建失败，而是 `Diagnostics.warn` 后按 Markdown 模式再求值一次（`:323`）。因此"页面变成了 markdown 渲染结果"通常意味着上游 F# 报错了，请看日志里的 `Script evaluation failed`。

### 阶段 E：写盘（一次批量套布局 + 原子写）

```fsharp
PagePipeline.fs:332-396
LayoutChain.applyLayoutsBatched tasks layouts includes config globalData   // 一次批量
for page in rebuildPages:
    assertWithinOutput → mkdir → AtomicFile.write → IncrementalCache.updateCacheWithHash
```

写盘阶段同时完成**依赖登记**（`:362-369`）：布局链上每一层的文件路径 + 该层引用到的 include 文件的绝对路径，都通过 `IncrementalCache.recordDependency` 记到当前页面名下。这决定了后续"改布局只重建相关页面"能否成立。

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

**Zest Page 的输出协议**：脚本把 HTML `printfn` 到 stdout，`FsiRunner` 在标记之间截取整段 stdout 作为页面 HTML；`// @title` 等注解行在编译前被剥离（`FsiRunner.fs` 的 `stripHeaderLines`）。所以 `printfn` 之外的任何 stdout 输出（例如调试打印）都会被拼进 HTML。

---

## 3.4 `LayoutChain`：布局链、包含片段与批量套用

**职责**：把"布局名"解析成"从内到外的布局链"，并对每层执行 ①`{{ include name }}` 文本替换 ②Zeta 渲染（或 FSI 求值）。

### 加载规则

```fsharp
LayoutChain.fs:15-18   允许的布局扩展名：.html .htm .zeta .njk .zest.fsx .fsx
LayoutChain.fs:24      loadLayouts  → Map<去扩展名后的名字, (路径, 全文)>
LayoutChain.fs:58      loadIncludes → IDictionary<文件名, 全文>
```

- **每次构建都重新读盘**，不做时间戳缓存：编辑器保存可能不改 mtime（注释 `:20-23`）。
- 同名冲突（`a/page.html` 与 `b/page.html`）→ 按路径排序后取第一个，并对被遮蔽者打 `WARN`（`:41-47`、`:69-74`）。

### 链解析

```fsharp
LayoutChain.fs:181  nestedLayoutOf：三种嵌套写法
                    +++ layout = "base" +++        （TOML front matter）
                    <!-- @layout base -->          （HTML 注释）
                    // @layout base                （F# 注释）
LayoutChain.fs:204  layoutChain：返回 (name, path, isFsx) list，顶部布局在前
```

- 深度上限 10 且 `visited` 去重，防止 A→B→A 死循环（`:209-210`）。
- **`.zest.fsx` / `.fsx` 布局走 FSI**，其余一律走 Zeta（`:295-300`）。路由只看扩展名，不看配置。

### 渲染单层（非 F#）

`renderNonFsx`（`:227`）注入的变量：

| 键 | 说明 |
| --- | --- |
| `content` / `page.content` | 内层 HTML |
| `page.*` | front matter 全字段；`page.tags` 是 **string[]**，`page.categories` 是 list |
| `page.categories_csv` / `page.updated` | 便捷字符串 |
| `includes` 中的每个键 | 直接以文件名作为变量名 |
| `site.<k>` 与裸 `<k>` | globalData 的原生对象（数组/字典可继续遍历） |
| `pages` / `tags` / `collections` | `PageStore` 的只读快照 |

渲染失败不抛出，而是输出 `<!-- Template error: ... -->` 并写 stderr（`:285-287`）。

### 批量套用

```fsharp
LayoutChain.fs:318  applyLayoutsBatched tasks layouts includes config globalData : Map<SourcePath, html>
```

算法（`:329-364`）：先为每页解析链，求最大层级数，然后**按层级**迭代——每一层把需要 FSI 的页面合并成一次 `evaluateLayoutScriptsBatch`，Zeta 层在进程内渲染。取代了"每页进一次 FSI"，这是全站构建最主要的性能手段。

### 缓存

- `applyLayoutCached`（`:162`）：键 = `路径 | 布局内容哈希 | include 集合签名`，避免重复做 include 替换。
- `setIncludesSignature`（`:156`）：include 集合签名变化就清空该缓存。
- Zeta 过滤器只对每个 `Engine` 实例注册一次（`registeredLayoutEngines`，`:173`），因为页面并行渲染。

---

## 3.5 增量缓存

**位置**：`Build/IncrementalCache.fs`（模块注释 `:9-29` 是权威说明）。缓存写在**输出目录**内：

| 文件 | 内容 |
| --- | --- |
| `<output>/.zest-cache.log` | 每页：时间戳、输出路径、内容哈希 |
| `<output>/.zest-deps.log` | `# templates` 段（模板→哈希）+ `# deps` 段（模板→依赖它的页面） |
| `<output>/assets/.zess-cache.log` | Zess 编译缓存与依赖（`AssetWriter` 维护） |

### 三重判定

```fsharp
IncrementalCache.fs:495  needsRebuildWithText config outputDir path text
```

1. **输入签名**（`:88 computeInputsSignature`）：`config`、`globalData`、prebuild 的过滤器/函数名、locale 集合。任何变化 → 全量重建（缓存头部 token 不匹配即整体作废）。
2. **引擎签名**：`Zest.Compiler.dll` 的 mtime+size，写在缓存首行。升级/重编译后自动全量重建（`:25-29`）。
3. **页面级**：内容哈希（`:69 contentHashOf`，SHA-256 前 8 字节 hex）+ 依赖图。改一个布局 → 只重建依赖它的页面。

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

- **时间戳只是快速提示**，内容哈希才是真相（`:18-23`）。只 `touch` 文件不会触发重建。
- 缓存字段做 TSV 转义（`\t`、`\n`、`,` → `\c`，`:99-111`），不要手写解析。
- 缓存头部是版本化的：`CACHE_FORMAT_VERSION = 4`（`:36`）。改格式必须递增，否则旧缓存会被错误解读。

---

## 3.6 资产复制与 Zess 集成

```fsharp
AssetWriter.copyAssets (root: string) (outputDir: string) (config: SiteConfig) : unit   // AssetWriter.fs:12
```

行为：
- 递归复制 `<root>/assets/**` → `<outputDir>/assets/**`；
- **跳过**以 `_` 开头的 `.zess`（部分文件，`_vars.zess`），不产出 CSS；
- `.zess` 编译为同名 `.css`，并携带 source map；
- **不做**资产指纹：曾经声明过的 `[build] cache_busting` 已随死配置键一起移除；需要时在 `_finalize.fsx` 里用 `rewriteFiles` 自行加 `?v=…`；
- 复用 `assets/.zess-cache.log`，内容未变且依赖未变就跳过编译（`Zess.Cache`）。

`zess` 也可独立编译单文件：

```bash
zest zess styles/main.zess -o dist/main.css
zest zess styles/main.zess --map
```

（实现见 `src/Zest.Cli/Command/ZessCommand.cs` → `Zess.processFileTo`。）

---

## 3.7 taxonomy 与分页生成器

### `TaxonomyGenerator.generate`

```fsharp
// TaxonomyGenerator.fs:242 起
generate contentDir outputDir config globalData layouts includes ctx
```

- 归档页路径：`/<plural>/<term-slug>/index.html`；索引页：`/<plural>/index.html`。
- 模板查找顺序（见文件内 `resolveTemplate`）：`_layouts/<singular>.<ext>` → `_layouts/<taxonomy>.<ext>` → 内置默认模板；索引页用 `<plural>` → `terms`。
- **已存在的同名内容页优先**：内容目录里已有该路径就不覆盖。
- 外层再套一层 `base` 布局（若存在），否则 `DefaultLayout`。
- 渲染与写盘复用 `ArchiveSupport.batchRenderAndWrite`。

### `PaginationGenerator.generate`

```fsharp
// PaginationGenerator.fs:285 起
generate ... (paginateFiles: ConcurrentDictionary<string,bool>)
```

- 第 1 页沿用原 URL，第 2 页起为 `<原路径>page/<n>/index.html`。
- 模板里可用 `pagination.items` / `pagination.page` / `pagination.total_pages` / `pagination.prev_url` / `pagination.next_url`（通过注入的字典绑定，参见 `Zest.Cli/Starter/content/index.zest.fsx` 的真实用法）。
- 每页数量来自 front matter `@paginate N` 或 `[pagination] per_page`。

`ArchiveSupport`（`Build/ArchiveSupport.fs`）是两者的共用底座：构造 `tags`/`collections` 的 Zeta 视图、批量渲染并原子写出、统一错误收集。它是 🔒 内部模块，但改动它会同时影响 taxonomy 与分页，属高风险区域。

---

## 3.8 原子写与路径安全

| 能力 | 符号 | 位置 |
| --- | --- | --- |
| 原子写文件（临时文件 + 替换） | `AtomicFile.write` | `Build/AtomicFile.fs` |
| 输出路径规范化 | `SitePaths.normalizeOutputRel` | `Model/SitePaths.fs:158` |
| 禁止逃出输出目录 | `SitePaths.assertWithinOutput` | `Model/SitePaths.fs:172` |
| 安全清空判定 | `SitePaths.isSafeToClean` | `Model/SitePaths.fs:183` |

页面脚本与 hook 脚本都能写文件，因此**每个写入口都必须经过 `assertWithinOutput`**；这是唯一可靠的边界检查点。

---

## 3.9 进度与耗时

- `BuildProgress`（`Build/BuildProgress.fs`）持有 `Phase`、`TotalFiles`、`Processed`、`Cached`、`Errors`，由 CLI 的 `BuildAnimator` 轮询绘制进度条。
- 阶段枚举：`BuildPhase.Discovering → Evaluating → Writing → PostProcessing`（`PagePipeline.fs:215/258/338` 与 `BuildRunner` 中设置）。
- `TotalFiles` 包含 `*.html`，且每个生成文件都打一次 tick，进度条才与总数对齐（`PagePipeline.fs:159-161`）。

---

## 3.10 注意事项

1. **不要在多线程阶段共享非线程安全集合。** 管线把 `globalData`/`includes` 复制进 `ConcurrentDictionary`（`PagePipeline.fs:179-180`），就是为了避免 `Dictionary` 并发枚举崩坏。
2. **`PageStore` 是全局可变状态。** 每次构建前由 `setAllPages` 重置；并行阶段只读。
3. **布局链是静态解析的。** 链条在渲染前一次算好，不代表"运行时可以动态换布局"。
4. **`_` 开头的 `.zess` 不产物**，但 `_layouts/_xxx.zeta` **仍然会**被 `loadLayouts` 载入并按名字可用（没有下划线约定）。
5. **构建失败仍可能跑 finalize**（`FinalizeOnError` 默认 `true`）。写 `_finalize.fsx` 时不要假设 `_site` 是完整的。
6. **不要在 `PagePipeline` 里加美化/压缩**——它与 `_finalize.fsx` 的职责边界是刻意的（`PagePipeline.fs:354-356`）。
