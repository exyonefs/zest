+++
title = "第 4 章 内容模型：目录、元数据与路由"
+++

# 第 4 章 内容模型：目录、元数据与路由

**受众**：内容作者（4.1-4.5）、维护者（4.6-4.9）。
**代码**：`src/Zest.Compiler/Model/**`、`Build/FrontMatterParser.fs`、`Build/PermalinkRouter.fs`、`Execution/PageEvaluator.fs`。

本章定义"什么文件会变成一个页面、页面叫什么、放在哪、元数据从哪来"。这是全系统最稳定的一层——改它等于改站点契约。

---

## 4.1 目录约定

目录名**写死**在 `SiteDirectories`（`Model/SitePaths.fs:19-37`），不通过配置改名：

| 常量 | 值 | 用途 |
| --- | --- | --- |
| `Content` | `content` | 内容页；**不存在时自动回退到项目根** |
| `Layouts` | `_layouts` | 布局（可递归子目录） |
| `Includes` | `_includes` | 包含片段（可递归子目录，按**裸文件名**索引） |
| `Data` | `_data` | 全局数据 `.toml` |
| `Assets` | `assets` | 静态资产，原样复制到 `<output>/assets` |
| `Locales` | `_locales` | i18n 字符串表（`.toml` / `.json`） |

根目录下只有 **3 个**保留文件名（`Model/FileTypes.fs:188`）：

```
_config.toml     配置（声明式）
_prebuild.fsx    构建前脚本（动态：全局变量、过滤器、函数）
_finalize.fsx    构建后脚本（动态：美化/压缩/校验/索引）
```

它们永不参与发现、求值或路由（`FileTypes.isReservedFile`，`:209`）。**没有其他保留名，也没有兼容别名**（源码注释 `:187`）。

### 排除规则（内容发现）

`SitePaths.isExcluded`（`Model/SitePaths.fs:78`）+ `isExcludedWithConfig`（`:120`）：

1. 保留文件名 → 排除；
2. 相对 `contentDir` 的任一路径段以 `_` 或 `.` 开头 → 排除（`_drafts/`、`.well-known` 内的内容文件）；
3. **根级** `include` / `exclude` 数组（注意：不在 `[build]` 表里，见 `ConfigLoader.cs:136-137`）的 glob 再叠加。glob 语义（`:92-105`）：`*` 单段、`**` 跨段、`?` 单字符，尾部 `/*` 等价 `/**`。

> 注意：`include` 能**覆盖**下划线/点前缀规则，但**不能**覆盖保留文件名。

### 内容目录回退

```fsharp
// SitePaths.fs:67
let resolveContentDir root config =
    if String.IsNullOrWhiteSpace config.ContentDir then
        if Directory.Exists (Path.Combine(root, "content")) then <root>/content
        else root                                     // ← 无 content/ 时整个根是内容目录
    else resolvePath root config.ContentDir
```

这意味着**没有 `content/` 的项目，根目录下的 `.md` 全部会变成页面**，只有 `_`/`.` 前缀与保留名能挡住它们。

---

## 4.2 文件类型与处理通道

权威清单在 `Model/FileTypes.fs`，所有模块都必须引用这些常量而不是字面量（文件头注释 `:7-13`）。

| 扩展名 | 常量 | 通道 |
| --- | --- | --- |
| `.zest.fsx` | `ZestScript` | Zest Page → FSI 求值 → 套布局 |
| `.fsx` | `FSharpScript` | **不路由**，仅可作 `_layouts/x.fsx` 或辅助脚本 |
| `.md` / `.markdown` | `Markdown` / `MarkdownLong` | Markdown |
| `.djot` / `.dj` | `Djot` / `DjotShort` | Djot，`isDjot` 判定，两者完全等价；`.djot` 是规范后缀 |
| `.zeta` / `.njk` | `Zeta` / `Nunjucks` | Zeta 模板 |
| `.html` / `.htm` | `Html` / `HtmlLong` | 原生通道：含 `{{`/`{%` 才渲染，否则原样复制 |
| `.zess` | `Zess` | 资产，编译为同名 `.css`；`_` 前缀为 partial 不产物 |
| `.css` / `.js` / 图片 | `Css` / `JavaScript` / `Png`… | 资产，原样复制 |

聚合集合：`ZetaFamily = [Html; Zeta; Nunjucks]`（`:121`，也是 `{% extends "base" %}` 的扩展名查找顺序）、`Content`（`:128`）、`Assets`（`:133`）。

> **`page.fsx` 永远不会成为页面**（`isZestPage` 用整名后缀匹配，`:196-198`）。这是刻意的，方便把辅助脚本放在页面旁边。

---

## 4.3 `ContentMeta`：元数据的扁平记录

`Model/ContentMeta.fs:8` 定义了唯一的元数据结构。**所有三种 header 格式都归一化到它**，未知键进 `Extra`（保留原始 TOML 类型，可被模板遍历）。

| 字段 | 类型 | 来源键 |
| --- | --- | --- |
| `Layout` | `string option` | `layout` |
| `Title` | `string option` | `title` |
| `Permalink` | `string option` | `permalink` |
| `Slug` | `string option` | `slug`（目录风格路径，拼接在页面所在目录之后） |
| `Description` | `string option` | `description` |
| `Date` / `Updated` | `DateTime option` | `date` / `updated` |
| `Tags` | `string list` | `tags`、`tag`（可多次累加） |
| `Categories` | `string list` | `categories`、`category` |
| `Draft` | `bool` | `draft`（`true`/`yes`/`1`） |
| `Author` | `string option` | `author` |
| `Weight` | `int option` | `weight`、`order`（小值在前） |
| `Template` | `string option` | `template` |
| `Collection` | `string option` | `collection` |
| `Extra` | `Map<string, obj>` | 其余全部键 |

`knownKeys` 白名单见 `FrontMatterParser.fs:38-45`。

---

## 4.4 三种 header 格式

`FrontMatterParser`（`Build/FrontMatterParser.fs`）同时支持三种，且**只认文件头**（第一个真实行不是 `+++` 就不会去正文里找分隔符，`:117-129`）：

### ① TOML front matter（主格式）

```markdown
+++
title = "Hello"
date = 2026-01-02T03:04:05Z
tags = ["fsharp", "ssg"]
draft = false
[extra]
gallery = ["a.png", "b.png"]
+++

正文从这里开始
```

- 支持 local-date / local-datetime / offset-datetime、内联表、数组、`[section]`。
- `+++` 块解析失败时**降级为普通内容**而不是报错（文件头不变量 `:10-11`）。

### ② F# 注释头（`.zest.fsx`、`.fsx` 布局用）

```fsharp
/// @title Hello
/// @layout default
/// @tags fsharp, ssg
```

### ③ HTML 注释头（`.html` / `.zeta` 用）

```html
<!-- @title Hello -->
<!-- @layout default -->
```

三种格式的取值规则统一（`applyPair`，`:50-97`）：
- 值两端的引号会被剥掉；
- 标签/分类按 `[,;\s]+` 分割，`["a", "b"]`、`a, b`、`a b` 等价（`:48`、`:65-83`）；
- 日期解析失败**静默忽略**（保留 `None`），不报错。

> 单行 `@key value` 支持多行续写：写 `/// @key`（值为空）后，后续行会作为值继续拼接。

---

## 4.5 `.zest.fsx` 的 `// @` 注解

页面脚本用**单斜杠** `// @key value`（HTML/TOML 头不适用）：

```fsharp
// @title Zest 入门
// @layout default
// @tags fsharp, ssg
// @paginate 5
```

- 注解行在编译前由 `PageEvaluator.extractAnnotations` / `FsiRunner.stripHeaderLines` 剥离，**不会进入 F# 编译器**。
- `@paginate` 是分页专用键：命中的文件不进入普通求值，而交给 `PaginationGenerator`（`PagePipeline.fs:238-242`）。
- `@paginate` 之外的所有注解都会出现在 `ContentPage.Data` 里，模板可读 `page.<key>`。

元数据抽取入口：

```fsharp
PageEvaluator.extractMetaWithText : string -> SiteConfig -> string -> ContentPage option   // :164
```

它同时完成：header 解析 → `[defaults]` 合并 → 路由计算 → `ContentPage` 构造（草稿返回 `Some` 但 `Draft=true`，由管线过滤）。

---

## 4.6 路由规则

`PermalinkRouter`（`Build/PermalinkRouter.fs`）是**纯函数**：相同输入永远得到相同的 `(url, outputPath)`（文件头 `:3-5`）。

### 显式 `permalink`

```fsharp
PermalinkRouter.computePermalink permalink : string * string   // (url, outputPath)   :62
```

| 输入 | URL | 输出路径 |
| --- | --- | --- |
| `"/about/"` | `/about/` | `about/index.html` |
| `"/feed.xml"` | `/feed.xml` | `feed.xml` |
| `""` / `"/"` | `/` | `index.html` |

安全约束（`:41-53`）：含 `.`、`..` 段或控制字符 → 抛 `ArgumentException`，消息里带原始 permalink。**这是作者输入直接落到磁盘路径的唯一入口，不能放宽。**

### `slug` 覆盖

front matter 里的 `slug = "custom-path"` 替换由文件名派生的那一段；`permalink` 存在时优先于 `slug`。路径相对于文件所在目录，可以多段：

```toml
slug = "guides/install"   # content/posts/hello.dj → /posts/guides/install/
```

`PermalinkRouter.slugRoute` 复用 permalink 的段校验：`.`、`..` 和控制字符直接抛 `ArgumentException`，不会逃出输出目录。模板里的 `page.slug` 也取这个覆盖值。

### 默认路由

```fsharp
PermalinkRouter.defaultRoute relPath slug : string * string   // :84
```

- 文件名 stem 为 `index` 或 `default`（不区分大小写）→ 映射到所在目录：`posts/index.md` → `/posts/`、`posts/index.html`。
- 其他 → 每 slug 一个目录：`posts/hello.md` → `/posts/hello/` + `posts/hello/index.html`。
- 目录段统一经 `SitePaths.normalizeOutputRel`，URL 与磁盘路径**共用同一个目录字符串**，避免两者不一致（注释 `:86-87`）。

### slug 规则

`PermalinkRouter.slugify`（`:32`）**委托**给 `Zest.Compiler.Primitives.SlugFormatter.slugify`，保证 DSL 侧与路由侧不会漂移。slug 只含 Unicode 单词字符与单连字符。

### `[site] permalink_format` 已移除

曾经有一个 `PermalinkFormat` 字段（默认 `/:slug/`）：`ConfigLoader` 会读、`SiteConfigValidation.validate` 会校验非空，但**路由代码从未读取它**（`PermalinkRouter` 只有 `computePermalink` 与 `defaultRoute` 两条路径），是典型的"配置看起来生效但实际不生效"。
现在该字段与 `[build] cache_busting` 一并删除。`_config.toml` 里若还留着这两个键会被**静默忽略**（`ConfigLoader` 不校验未知键），不会导致构建失败。
→ 自定义 URL 请用 front matter `permalink`。

---

## 4.7 草稿、排序与日期

| 行为 | 位置 | 说明 |
| --- | --- | --- |
| 草稿排除 | `PagePipeline.fs:238` | `page.Draft` 为真时**连集合 API 里都不出现**（在第一遍元数据阶段就被过滤） |
| 排序权重 | `ContentMeta.Weight` | `weight`/`order` 越小越靠前；集合视图按此排序 |
| `updated` | `ContentMeta.Updated` | 布局里可用 `page.updated`（`yyyy-MM-dd` 字符串） |
| 日期解析 | `FrontMatterParser.applyPair` | `DateTime.TryParse`，失败保留 `None` |

> 没有 "future dated" 过滤：`date` 在未来的文章**仍会**参与构建。若需要"定时发布"，请在 `_finalize.fsx` 里自行处理。

---

## 4.8 `ContentPage`：管线的中间表示

`Model/ContentPage.fs:39` 是页面在管线内的唯一形态，Markdown 与 F# 两条来源都产出它。

| 字段 | 说明 |
| --- | --- |
| `Url` / `OutputPath` | 由 `PermalinkRouter` 产出；`OutputPath` **永远用正斜杠** |
| `Layout` | 布局名（无扩展名）；`None` 时用 `config.DefaultLayout` |
| `Content` | 内层 HTML（尚未套布局） |
| `ContentNodes` | `HtmlNode list`，DSL 结构化路径使用（F# 页面构建时可填） |
| `Data` | `IReadOnlyDictionary<string, obj>`，**只读是刻意的**：页面会被并行渲染，可变字典会造成跨页状态泄漏（注释 `:59-63`） |
| `Tags` / `Categories` | 分开保存，分类不会进入 tag 归档 |
| `Slug` / `SourcePath` | 缓存与依赖登记的主键 |

同一文件里还定义了 `HtmlNode`（`:24`）：`Text` / `Element(tag, attrs, children)` / `Fragment` / `Raw` / `Conditional`。**这是 `Rendering` 层的树模型，不是作者 DSL 的输出**（作者 DSL 输出字符串，见第 9 章）。

---

## 4.9 注意事项

1. **`_` 前缀不只影响资产**：内容目录里任何 `_` 或 `.` 开头的路径段都会被排除；`_includes` 内的文件按裸文件名索引，重名只保留排序靠前的一个并打 `WARN`。
2. **`+++` 必须是文件第一个非空行**，否则整块被当正文（`FrontMatterParser.fs:117-129`）。
3. **`permalink` 不接受相对段**；`../` 会直接抛异常而不是被规范化。
4. **`permalink_format` 已移除**（4.6），自定义 URL 只能用 front matter `permalink`。
5. **`ContentPage.Data` 不可写**；要附加数据请构造新的只读字典。
6. **`.zest.fsx` 的注解用 `//`，`.zeta`/`.html` 用 `<!-- -->`，`.md` 用 `+++`**——混用不会报错，只会"元数据消失"。
