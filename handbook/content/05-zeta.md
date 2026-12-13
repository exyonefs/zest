+++
title = "第 5 章 Zeta 模板引擎"
+++

# 第 5 章 Zeta 模板引擎

**写给**：主题作者，以及要改模板语法的维护者。
**代码**：`src/Zest.Zeta/**`（9 个文件，独立 NuGet 包）；Zest 这边的布局/包含目录适配在 `src/Zest.Compiler/Templating/ZetaHost.fs`。
**先说结论**：Zest 只有**一个**模板语言，没有 Nunjucks 或 Liquid 的备选。`Nunjucks` 只是扩展名 `.njk` 的别名常量。

---

## 5.1 公开 API

### 引擎实例

```fsharp
type Engine()                                             // Zest.Zeta/Engine.fs:23
member _.Render(templateText: string) (variables: IDictionary<string, obj>)
    : Result<string, ZetaError>                           // :50
member this.RenderFile(filePath: string) (variables: ...) : Result<string, ZetaError>   // :86
member _.RegisterFilter(name: string) (fn: ZetaFilter)    // :102
member _.SetLoadFile(fn: string -> Result<string,string>) // :36
member _.SetMarkdownRenderer(fn: string -> string)        // :42
member _.ClearCache()                                     // :106
```

### 构建期使用的宿主

```fsharp
module ZetaHost                                         // src/Zest.Compiler/Templating/ZetaHost.fs
let instance : Engine                                     // :94  进程级单例
let addSearchDir (dir: string) : unit                     // :37
let clearSearchDirs () : unit                             // :45
let setMarkdownRenderer (fn: string -> string) : unit     // :100
let render (templateText: string) (variables: ...) : Result<string, ZetaError>   // :103
let clearCaches () : unit                                 // :107
let buildContext (pairs: (string * obj) seq) : IDictionary<string,obj>          // :115
```

`buildContext` 是**扁平键转嵌套字典**的唯一入口：`"site.title"` 变成 `{site:{title:...}}`，`"content"` 保持原样。`PagePipeline` 与 `LayoutChain` 组装上下文，最后都经过它。

### 线程模型

`Engine` 里不可变的是 `Tokenizer` 和 `Renderer`；可变槽只有 `loadFileFn`、`markdownFn`、`templateCache`，三者在构建 setup 阶段各写一次（文件头注释 `Engine.fs:12-15`）。所以 `Render` 可以被并行的页面 worker 调用。

> 有一个例外：`Evaluator.customFilters` 是**模块级可变字典**（`Engine.RegisterFilter` 直接写它，`Engine.fs:103`）。过滤器必须在并行渲染开始前注册完；运行期再新增就不是线程安全的了。

---

## 5.2 渲染管线

```
模板文本
  └─ Tokenizer.tokenize            → Token list（带 TokenRange 零拷贝窗口）
       └─ Renderer.renderTokens    → 逐 token 分派
            ├─ TextToken           → 原样输出
            ├─ VarToken            → evalExpr → 自动转义 → 输出
            └─ TagToken            → 标签分派（块级标签用 findMatchingEnd 定位闭合）
  └─ Result<string, ZetaError>
```

三处实现细节值得知道：

- **零拷贝窗口**：块标签的 body 用 `TokenRange{Source;Start;Count}` 表示（`Renderer.fs:166-169`），且是 `lazy` 的。`if/for/set/macro/break` 这类不消费 body 的标签，不会白渲染一遍。
- **`RenderEnv`**（`Renderer.fs:30-45`）携带 `Variables`、`LoadTemplate`、`ChildBlocks`、`BlockStack`、`Macros`、`Blocks`、`RenderMarkdown`、`LastLine`（错误行号）、`ControlFlow`（break/continue）。
- **错误行号**：`Engine.Render` 用 `lastLine` ref 记最后一次求值的行，异常被包成 `ZetaError.RuntimeError(msg, line)`（`Engine.fs:51/77-78`）。

---

## 5.3 语法参考（以 `Renderer.fs` 分派表为准）

### 插值与注释

```zeta
{{ page.title }}            自动 HTML 转义（字符串）
{{ page.content | safe }}   跳过转义
{# 单行注释 #}
```

转义规则（`Renderer.fs:144-149`）：`SafeString` 原样输出；`string` 走 `HtmlEncode`；`null` 输出空串；其它类型 `toStr` 之后**不转义**。因此 `{{ 123 }}` 是安全的，`{{ someObject }}` 的内容不经过转义处理。

### 条件

```zeta
{% if page.draft %}
  ...
{% elif page.tags.length > 3 %}
  ...
{% else %}
  ...
{% endif %}
```

- `elif` 和 `elseif` 都认（`Renderer.fs:547`）。
- 分支切分由 `splitIfBranches` 完成，嵌套 `if/for` 里的 `elif/else` 不会被外层误切（`:531-534`）。

### 循环

```zeta
{% for post in pages %}
  {{ loop.index }}/{{ loop.length }} {{ post.title }}
{% else %}
  没有文章
{% endfor %}

{% for key, value in params %}   {# 字典解构 #}
  {{ key }} = {{ value }}
{% endfor %}
```

`loop` 字段（`Renderer.fs:240-247`）：

| 字段 | 说明 | 对流式 IEnumerable 可用 |
| --- | --- | --- |
| `index` / `index0` | 1-based / 0-based 序号 | ✅ |
| `first` | 是否首个 | ✅ |
| `last` | 是否末个 | ❌（不缓冲即不知末尾） |
| `length` | 总数 | ❌ |
| `revindex` / `revindex0` | 倒数序号 | ❌ |
| `depth` / `depth0` | 嵌套层数 | ✅ |
| `previtem` / `nextitem` | 前后元素 | ❌ |

> `IList`（数组、`List<T>`）走带索引的分支，上表字段全可用；纯 `IEnumerable` 走单遍流式分支（`Renderer.fs:250-300`）。**给模板传数组，别传懒序列**，否则 `loop.last` 之类的判断会悄悄失效。

### 继承与块

```zeta
{# _layouts/base.zeta #}
<html>{% block content %}默认内容{% endblock %}</html>

{# 子布局 #}
{% extends "base" %}
{% block content %}覆盖内容{% endblock %}
```

- `extends` 先加载父模板，父模板渲染时用 `ChildBlocks` 覆盖同名块（`Renderer.fs:306-351`）。
- `{% block %}` 的自引用（`{{ block.super }}` 语义）由 `BlockStack` 支持；具体字段见 `Renderer.fs` 里 `BlockStack` 的处理。
- 继承深度上限 10（`Engine.fs:57`），超了返回 `Circular include/extends detected`。

### 包含

```zeta
{% include "head" %}
{% include "partials/card.html" %}
```

解析顺序（`ZetaHost.candidatePaths`，`:55-76`）：

1. 先按写死的原样路径找；
2. 没有已知扩展名时，依次追加 `.html` → `.zeta` → `.njk`；
3. 上述规则再对每个已注册的搜索目录（`_layouts`、`_includes`，按注册顺序）重来一遍。

路径检查：`ZetaPaths.resolveWithinRoot`（`Engine.fs:59`）拒绝逃出项目根的路径。

### 变量与作用域

```zeta
{% set title = page.title %}          {# 赋值（没有 assign！） #}
{% with a = 1, b = 2 %}...{% endwith %}   {# 块级作用域 #}
```

- `{% set %}` 写进渲染上下文，**对后续兄弟节点可见**；`{% with %}` 里的 `set` 不会外泄（`Renderer.fs:506-518`）。
- ⚠️ 仓库根 `README.md` 写的是 `{% assign %}`，**实现里没有这个标签**。写 `assign` 会命中「未知标签静默忽略」那条分支（`Renderer.fs:523`），表现是「这一段没输出，也没报错」。

### 宏

```zeta
{% macro card(title, url) %}
  <a href="{{ url }}">{{ title }}</a>
{% endmacro %}
{{ card("首页", "/") }}            {# 或 {% call card("首页","/") %} #}

{% import "macros.zeta" as m %}
{{ m.card("x", "/y") }}
{% from "macros.zeta" import card %}
```

`macro` / `call` / `import` / `from` 都支持（`Renderer.fs:393/417/445/462`），宏嵌套深度由 `MacroDepth` 限制。

### 原样与 Markdown

```zeta
{% raw %}{{ 不被解析 }}{% endraw %}
{% markdown %}
## 这里按 Markdown 渲染
{% endmarkdown %}
```

`{% markdown %}` 用的是 `Engine.SetMarkdownRenderer` 注入的渲染器。构建期注入的是 `Markdown.toHtml`（`BuildRunner.fs:85`），所以站内 Markdown 渲染规则是统一的，包括 URL 消毒。

### 其它

| 标签 | 用途 |
| --- | --- |
| `{% filter name %}...{% endfilter %}` | 对块内容应用过滤器 |
| `{% break %}` / `{% continue %}` | 作用于最近一层 `for`（`ControlFlow` ref） |
| `{# ... #}` | 注释，不输出 |

**未知标签会被静默忽略**（`Renderer.fs:523` 的 `| _ -> ()`，注释写着 "Zeta behavior"）。这是本章最大的坑：标签拼错不报错，只是少一段输出。

---

## 5.4 变量模型

模板能看到哪些变量，由调用点决定；键名则是固定的：

| 键 | 来源 | 可用位置 |
| --- | --- | --- |
| `site.*` | `BuildRunner` 注入的 globalData | 全部 |
| `menu.<name>` | `[menu.<name>]` 配置 | 全部 |
| `params.*` | `[params]` | 全部 |
| `page.*` | `ContentMeta`（`page.title`、`page.tags`、`page.date`…） | 布局/页面 |
| `content` / `page.content` | 内层 HTML | 布局 |
| `pages` | 全部非草稿页的 Zeta 视图 | 布局/索引页 |
| `tags` / `collections` | `PageStore` 的归档视图 | 布局/归档页 |
| `pagination.*` | 分页生成器注入 | 分页页 |
| `locale.<lang>.<key>` | `_locales` | 全部 |
| `<include 文件名>` | `PageStore.setIncludes` | 布局 |
| `loop` | `for` 内建 | 循环体 |

`pages` 里每个元素有哪些字段，由 `PageStore.pageToZetaDict` 决定。注意 `page.tags` 是 **`string[]`** 而不是 list，`page.categories` 是 `List<obj>`。这个不对称是有意保留的，为的是同时配合模板里的 `for` 和 `join`（见 `LayoutChain.fs` 中 `renderNonFsx` 的注释）。

---

## 5.5 过滤器

### 内置（`Zest.Zeta/Evaluation/Evaluator.fs`）

| 类别 | 名字 | 行 |
| --- | --- | --- |
| 字符串 | `capitalize` `lower`/`lowercase` `upper`/`uppercase` `title` `trim` `nl2br` `string`/`str` `striptags` `truncate` `replace` `slugify` `urlencode` | 285-310 |
| 转义 | `safe`（跳过转义）、`escape`/`e` | 301-302 |
| 数字 | `int` `float` `abs` `round` | 338-341 |
| 集合 | `length` `reverse` `first` `last` `join` `sort` `slice` `keys` `values` `sum` `min` `max` | 347-512 |
| 序列化 | `json`/`dump` | 525 |
| 默认值 | `default`/`d` | 531 |
| 日期 | `date` | 541 |

调用形式：`{{ v | name(arg1, arg2) }}`，参数放在 `args: obj[]` 里。

### Zest 自定义（`Execution/ZetaFilters.fs:107-400`）

这些是 Zest 在 Zeta 之上加的语义，由 `ZetaFilters.registerAllFilters`（`:91`）在构建期注册。下面是**完整清单**，行号就是 `RegisterFilter` 调用所在行：

| 过滤器 | 行 | 语义 |
| --- | --- | --- |
| `pages_by_tag` / `by_tag` | 107/108 | 取某标签下的页面 |
| `recent` | 111 | 最近的 N 篇 |
| `by_collection` | 126 | 按 `collection` 字段筛选 |
| `search` | 144 | 简易全文匹配 |
| `where` | 160 | 按字段相等过滤（`where("draft", "false")`） |
| `readingTime` | 186 | 估算阅读分钟 |
| `wordCount` | 192 | 中英混排计数（CJK 按字、西文按词） |
| `year` | 197 | 当前年份（版权行用） |
| `limit` | 201 | 集合切片 |
| `relatedPosts` | 212 | 按共享标签推荐 |
| `groupByYear` | 232 | 按年分组（归档页用） |
| `readableDate` | 257 | 人类可读日期 |
| `dateToRfc3339` | 263 | RFC3339（feed 用） |
| `archiveDate` | 269 | 归档分组日期 |
| `slugify` | 276 | 与路由一致的 slug |
| `stripHtml` | 282 | 去标签、去链接语法 |
| `t` | 298 | i18n：`'nav.home' \| t` 或 `t('zh')`，额外参数支持 `{name}` 插值 |
| `prevPost` / `nextPost` | 315/334 | 同集合内的相邻页 |
| `searchIndex` | 356 | 生成客户端搜索索引 |
| `pjaxScript` | 395 | 输出 PJAX 脚本片段 |

另外，`_prebuild.fsx` 里的 `addFilter name spec` 按**过滤器管线**注册（`:180-183`），spec 是一串已注册过滤器名，按顺序套用。

### 注册自定义过滤器

过滤器类型是 `ZetaFilter = obj -> string list -> obj`（`Zest.Zeta/Syntax/Tokens.fs`）。

**① 脚本侧（站点作者走这条）**：`_prebuild.fsx` 的 `addFilter` 收的是**管线规格字符串**。原因很实际：FSI 子进程里定义的 F# 函数传不回宿主进程。

```fsharp
// _prebuild.fsx —— 注册一个把值大写并加叹号的过滤器
addFilter "shout" "upper"
// 模板里：{{ 'hi' | shout }} → HI
```

规格就是**用 `|` 串起来的过滤器名**，比如 `addFilter "shortTitle" "trim | truncate(20)"`。`ZetaFilters.fs:14` 的注释给的是 `"upper | trim"` 这种形式；解释器是宿主的 `applyPipeline`（`:183`）。

**② 宿主侧（编译器开发者走这条）**：直接注册 F# 函数，能拿到 `args: string list`：

```fsharp
ZetaHost.instance.RegisterFilter "shout" (fun v args ->
    box ((string v).ToUpper() + if List.isEmpty args then "!" else args.Head))
```

---

## 5.6 缓存

| 缓存 | 键 | 失效 |
| --- | --- | --- |
| `Engine.templateCache` | 文件绝对路径 | 对比 `File.GetLastWriteTimeUtc`（`Engine.fs:88-94`） |
| `Tokenizer.tokenCache` | 模板文本 | `Engine.ClearCache()`（`:106-108`） |
| `ZetaHost.searchDirs` | — | `clearSearchDirs()` |

构建期的清理时机有三处：`build` 开始时（`BuildRunner` 阶段 2）、`serve` 每次重建前（`DevServer` 的 `ZetaHost.clearCaches()`）、`--no-incremental` 时（`BuildDriver.forceRefresh`）。

---

## 5.7 错误处理

```fsharp
type ZetaError =
    | RuntimeError of message: string * line: int
    | NotFound of name: string
// ToString(): "[Zeta] <msg> (line N)"  /  "Template not found: <name>"
```

- `Render` 永不抛异常，所有异常都被包成 `RuntimeError`（`Engine.fs:78`）。
- 布局渲染失败时，`LayoutChain.renderNonFsx` **不中断构建**：输出 `<!-- Template error: ... -->` 并写 stderr（`LayoutChain.fs:285-287`）。页面上出现这段注释，就说明模板报错了。
- `NotFound` 只在 `RenderFile` 直接读文件时出现；走 `ZetaHost` 的 `include` 时，拿到的是 `Error "Template not found: ..."` 字符串。

---

## 5.8 注意事项

1. **未知标签静默忽略**。拼错 `{% endfor %}` 这类闭合标签会得到 `Unclosed block tag`；拼错普通标签名则一点提示都没有。
2. **没有 `{% assign %}`**，用 `{% set %}`。
3. **字符串自动转义，非字符串不转义**。拼 HTML 请用 `| safe`，且只在内容可信时用。
4. **`include` 的裸名先查当前目录，再查 `_layouts`/`_includes`**；同名文件存在时，显式路径永远优先。
5. **不要给模板传懒序列**，`loop.last`/`length` 会失效。
6. **过滤器要在并行渲染前注册完**（`Evaluator.customFilters` 是全局可变字典）。
7. **`page.tags` 是数组、`page.categories` 是 List**，写模板时别假设两者一致。
8. **模板缓存键是路径加 mtime**：同一秒内改写文件可能不生效，构建期请依赖 `clearCaches`，别指望 mtime。
