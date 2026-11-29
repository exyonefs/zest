+++
title = "第 9 章 面向作者的 DSL：Zest.Markup"
+++

# 第 9 章 面向作者的 DSL：`Zest.Markup`

**受众**：写 `.zest.fsx` 页面与 F# 布局的主题作者、维护 Starter 模板的人。
**代码**：`src/Zest.Markup/**`（17 个编译单元，`Zest.Markup.fsproj:9-35`）。
**核心事实**：这是**字符串 DSL** —— 每个 builder 返回 `string`，`render` 直接打印到 stdout；stdout 就是页面正文。它**不复用**第 8 章的 `HtmlNode` 树（只有 `Values.md` 内部借用了 `HtmlWriter.renderNode`）。

---

## 9.1 项目结构

`Zest.Markup.fsproj:5-6` 说明：F# 自上而下编译，下面的顺序就是依赖顺序。

| 编译单元 | 目录 | 职责 | AutoOpen |
| --- | --- | --- | --- |
| `Dsl/Context.fs` | Dsl | 读 `context.json`，暴露 `Pages`/`Includes`/`SiteData` | 否（`module Context`） |
| `Dsl/Dsl.fs` | Dsl | 元素构造器（返回 `string`）+ `render` | 是 `:7` |
| `Dsl/DslSugar.fs` | Dsl | 控制流、集合、字符串、i18n、函数工具 | 是 `:19` |
| `Dsl/ContentGuard.fs` | Dsl | 空值守卫、校验注释、调试输出 | 否 `:9` |
| `Primitives/Text.fs` | Primitives | `slugify` / `truncate` / `readingTime` / `wordCount` / `excerpt` | 否 `:10` |
| `Primitives/Dates.fs` | Primitives | 日期格式化、`now`、URL 编解码 | 否 `:13` |
| `Primitives/Sequences.fs` | Primitives | `range`/`repeat`/`urlJoin`/`sortBy`/`flatMap` 等 | 否 `:12` |
| `Primitives/Values.fs` | Primitives | `md`/`js`/`jsonBlock`/`parseToml`/`parseYaml`/文件读写 | 否 `:12` |
| `Css/Stylesheet.fs` | Css | `CssDecl`/`CssRule`、`stylesheet { }` CE、属性函数、`Selectors` | 是 `:47` |
| `Css/Validator.fs` | Css | CSS 校验（`validateCss`） | 否 `:35` |
| `Css/Scoper.fs` | Css | 作用域化 CSS（`scopedStyleBlock`） | 否 `:15` |
| `Css/InlineStyle.fs` | Css | 内联/关键 CSS（`styleZess`/`criticalCss`） | 是 `:28` |
| `Component/Components.fs` | Component | 表单组件、`container`/`card`/`alert`/`btn*` | 是 `:7` |
| `Component/Compound.fs` | Component | `mediaObject`/`cardComponent`/`heroSection`/`cardGrid` | 是 `:7` |
| `Query/Collections.fs` | Query | 站点页面查询、分页、分组 | 是 `:9` |
| `Metadata/Seo.fs` | Metadata | meta / OG / Twitter / canonical | 否 `:10` |
| `Metadata/Feeds.fs` | Metadata | RSS / Atom / Sitemap XML | 否 `:10` |

**依赖方向**：`Zest.Markup` → `Zest.Compiler`（`:45` 的 `ProjectReference`），反向不成立。注释 `:41-44` 说明原因：`md` 需要 `Zest.Compiler.Html.Markdown.toHtml`，而 FSI 隔离只复制 `Zest.Markup.dll`，`Zest.Compiler.dll` 从 app base 目录解析，避免加载第二份 `FSharp.Core`。

---

## 9.2 脚本里实际能用到哪些符号

引擎注入的前导代码（`FsiRunner.buildPreamble`，`Execution/FsiRunner.fs:83-116`）已经做了这些 `open`：

```fsharp
open Zest.Markup                      // 触发所有 [<AutoOpen>]：Dsl DslSugar Stylesheet InlineStyle Components Compound Collections
open Zest.Markup.Dsl
open Zest.Markup.Components
open Zest.Markup.DslSugar
open Zest.Markup.Collections
open Zest.Markup.Values               // 非 AutoOpen，必须显式
open Zest.Markup.Seo                  // 非 AutoOpen
open Zest.Markup.Feeds                // 非 AutoOpen
```

此外还有 `open System` / `System.Text.RegularExpressions` / `System.Collections.Generic`（`FsiRunner.fs:94-96`），以及一个内建的 `consoleLog` 函数（`:115`，写 stderr）。

因此 `.zest.fsx` 里可以直接用 `div`/`p`/`text`/`md`/`seoHead`/`rssXml`/`styles…`/`page { }`，**不需要自己 `open`**。F# 布局（`buildLayoutPreamble:255-282`）注入的是同一份列表。

需要注意的口径差异：仓库根 `README.md` 说「`open Zest.Markup` 就够」，这对 `Dsl`/`DslSugar`/`Stylesheet`/`InlineStyle`/`Components`/`Compound`/`Collections` 成立，但 `Values`/`Seo`/`Feeds` 不是 `[<AutoOpen>]`，必须显式 `open` —— 引擎的 preamble 就是在替你做这件事。

`Context` 不是 `[<AutoOpen>]`，但 preamble 显式调了：

```fsharp
Zest.Markup.Context.ensure(@"<context.json>") |> ignore   // FsiRunner.fs:100
```

---

## 9.3 `render`：唯一的输出约定

```fsharp
Dsl.render (nodes: string list) : unit = printf "%s" (String.concat "\n" nodes)   // Dsl.fs:396
```

- **打印到 stdout，不返回字符串**。求值器把整个 FSI stdout 当页面正文（第 7 章）。
- 节点之间插 `\n`，**末尾不加换行**。
- Starter 实际用的是 `printfn "%s" body`（`Zest.Cli/Starter/content/index.zest.fsx:55`），它比 `render` 多一个尾换行，对 HTML 无影响。`render [ … ]` 是等价写法，但在 Starter 里没有出现。
- 用 `// @layout default` 注解（front-matter 风格注释）让输出被布局包裹；不写就是裸正文。

---

## 9.4 `Dsl`：元素层

所有元素构造器都建立在这三个原语上（`Dsl.fs:30-56`）：

```fsharp
Dsl.htmlEncode (s: string) : string                                  // :13  & < > "
Dsl.text  (s: string) : string = htmlEncode s                        // :20
Dsl.raw   (s: string) : string = s                                   // :23
Dsl.attr  (k: string) (v: string) : string = k="htmlEncode(v)"       // :30
Dsl.elem  (tag: string) (attrs: string list) (children: string list) // :34
Dsl.voidElem (tag: string) (attrs: string list)                      // :52
```

`voidElem`（`:48-56`）有一个安全回退：tag 不在 `voidTags`（`:43-46`，与第 8 章 `HtmlWriter.voidTags` 同步）时**退化为 `elem`**，输出显式闭合标签 —— 否则 `<script src="x" />` 会让解析器把后续所有节点吞进 `<script>`。

元素清单（按 `Dsl.fs` 分组）：

| 分组 | 符号 | 行号 |
| --- | --- | --- |
| 内联 | `a url ch` / `span` / `code` / `strong` / `em` / `small` / `mark` / `del` / `abbr title ch` | `:59-67` |
| void | `img src alt` / `br ()` / `hr ()` / `wbr ()` | `:70-72`、`:123` |
| 块级 | `h1`…`h6` / `p` / `div` / `section` / `article` / `nav` / `header` / `footer` / `main` / `ul` / `ol` / `li` / `blockquote` / `pre` | `:75-93` |
| 表格 | `table` `thead` `tbody` `tr` `th` `td` | `:94-99` |
| 结构 | `dl` `dt` `dd` `aside` `figure` `figcaption` `address` `cite` `q` `sub` `sup` `kbd` `samp` `dfn` `ins` `b` `i` `u` `s` `time` `summary` `details` `dialog` | `:102-129` |
| 表单 | `form action ch` / `input t n v` / `button` / `textarea` / `select` / `option` / `label for` / `inputText`…`inputRange` | **`Component/Components.fs:12-61`**（`Dsl.fs` 里没有表单元素） |
| 表单补充 | `fieldset` / `legend` / `progress` / `meter` / `output` | `:132-145` |
| 媒体 | `video src ch` / `audio src ch` / `iframe src` / `canvas id ch` / `svg` / `picture` / `source src type` / `track` / `embed` / `param` / ``object`` `data type' ch` | `:150-166` |
| 脚本/模板 | `noscript` / `template id ch` / `slot name ch` / `script src` / `scriptInline code` / `style css` | `:169-203` |
| 文档 | `doctype` / `html` / `head` / `body` / `title` / `meta attrs` / `link rel href` | `:188-194` |
| 类名变体 | `divClass`…`svgClass`、`imgClass`、`aClass`、`aHref`、`aBlank`、`codeBlock lang c` | `:208-232`、`:235-297` |
| `C` 别名 | `divC` ≡ `divClass`、`aC` ≡ `aClass`、`imgC` ≡ `imgClass` … | `:299-387` |
| 属性助手 | `cls` `id'` `role` `href` `src` `type'` `name'` `value'` `placeholder` `title'` `width'` `height'` `alt` `lang` `tabindex` `data' k v` `aria k v` `boolAttr name on` | `:425-470` |
| 其它 | `htmlSafe` `attrSafe` `urlSafe` `jsSafe` `comment` `nbsp` `fragment` `fragmentLines` `attrsOf` `el` `elVoid` `showIf` `hideIf` | `:390-496` |

### 命名冲突：`title` vs `title'`

`Dsl.fs:192` 的 `title ch` 是 `<title>` 元素；`:447` 的 `title' v` 才是 `title="…"` 属性。**同类还有 `type'`/`name'`/`value'`/`id'`/`width'`/`height'`** —— 带撇号的一律是属性助手。

### `C ≡ Class`

`Dsl.fs:305-312` 的注释是规范：`Zest.Markup` 里后缀 `C` **等同** `Class`，两种拼写产出相同 HTML（`divC` vs `divClass`）。这是为兼容旧脚本保留的双写法。

---

## 9.5 `DslSugar`：控制流与集合糖

`DslSugar.fs` 全是 `string` 层面的助手（`:20` 起），按用途分组：

| 分组 | 符号 | 行号 |
| --- | --- | --- |
| 拼接 | `yieldBlock` / `yieldInline` / `inline cond a b` / `defaultTo` / `coalesceStr` / `switchValue` / `matchCond` / `ifElse` | `:26-72` |
| 迭代 | `eachWith items sep f` / `eachLine` / `eachInContainer tag` / `repeatStr` / `numberedList` / `forRange` | `:78-99` |
| 包裹 | `wrapIn tag` / `addClass cls` / `addC` | `:114-127` |
| 文本元素 | `divText`…`aTextC`、`ulFrom`/`olFrom` | `:135-207` |
| 转换 | `str` / `intStr` / `floatStr fmt` / `boolStr` / `optStr` / `optOr` / `optMap` / `optWhen` | `:213-239` |
| 连接 | `joinLines` / `joinComma` / `joinWith` | `:245-251` |
| 列表 | `filterNotEmpty` / `takeFirst` / `skipFirst` / `chunk` / `intersperse` | `:256-277` |
| 字符串 | `truncateStr` / `padRight` / `padLeft` / `pluralize` / `pluralizeWith` / `capitalize` / `titleize` | `:285-315` |
| i18n | `t key` / `tLang key lang` | `:334`、`:355` |
| pjax | `pjaxScript ()` | `:371` |
| 函数工具 | `tryCatch` / `asyncMap` / `debounce` / `throttle` / `memoize` / `tap` / `curry` / `uncurry` / `pipe2` / `pipe3` | `:380-469` |
| 序列 | `flatten` / `interleave` / `zipWith` / `splitBy` / `startsWith` / `endsWith` / `contains` / `replaceAll` | `:475-526` |

`t` 的查找规则（`:334-352`）：先查 `siteData["locale.{site.language}.{key}"]`，未命中则在所有 `locale.*` 前缀键中找以 `.{key}` 结尾的，仍无则**返回 key 本身**（不抛错，便于发现缺失翻译）。键是**扁平点号字符串**，与第 4 章的 locale 表展开一致。

---

## 9.6 `Components` 与 `Compound`

`Component/Components.fs`（`[<AutoOpen>]`）：表单元素（`:12-61`）、`container`/`row`/`col`/`card`/`badge`（`:64-68`）、`alert*`（`:71-75`）、`btn*`（`:78-81`）、`each`/`opt`/`renderIf`/`renderOpt`（`:92-96`）、`navLink`/`navList`/`breadcrumb`（`:102-123`）、`tagBadges`/`badgeClass`（`:129-137`）、`icon`/`figureResponsive`/`videoEmbed`（`:143-163`）、`progressBar`/`meterBar`（`:169-178`）、`socialLink`/`contactList`（`:183-193`）。

`Component/Compound.fs`（`[<AutoOpen>]`，`:8`）：四个组合件 —— `mediaObject`（`:13`）、`cardComponent`（`:23`）、`heroSection`（`:33`）、`cardGrid items cardFn`（`:43`）。

注意 `Components.fs:85-90` 的注释：`figure`/`details` 这类与 `Dsl` 重名的组件**已被移除**，只保留 `Dsl` 的版本，避免「同一调用随 `open` 顺序而变意」。

---

## 9.7 `Collections`：站点级查询

`Query/Collections.fs`（`[<AutoOpen>]`）**不读文件**，全部走 `Context.get ()`（`Context.fs:124`），即在 `_prebuild.fsx` 之后、本页求值之前冻结的 `context.json` 快照。

```fsharp
type PageInfo = {| url; title; date; slug; description; tags: string[]; author; category |}   // :17-25
```

| API | 语义 | 行号 |
| --- | --- | --- |
| `sitePages ()` | 全部页面 | `:28` |
| `recentPages n` | 按 `date` 降序，过滤空日期 | `:31` |
| `pagesByTag` / `pagesByAllTags` / `pagesByAnyTag` | 标签筛选（大小写不敏感） | `:38`、`:253`、`:260` |
| `pagesByDir` / `pagesByCollection` | URL 目录 / 首段集合 | `:45`、`:50` |
| `pagesByYear` / `pagesByAuthor` / `pagesByCategory` | 字段筛选 | `:267`、`:275`、`:282` |
| `allTags ()` / `allCollections ()` | 去重枚举 | `:55`、`:62` |
| `searchPages q` / `searchPagesAdvanced pat` | 标题/描述子串 / 正则 | `:69`、`:319` |
| `includePartial name` | 取 `context.Includes[name]` | `:78` |
| `siteData key` / `siteSection prefix` | 读 `siteData` | `:84`、`:90` |
| `sortPagesBy field dir` / `pagesSortedBy` | 按字段排序 | `:99`、`:290` |
| `filterPagesBy pred` | 任意谓词 | `:111` |
| `groupPagesByYear` / `ByMonth` / `groupPagesBy field` | 分组 | `:115`、`:305`、`:202` |
| `relatedPages url n` / `relatedPagesByCategory` | 相关性 | `:125`、`:338` |
| `tagCloud minCount` / `tagCloudWeighted w` | 标签云 | `:141`、`:355` |
| `getPage url` / `getCollection name` / `pageCount ()` | 单点查询 | `:243`、`:248`、`:75` |
| `pagesLimit` / `pagesOffset` | 截取 | `:294`、`:298` |

分页（11ty 风格）自成一组：

```fsharp
type Page<'a> = { items; pageNumber (1-based); totalPages; totalItems; hasPrev; hasNext; prevUrl; nextUrl }  // :153-162
paginate (perPage: int) (urlFor: int -> string) (items: 'a seq) : Page<'a> list                            // :167
paginatePages (perPage) (urlFor)                                                                          // :186
group (keyFn) (items) : (string * 'a list) list                                                           // :193
where (prop: string) (value: string) (items: _ array)                                                      // :229
```

> 与 `// @paginate` 的区别：`// @paginate N` 是**构建期**注解，由 `Build/PaginationGenerator` 把同一页面渲染多份并注入 `pagination` 绑定（第 3 章）；`Collections.paginate` 是**脚本内**手动切片，两者互不依赖。

---

## 9.8 `Values`：内容与数据助手

`Primitives/Values.fs`（需显式 `open Zest.Markup.Values`）：

```fsharp
Values.md (markdownText: string) : string          // :185  HtmlWriter 渲染的内联 HTML（先 dedent）
Values.markdown / mdDedent                          // :189 / :192
Values.js (code: string) : string                   // :197  <script> 包裹 + jsSafe
Values.javascript / jsModule                        // :201 / :204
Values.jsonBlock (name: string) (data: obj) : string// :217  <script type="application/json" id=...>
Values.dedent (text: string) : string               // :180
Values.interp (template) (vars) / interpSafe        // :34 / :45   `{name}` 占位
Values.readAllText / writeAllText / readAllLines    // :98 / :102 / :108
Values.parseYaml / loadYaml / parseToml / loadToml  // :116 / :143 / :147 / :163
Values.configGet key default cfg                    // :166
Values.switchStr / condStr / chainCond / choose     // :17-29
Values.takeN / skipN / filterBy / mapBy / groupBy   // :58-69
Values.intersperseStr / zipLists / sum / avg / minVal / maxVal  // :77-91
```

`md`（`:185`）是 F# 侧写 Markdown 的唯一入口：`Authoring.md` → `Markdown.toHtml` → 用 `HtmlWriter.renderNode`（`:176`）转成字符串。所以内联 Markdown 与第 8 章共用同一条 Markdig 管线与 URL 消毒。

`parseToml`/`parseYaml` 返回 `Map<string, string>`（扁平），**不是**嵌套结构；嵌套表会被压成点号键或丢层级，读复杂数据请用 `page`/`siteData` 提供的对象图。

---

## 9.9 `Seo` 与 `Feeds`

`Metadata/Seo.fs`（需显式 `open`）：

```fsharp
Seo.metaTags title description url image siteName        // :19
Seo.openGraphTags title description url image ogType     // :33
Seo.twitterCardTags cardType title description image site// :48
Seo.canonicalUrlTag url                                  // :60
Seo.hreflangTag lang url                                 // :64
type SeoPage = { url; title; description; image; siteName; … }   // :72
Seo.openGraphHtml page / twitterCardHtml page card / canonicalUrl page / seoHead page siteName  // :84-102
```

`Metadata/Feeds.fs`：

```fsharp
type FeedItem = { … }      // :15
type SitemapItem = { … }   // :23
Feeds.rssXml   feedPath language siteTitle siteUrl siteDescription (pages: FeedItem[])   // :46
Feeds.atomXml  feedPath language siteTitle siteUrl siteDescription authorName (pages)    // :86
Feeds.sitemapXml baseUrl (pages: SitemapItem[])                                          // :126
```

Starter 的 `content/feed.zest.fsx`、`atom.zest.fsx`、`sitemap.zest.fsx` 是直接调用样例。以 `feed.zest.fsx` 为例（`:7-27`）：从 `Context.get().SiteData` 取 `site.base_url`（缺省 `https://example.com`，末尾 `/` 会被裁掉）、筛 `p.date <> ""` 的页面、按日期降序映射成 `Feeds.FeedItem`，最后 `printfn "%s" (Feeds.rssXml "/feed.xml" language siteTitle siteUrl siteDesc articles)` —— 第一个参数**必须与 `// @permalink` 一致**（文件内 `:25-26` 的注释即此约定）。日期是字符串，RFC822 格式化在 `Feeds.fs:40` 内部完成。

---

## 9.10 样式层：`Stylesheet` / `Validator` / `Scoper` / `InlineStyle`

与第 6 章的 **Zess 文件编译器**完全不同：这里是**在 F# 里构造 CSS**，输出字符串。

```fsharp
type CssDecl = { Property: string; Value: string }          // Stylesheet.fs:25
type CssRule = { Selector: string; Declarations: CssDecl list }  // :32
```

### 9.10.1 `stylesheet { }` CE

```fsharp
type StylesheetBuilder() =            // :138
    member _.Yield(rule) / Combine / Zero / Delay / For / Run → compileStylesheet
let stylesheet = StylesheetBuilder()  // :156
```

用法（`:150-155` 的文档注释即规范）：

```fsharp
open Zest.Markup.Stylesheet
open Zest.Markup.Stylesheet.Selectors

let css = stylesheet {
    body [ bg "#000"; color "#0f0"; fontFamily "monospace" ]
    hover "a" [ color "#0ff" ]
    cls "container" [ maxWidth "1200px"; margin "0 auto" ]
}
```

编译入口：`compileStylesheet`（`:53`）、`compileStylesheetMinified`（`:64`）、`compileStylesheetWithDiagnostics`（`:86`，返回 `CssCompileResult` 并把空规则记为 warning）。

### 9.10.2 属性函数与选择器

- **属性函数**：`bg` `bgColor` … `color` `fontSize` `width` `margin*` `padding*` `border*` … 从 `:161` 起按 CSS 分类铺开，全部是 `v -> CssDecl`。
- **`Selectors` 子模块**（`:384`）：
  - 元素选择器是**函数** `CssDecl list -> CssRule`（`body`/`h1`/`a`… `:397-507`）—— 因为 F# 没有 `Invoke` 应用语法，旧的 `Sel` 类被删除（`:38-41` 注释）。
  - `cls name`（`:512`）、`id name`（`:515`）、`attrSel`（`:518`）、`selectors ["h1";"h2"]`（`:522`）、`rawSel`（`:394`）。
  - 伪类组合子：`hover "a" [...]`、`active`、`focus`、`focusVisible`、`firstChild`、`before`、`after`（`:536-546`）、`nthChild n`（`:548`）。
  - 断点常量：`sm`/`md`/`lg`/`xl`（`:555-558`）。
- `validateValue prop value`（`:104`）：对长度类属性做「像不像合法长度」的启发式检查，返回 `Some msg` 而不是抛错。

### 9.10.3 `Validator`

```fsharp
Validator.setLevel / getLevel            // :40 / :44  全局级别（默认 Warn）
Validator.validateDetailed (css: string) : CssValidationIssue list   // :272
Validator.validateCss (css: string) : string                          // :302
Validator.checkBrackets (css: string) : bool                          // :143
```

覆盖：已知属性名（`knownProperties`，`:47`）、危险规则（`:121`）、颜色格式（`:129-136`）、声明格式（`:231`）、空规则（`:258`）。

### 9.10.4 `Scoper` / `InlineStyle`

```fsharp
Scoper.generateScope () / applyScope scopeAttr css / applyScopeWithAttr scopeId css / scopedStyleBlock css   // :18 / :82 / :111 / :118
InlineStyle.styleZess compiledCss        // :48   <style> + 已编译 CSS（空白输入返回 ""）
InlineStyle.styleFromZess rules          // :59
InlineStyle.styleFromZessMinified rules  // :70
InlineStyle.styleCss css                 // :88
InlineStyle.styleScoped css              // :105
InlineStyle.styleScopedOnly css          // :113
InlineStyle.inline inlineZess            // :124
InlineStyle.styleExternal zessPath       // :136
InlineStyle.styleInlineExternal zessPath // :151
InlineStyle.criticalCss css selectors    // :175
```

`styleZess` 与 `Dsl.style` 的区别只在空输入：前者返回 `""`（不产出空 `<style>`），后者无此保护（`Dsl.fs:203-205` 注释）。两者的 CSS 都经 `escapeRawTagClose "style"` 处理，含 `</style` 字面量不会截断文档。

---

## 9.11 `Context`：脚本侧的数据入口

```fsharp
type ZestContext(ctxFile: string) =       // Context.fs:25
    member _.Pages    : {| url; title; date; slug; description; tags; author; category |}[]   // :61
    member _.Includes : IDictionary<string, string>                                            // :82
    member _.SiteData : IDictionary<string, obj>                                               // :87

Context.set ctx      // :106
Context.ensure ctxFile : ZestContext   // :111  按 (path, mtime) 缓存
Context.get () : ZestContext           // :124  未初始化时 failwith
```

`jsonToNative`（`:35-59`）：把 JSON 递归转成 `string`/`int64`/`float`/`bool`/`null`/`obj[]`/`IDictionary`。这是为了让脚本能直接 `data.[k] <> ""`、`url.TrimEnd('/')` —— 早期泄漏 `JsonElement` 导致 `FS0001`（`:30-34` 注释）。

---

## 9.12 `Primitives`（Text / Dates / Sequences）

```fsharp
Text.slugify / truncate n / stripHtml / readingTime / wordCount / excerpt n / titleCase / defaultValue / coalesce   // :13-66
Dates.formatDate / formatDateCustom fmt / formatDateIso / formatDateRfc / dateAddDays / dateDiff / now () / currentYear / urlEncode / urlDecode  // :16-53
Sequences.kv / kvList / kvGet / range / repeat / urlJoin / isAbsoluteUrl / toString / toInt / toBool
         / ternary / asOption / applyWhen / applyUnless / tryWith / dictOf / takeWhile / skipWhile
         / partition / sortBy / sortByDesc / dedup / flatMap                                     // :16-132
```

`Dates.formatDate*` 接受 `string` 日期（前端传入的 `date` 字段就是字符串），`Dates.now ()` 返回 `yyyy-MM-dd`。

---

## 9.13 `ContentGuard`

`Dsl/ContentGuard.fs` 是「内容缺失不留白洞」的策略层，**不抛异常**，只产出 HTML 注释：

```fsharp
ContentGuard.guard value render fallback            // :13  空串走 fallback
ContentGuard.guardOpt / guardList                   // :18 / :24
ContentGuard.validate cond msg content              // :29  <!-- VALIDATION ERROR: msg -->
ContentGuard.require fieldName value                // :34  <!-- REQUIRED FIELD MISSING: x -->
ContentGuard.warnIf cond msg content                // :40  <!-- WARNING: msg -->
ContentGuard.debug fmt args / trace label value     // :46 / :51  写 stderr
```

`fail_on_error` 相关的失败判定在 `_finalize.fsx` 侧（`FinalizeScript.setFailOnError`，第 7 章），与这里无关。

---

## 9.14 注意事项

1. **一切返回 `string`，不要期待节点树**。想「先构造再改」，只能拼字符串或用 `DslSugar.wrapIn`/`addClass` 一类文本操作。
2. **`text` 会转义，`raw` 不转义**。`text`（`Dsl.fs:20`）走 `htmlEncode`；把用户输入喂给 `raw` 等于放弃转义。
3. **`render` 只打印**（`:392`）：出现在脚本中间会**提前产出**内容，且顺序即 stdout 顺序。常规写法是最后一次性 `render [...]`。
4. **不要同时 `open Zest.Compiler.Rendering`**（第 8 章 8.10 第 1 条）：`text`/`raw`/`divC`/`aC`/`img`/`br`/`title` 全部同名异义。
5. **`Context` 数据是构建期快照**：`Collections` 的所有查询都读 `context.json`（第 7 章），`_prebuild.fsx` 之后新增/修改的页面不会出现在 `sitePages ()` 里。
6. **`t` 找不到时返回 key**（`DslSugar.fs:352`）：不会报错，所以错别字只会静默显示为键名。
7. **`parseToml`/`parseYaml` 是扁平的 `Map<string,string>`**：嵌套结构会失真；复杂配置请走 `siteData` 或 hook 脚本。
8. **`stylesheet { }` 与 Zess 不是一回事**：前者是 F# 构造 CSS（本节 9.10），后者是 `.zess` 文件编译器（第 6 章）。`Stylesheet.compileStylesheet` 不处理变量、嵌套、`@extend` —— 那些能力只在 Zess 里。
9. **`InlineStyle.styleZess` 才做空输入保护**：`Dsl.style`（`Dsl.fs:206`）没有，空 CSS 会产出空 `<style></style>`。但 `</style` 消毒两边都有：`Dsl.style`、`InlineStyle` 的 5 个 `<style>` 生成点、`Scoper.scopedStyleBlock` 都走 `Escape.escapeRawTagClose "style"`（`Rendering/Escape.fs:71`），与第 8 章 `Elements.style` 语义一致。
10. **`Values.md` 依赖 `Zest.Compiler.dll`**：只用 `Zest.Markup.dll` 的独立 FSI 场景（不经引擎 preamble）必须自己 `#r` 两份程序集，否则 `md` 在运行期 `TypeLoadException`（`Zest.Markup.fsproj:41-45`）。
