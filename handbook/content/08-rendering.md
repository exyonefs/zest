+++
title = "第 8 章 渲染层：HtmlNode、HTML 写出与格式化"
+++

# 第 8 章 渲染层：HtmlNode、HTML 写出与格式化

**受众**：编译器维护者、需要给引擎扩渲染能力（新增元素/属性/压缩策略）的开发者。
**代码**：`src/Zest.Compiler/Rendering/**`（12 个编译单元）+ `src/Zest.Compiler/Model/ContentPage.fs` 的 `HtmlNode`。
**核心事实**：Zest 并存**两套 HTML DSL** —— 本章的 **节点树 DSL**（`HtmlNode` → 字符串）与第 9 章的**字符串 DSL**（`Zest.Markup.Dsl`，直接拼字符串）。站点脚本默认只拿到后者；节点树 DSL 服务于引擎内部（Markdown/Djot 内联、`page { }`、Zeta 侧的 Markdown 渲染器）。

---

## 8.1 分层与边界

`Zest.Compiler.fsproj:66-83` 把渲染层排在 `Zeta` 之后、`Execution` 之前，说明它**不依赖**模板引擎，只依赖 `Model` 与 `Zess`：

```
Model(HtmlNode) → Rendering(Escape → Elements → Attributes → Modifiers → Components
                            → HtmlWriter → Formatting → Markdown → Authoring
                            → PageBuilder → Pjax)
```

编译顺序即依赖顺序（F# 自上而下）：

| 模块 | 文件 | AutoOpen | 状态 | 主链路/外部调用点 |
| --- | --- | --- | --- | --- |
| `Escape` | `Escape.fs:24` | 否 | ✅ | `HtmlWriter`、`Dsl.fs:202`、`Dsl.fs:421`、`Components.fs:210` |
| `Elements` | `Elements.fs:15` | 是 | ✅（本层内） | `Authoring`、`Modifiers`、`Components` |
| `Attributes` | `Attributes.fs:15` | 是 | ⚠️ | 仅本层，无外部调用 |
| `Modifiers` | `Modifiers.fs:15` | 是 | ⚠️ | 仅本层 |
| `Components` | `Components.fs:15` | 是 | ⚠️ | 仅本层，构建链路未用 |
| `HtmlWriter` | `HtmlWriter.fs:12` | 否 | ✅ | `PageBuilder.fs:66`、`Zest.Markup/Primitives/Values.fs:176` |
| `Formatting` | `Formatting.fs:81` | 否 | ✅ | `FinalizeScript.fs:232-237`（注入 `_finalize.fsx`） |
| `Markdown` | `Markdown.fs:25` | 否 | ✅ | `BuildRunner`（Zeta `{% markdown %}`）、`.md` 页面、`PageStore` |
| `Djot` | `Djot.fs` | 否 | ✅ | `.djot` 页面、`PageStore`、`Authoring.djot`、`md` 之外的内容助手 |
| `Authoring` | `Authoring.fs:19` | 否 | ✅ | `Zest.Markup/Primitives/Values.fs:181,186,198,205` |
| `PageBuilder` | `PageBuilder.fs:12` | 否 | ✅ | FSI 前导代码 `let page = …`（`FsiRunner.fs:114/280`） |
| `Pjax` | `Pjax.fs:22` | 否 | ✅ | `BuildRunner.fs:178`、`ZetaFilters.fs:395`、`DslSugar.fs:371` |

---

## 8.2 `HtmlNode`：唯一的节点类型

定义在 `Model/ContentPage.fs:24-34`，只有 5 个情形：

```fsharp
type HtmlNode =
    | Text of string                                            // :25  渲染时转义
    | Element of tag: string * attributes: (string * string) list * children: HtmlNode list  // :26
    | Fragment of HtmlNode list                                 // :27
    | Raw of string                                             // :30  原样输出
    | Conditional of condition: bool * node: HtmlNode          // :34  构造时求值
```

设计约束（源码注释 `:16-22`、`:31-33`）：

- **没有 `Repeat` 情形**：重复就是 `Fragment` + 已 `map` 的列表。
- **`Conditional` 是急切的**：条件在**构造节点时**求值，渲染器不持有闭包 —— 所以「后渲染阶段改数据」不会影响已构造的 `Conditional`。
- **`Raw` 是唯一的逃逸口**：只能是 DSL 自己产出的标记（`Authoring.raw/md/js`、`Elements.doctype`），不接受用户文本。

---

## 8.3 `HtmlWriter`：节点转字符串

```fsharp
HtmlWriter.renderNode (node: HtmlNode) : string          // :47
HtmlWriter.render (nodes: HtmlNode list) : string        // :63
HtmlWriter.renderPretty (nodes: HtmlNode list) : string  // :94
HtmlWriter.escapeComment : string -> string              // :32（= Escape.escapeComment 的别名）
```

写出规则（`renderNode`，`:47-61`）：

| 节点 | 输出 |
| --- | --- |
| `Text s` | `Escape.escapeText s` |
| `Raw s` | `s`（不转义） |
| `Fragment ns` | 各子节点结果 `String.concat ""`（**无分隔符**） |
| `Conditional(true, n)` | `renderNode n` |
| `Conditional(false, _)` | `""` |
| `Element(tag, attrs, ch)` 且 `tag ∈ voidTags` | `<tag attrs>` —— **不带尾部 `/`** |
| 其它 `Element` | `<tag attrs>children</tag>` |

两个关键细节：

1. **void 元素表**在 `:15-18`（`area base br col embed hr img input link meta param source track wbr`），与 `Zest.Markup/Dsl.fs:43` 的 `voidTags` 是两份**需要手工同步**的副本（`Dsl.fs:41-42` 注释明确写了 "keep the two in sync"）。
2. **属性写出**在 `renderAttrs`（`:34-45`）：
   - 名字非法（含空白、`= < > " ' \``）→ **丢弃该属性**并 `Escape.reportInvalidAttrName`（同一名字全程只警告一次）；
   - **值为空串 → 输出裸名**（`checked`），这是 DSL 表达布尔属性的方式；
   - 否则 `k="escaped(v)"`。

`renderPretty`（`:94`）只在 `Raw`→字符串的调试场景有用：块级标签（`blockTags`，`:21-28`）换行缩进，`<pre>` 被显式排除（`:82`，否则缩进会变成内容）。**构建主链路不用它** —— 输出 HTML 的格式由第 3 章的 `_finalize.fsx` 决定。

---

## 8.4 `Escape`：全项目唯一的转义实现

`Escape.fs:24` 起。所有调用方都必须走这里（`HtmlWriter.fs:10` 注释），否则会出现两个不一致的转义规则。

```fsharp
Escape.escapeText (text: string) : string                 // :58  WebUtility.HtmlEncode（& < > " '）
Escape.escapeAttrValue (value: string) : string           // :55  同上，用于双引号属性值
Escape.escapeComment (text: string) : string              // :64  `--`→`- -`，`<`/`>`→实体
Escape.escapeRawTagClose (tag: string) (text: string)     // :81  `</style` → `<\/style`
Escape.jsSafe (text: string) : string                     // :94  `</`、U+2028、U+2029
Escape.isValidAttrName (name: string) : bool              // :38
Escape.reportInvalidAttrName (name: string) : unit        // :46  按名字去重告警
```

为什么需要三个不同的转义：

- **`escapeComment`**：注释体里 `--` 非法，而 `-->` 会提前闭合注释。
- **`escapeRawTagClose`**：`<style>`/`<script>` 的内容是 `Raw`，样式/脚本**字符串里**出现 `</style>` 会截断元素。改成 `<\/style` 后 CSS/JS 语义不变（两者都把 `\/` 视为转义的 `/`）。正则按 tag 缓存在 `rawCloseCache`（`:71`）。
- **`jsSafe`**：除了 `</`，还要处理 U+2028/U+2029 —— JS 里它们是换行符，会截断字符串字面量。`DslSugar`/`Dsl`/`Authoring`/JSON 注入共用它。

`isValidAttrName` 用的是**黑名单**（`:33-35`）而非白名单，理由见注释：`x-on:click`、`@click`、`v-bind:href` 这类框架属性是合法的。

---

## 8.5 元素 / 属性 / 修饰器 / 组件

### 8.5.1 `Elements`（`Elements.fs:15`，`[<AutoOpen>]`）

按类别分组的**函数式元素构造器**，全部直接返回 `HtmlNode`：

| 类别 | 代表符号 | 行号 |
| --- | --- | --- |
| 原语 | `text` / `raw` / `frag` | `:18-20` |
| void | `br` / `hr` / `img src alt` | `:23-25` |
| 内联 | `a` / `aBlank` / `aHref` / `span` / `strong` / `em` / `code` / `abbr` | `:28-38` |
| 块级 | `div` `p` `h1`…`h6` `ul` `ol` `li` `blockquote` `pre` `details` | `:41-54` |
| 语义 | `header` `footer` `nav` `main` `section` `article` `aside` `figure` | `:57-67` |
| 表格 / 表单 | `table`…`td`、`form` `input` `button` `select` `option` `label` | `:70-84` |
| 表单扩展 | `inputText`…`inputUrl`、`inputCheckbox`、`inputRadio` | `:87-116` |
| 媒体 | `video` `audio` `sourceEl` `trackEl` `iframe` `canvas` `svg` | `:119-130` |
| 文档结构 | `doctype` `html` `head` `body` `title` `meta` `link` `stylesheet` `script` `scriptInline` `style` | `:169-183` |
| 泛型 | `el tag attrs ch` | `:186` |

需要注意的三处非直观实现：

- **布尔属性**：`checkedAttr`（`:96`）返回 `["checked", ""]` 或 `[]`。空值恰好被 `HtmlWriter` 写成裸名。注释 `:91-95` 记录了历史 bug：反向写法曾产出 `="checked"`（空名属性）。
- **`scriptInline`**（`:181`）：`Raw (Escape.jsSafe code)`，不能直接塞 `Text`。
- **`style`**（`:183`）：`Raw (Escape.escapeRawTagClose "style" css)`。
- `br`/`hr` 是**值**（无参数），而第 9 章 `Zest.Markup.Dsl.br` 是函数 `br ()` —— 两者同名不同形。

### 8.5.2 `Attributes`（`Attributes.fs:15`，`[<AutoOpen>]`）

`attr k v = (k, v)`（`:18`），其余 80+ 个都是它的特化，返回**二元组**而非字符串：

```fsharp
id / cls / styleA / href / src / alt / rel / target / data k v / ariaLabel / role   // :19-29
name / value / placeholder / width / height / colspan / rowspan / lang / dir …      // :32-44
disabled / readonly / required / autofocus / multiple / selected / isChecked …      // :45-58
ariaExpanded / ariaSelected / ariaPressed / ariaChecked / ariaDisabled / ariaAtomic // :82-90（值自动 ToLower）
dataId / dataUrl / dataIndex / dataToggle / dataTarget / dataSrc                    // :96-101
```

数值型属性内部已 `string v`（`:36`），`aria*` 的布尔形态已小写化（`:82`）—— 直接用 `string true` 会得到 `"True"`，这是它存在的理由。

### 8.5.3 `Modifiers`（`Modifiers.fs:15`，`[<AutoOpen>]`）

对**已构造节点**做不可变改写，返回新节点：

```fsharp
withClass / withStyle / withAttr / withId / withClasses / withoutClass / toggleClass  // :19-58
withAttrs / wrapIn / wrapInDiv / prependChild / appendChild / withChildren / mapChildren // :62-92
showIf / hideIf / each / eachI / renderIf / renderOpt / joinWith                        // :98-113
divC spanC pC sectionC articleC navC … aC / imgC / videoC / iframeC                    // :117-153
divId … / divCI … / emptyState / whenClass / unlessClass                                // :156-185
t / r / e / ve / ec / et / ect / f / cnd / cnd_else / rep                             // :193-239
wrap_in / wrap_in_c / with_class / with_attr / validate_cond / guard_*                // :294-346（snake_case 兼容层）
```

`showIf`/`hideIf` 只是 `Conditional` 的语法糖（`:98-99`）。

### 8.5.4 `Components`（`Components.fs:15`，`[<AutoOpen>]`）

成品级组件，返回值仍是 `HtmlNode`：`codeBlock`（`:18`）、`codeBlockNumbered`（`:24`）、`navBar`（`:51`）、`pagination`（`:65`）、`tagList`（`:87`）、`postMeta`（`:94`）、`tableFrom`（`:104`）、`accordion`（`:129`）、`tabs`（`:138`）、`modal`（`:149`）、`breadcrumb`（`:159`）、`avatar`（`:203`）、`comment`（`:210`，走 `Escape.escapeComment`）、`hero`（`:229`）。

⚠️ 这一整套（含 `Attributes`/`Modifiers`）在主链路**没有调用点**：发布出来的 `.zest.fsx` 用的是第 9 章的字符串 DSL，引擎内部也不需要这些组件。它们的价值是「库可用」，不是「构建在用」。

---

## 8.6 `Authoring`：`raw` / `md` / `djot` / `zess` / `js` 的唯一实现

`Authoring` 是内容助手的单一实现：`raw`、`md`/`markdown`、`djot`、`zess`/`styleBlock`、`js`/`javascript` 在**三个表面**（字符串 DSL、`HtmlNode` 助手、`page { }` CE）都出现，全部委托到这里，以保证「一套 dedent 规则、一条 Markdown 管线、一条 Djot 管线、一次 Zess 编译、一个脚本转义」。

```fsharp
Authoring.dedent (text: string) : string            // :27
Authoring.raw (html: string) : HtmlNode             // :50
Authoring.md (markdownText: string) : HtmlNode      // Markdown → HTML（dedent）
Authoring.djot (djotText: string) : HtmlNode        // Djot → HTML（dedent）
Authoring.zess (zessSource: string) : HtmlNode      // Zess → <style>（dedent）
Authoring.markdown / styleBlock                     // md / zess 的兼容别名
Authoring.js (code: string) : HtmlNode              // <script> + jsSafe（dedent）
Authoring.javascript / jsModule                     // 别名 / ES module
Authoring.stylesheet (href: string) : HtmlNode      // .zess 自动改写为 .css
```

`dedent` 的规则（`:27-44`）：按非空行的**最小缩进**裁掉公共前缀；全空输入 `Trim()`；`minIndent = 0` 时原样返回。它只处理「三引号字符串嵌在缩进 F# 代码里」这一种情况，不做 tab/空格混排归一化。

`stylesheet`（`:86-91`）顺手把 `x.zess` 改写成 `x.css` —— 与资产管线的 `.zess → .css` 规则一致（第 6 章）。

---

## 8.7 `Markdown` 与 `Djot`：两个标记渲染入口

```fsharp
Markdown.toHtml (markdown: string) : string   // :50
```

- **单例管线**（`:29-32`）：`MarkdownPipelineBuilder().UseAdvancedExtensions().Build()`，Markdig 管线不可变、可跨线程共享。
- **URL 消毒**（`:37-47`）：`href/action/formaction` 命中 `javascript|vbscript|data|file|blob:` → 改写为 `#`；`src` 命中 `javascript|vbscript|file:` → 改写为 `""`。Markdig 原样输出作者 URL，所以这一层不可省。
- 空/`null` 输入返回 `""`（`:51`）。

Markdown 调用点（都在主链路上）：

| 调用点 | 用途 |
| --- | --- |
| `BuildRunner` | `ZetaHost.setMarkdownRenderer Markdown.toHtml` —— Zeta 的 `{% markdown %}` 标签 |
| `PageEvaluator` | `.md` 页面正文转 HTML |
| `PageStore` | `includePartial` 对 Markdown 片段的转换 |
| `FinalizeScript` | 注入 `_finalize.fsx` 的 `md` 助手 |

Djot 由独立的 `Zest.Djot` 包渲染，接缝在 `Rendering/Djot.fs`：`Djot.toHtml` 被 `PageEvaluator`（`.djot` 页面）、`PageStore`（片段）和 `Authoring.djot`（`.zest.fsx` 内联）调用。它不做 Markdown 的 URL 消毒——Djot 的原始 HTML 必须显式标注 `=html`，这是格式本身的安全边界。

---

## 8.8 `Formatting`：美化与压缩（**不是构建阶段**）

```fsharp
Formatting.minify (options: HtmlFormatOptions) (html: string) : string    // :195
Formatting.minifyDefault / minifySafe / minifyAggressive                  // :222 / :226 / :230
Formatting.format (options) / formatDefault / formatWithIndent            // :235 / :428 / :432
Formatting.optimize (options)                                            // :437
Formatting.minifyCss / formatCss / minifyJs / formatJs                   // :449 / :514 / :613 / :673
Formatting.minifyAsset (content: string) : string                        // :788（启发式：像 JS 就 minifyJs，否则 minifyCss）
```

选项与三档预设：

| 预设 | 行号 | 关键开关 |
| --- | --- | --- |
| `HtmlFormatOptions.Default` | `:53` | `CompressionLevel = Extreme`、删注释、折叠空白、去属性引号、去空属性、折叠布尔属性 |
| `HtmlFormatOptions.Safe` | `:67` | `CompressionLevel = Safe`、**保留**注释与全部空白（`RemoveComments/CollapseWhitespace/RemoveAttributeQuotes/RemoveEmptyAttributes = false`） |
| `HtmlFormatOptions.Aggressive` | `:76` | `CompressionLevel = Aggressive`，其余同 `Default` |

`minify` 的执行顺序（`:195-219`）严格按选项叠加：去注释 → 按等级处理空白（`Safe` 只删标签间空白；`Aggressive` 折叠文本空白；`Extreme` 再加 `trimTextNodes`）→ 去属性引号 → 去空属性 → 折叠布尔属性 → 去可选闭合标签 → `Trim()`。

`format`（`:235`）是逐个 token 重建 HTML 的**词法级**美化：`pre`/`script`/`style`/`textarea` 内的内容不重排（`:239-242`），内联元素（`inlineTags`，`:92-96`）不增加缩进层级。

**重要**：`BuildRunner` **不调用** `Formatting`。这些能力只通过 `FinalizeScript.fs:232-237` 注入 `_finalize.fsx`，由站点自己决定是否 `rewriteFiles`（第 3 章「README 与实现对账」已记录）。

---

## 8.9 `page { }` 计算表达式

`PageBuilder` 由前导代码以 `let page = Zest.Compiler.Rendering.PageBuilder()` 暴露给站点脚本（`FsiRunner.fs:114`，布局前导代码同款 `:280`）。**刻意不用 `open Zest.Compiler.Rendering`**——该命名空间带 `[<AutoOpen>]` 的 `Elements`/`Attributes` 会遮蔽 `Zest.Markup.Dsl` 的同名助手，只用一个值绑定就能既拿到 CE 又不破坏字符串 DSL。

CE 里隐式 yield 的字符串按 HTML 原样输出（`PageBuilder.fs:26-28`），所以字符串 DSL 的结果可以直接放进去：

```fsharp
let body = sectionC "hero" [ h1 [ text "Hello" ] ]
printfn "%s" (page { body }).Content
```

`PageBuilder`（`PageBuilder.fs:12`）把 `ContentPage` 当状态，`Run`（`:66`）在最后调用 `HtmlWriter.render` 把 `ContentNodes` 渲染进 `Content`：

```fsharp
member _.Run(state: ContentPage) = { state with Content = state.ContentNodes |> HtmlWriter.render }
```

CE 核心方法：`Yield`（`HtmlNode` / `HtmlNode list` / `string`，`:15-28`）、`Combine`（`:30`）、`Delay`（`:34`）、`Zero`（`:37`）、`For`（`:40`）、`TryWith`（`:48`）、`TryFinally`（`:54`）、`Using`（`:59`）。

`PageBuilder` 上有 37 个 `[<CustomOperation>]`（行号即特性所在行），`MatchBuilder` 另有 1 个（`when'`，`:303`），文件内合计 38 个：

| 分组 | 操作符 |
| --- | --- |
| 元数据 | `layout`(69) `title`(71) `permalink`(73) `slug`(75) `tags`(77) `tag`(79) `date`(81) `description`(83) `data`(89) `author`(151) `category`(159) `thumbnail`(167) `redirect_from`(175) |
| 内容 | `content`(97) `append`(102) `prepend`(107) `if_content`(112) `match_content`(119) `choose_content`(206) `raw`(251) `raw_html`(256) |
| 生成 | `for_each`(127) `for_pages`(214) `for_range`(222) `repeat`(230) `spaced`(238) `data_from`(133) `output`(141) `source`(146) |
| 条件 | `when'`(190) `unless`(198) |
| 内联内容 | `css`(262) `js`(269) `javascript`(274) `jsModule`(278) `md`(285) `markdown`(290) |

另有 `MatchBuilder<'T>`（`:301`，操作符 `when'` 在 `:303`）。

---

## 8.10 注意事项

1. **不要 `open Zest.Compiler.Rendering` 与 `open Zest.Markup` 同时生效**：`text`（`HtmlNode` vs `string`）、`raw`、`divC`、`aC`、`img`、`br`（值 vs `br ()`）、`title`/`title'` 全部撞名。页面脚本只 `open Zest.Markup`；`Zest.Markup` 内部要用渲染层时必须写全名（如 `Values.fs:176` 的 `Zest.Compiler.Rendering.HtmlWriter.renderNode`）。
2. **两处 `voidTags` 必须同步**：`HtmlWriter.fs:15` 与 `Zest.Markup/Dsl.fs:43`。两份表不一致时，同一标签在节点树层与字符串层会得到不同闭合策略；更危险的是**把非 void 标签误加进 `Dsl.voidTags`** —— `voidElem` 会输出 `<script ... />`，解析器随后吞掉所有后续节点（`Dsl.fs:48-51` 的注释正是为此才让表外标签退化成 `elem`）。
3. **`Raw` 只给 DSL 自产内容**：给用户输入套 `Raw` 等于放弃 `Escape`。需要裸 HTML 时用 `Authoring.raw` 并确保来源可信。
4. **空属性值的含义被重载**：`("checked", "")` 表示布尔属性（输出 `checked`），而不是 `checked=""`。想输出空值属性必须写 `("data-x", "")`→ 也会变裸名，需要显式 `="`+`"` 时只能走 `Raw`。
5. **`Conditional` 是急切的**：构造时求值。想在渲染阶段再判断条件，只能用 `Fragment` + 提前过滤。
6. **`Elements.style` 与 `Authoring.styleBlock` 不同**：前者接收**已编译 CSS** 并对 `</style` 消毒；后者接收 **Zess 源码** 并现场编译。传错会得到编译错误（由 Zess 抛）或未消毒的 CSS。
7. **`Formatting` 不在构建里跑**：默认输出是未压缩、未美化的。想压缩必须在 `_finalize.fsx` 里显式 `rewriteFiles`；`minifySafe` 保留空白，`minifyDefault` 是 `Extreme`（去属性引号等），对 `<pre>` 内容敏感的场景要自行验证。
8. **`Markdown.toHtml` 会改写危险 URL**：作者写了 `[x](javascript:alert(1))` 会变成 `href="#"`。排查「链接失效」时先确认不是消毒规则命中。
9. **`PageBuilder` 是唯一挂在脚本上的渲染层模块**：`page { }` 已可用，但它把字符串按 `Raw` 处理，别把不可信输入直接 yield 进去；分片仍走 `PageStore.includePartial`（`Execution/PageStore.fs`），分页仍由 `PaginationGenerator` 负责。
