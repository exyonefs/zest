+++
title = "第 10 章 写作指南：页面、布局、分页与 hook"
+++

# 第 10 章 写作指南：页面、布局、分页与 hook

**写给**：内容作者、主题作者，以及维护 Starter 的人。
**代码**：以 `src/Zest.Cli/Starter/**` 的真实文件为范例；行为定义在第 3/4/7/9 章。
**怎么用**：本章每个示例都是 `zest init` 复制出来的原始文件，没有改写。想抄直接抄。

---

## 10.1 一个站点的骨架

`zest init` 把 `Zest.Cli/Starter/` 里的文件逐个复制出来（`Zest.Cli.csproj` 用 `EmbeddedResource`/`None` 声明，见第 12 章）。骨架如下：

| 路径 | 角色 | 是否发布 |
| --- | --- | --- |
| `_config.toml` | 站点配置，`[site]` / `[pagination]` | 否 |
| `content/**` | 内容源：`.md` / `.djot` / `.zeta` / `.zest.fsx` | 否 |
| `_layouts/*.zeta` | 页面框架，可 `extends` 另一个布局 | 否 |
| `_includes/*.zeta` | 叶子组件，被布局或页面 `include` | 否 |
| `_data/**`（可选） | 全局数据，`GlobalData.loadGlobalData` 读入 | 否 |
| `assets/**` | 原样复制；`.zess` 编译成 `.css` | 是（`_site/assets/`） |
| `_prebuild.fsx` | 构建前 hook，**只认根目录同名文件** | 否 |
| `_finalize.fsx` | 构建后 hook，**只认根目录同名文件** | 否 |

Starter 里有 8 篇文章：5 篇 Markdown，3 篇 Djot（`writing-in-djot`、`welcome-to-zest` 和 `2026-12-12-djot-syntax`）。

`content/` 这个名字可以改（`ContentDir` 留空表示自动：有 `content/` 就用，没有就用项目根，`SiteConfig.fs:82-84`）。

Starter 的产物（含 2026-12-12 那篇 Djot 语法文章）：

```
index.html                 首页，每页 5 篇
page/2/index.html          第二页
about/index.html
archive/index.html
tags/index.html            标签索引 + 每个标签一页
categories/index.html
404.html
assets/css/style.css
feed.xml / atom.xml / sitemap.xml / robots.txt
posts/<slug>/index.html
```

---

## 10.2 选哪种页面格式

四种源文件，判定规则在 `Execution/FsiRunner.fs`（第 7 章）：

| 格式 | 何时用 | 正文处理 |
| --- | --- | --- |
| `.md` | 文章、说明页 —— 90% 的页面 | Markdig → HTML |
| `.djot` | 需要 Djot 语法（属性、脚注、span、div）的文章 | Zest.Djot → HTML |
| `.zeta` | 需要模板逻辑（循环/条件/include）但不想写 F# | Zeta 引擎渲染 |
| `.zest.fsx` | 需要真数据运算（分组、排序、拼 XML） | FSI 求值，stdout 即正文 |

`.zest.fsx` 的判定：文件名以 `.zest.fsx` 结尾就算；`.fsx`/`.md`/`.djot` 一律不算；其余文件看**首个非注释、非 `#r`/`#load` 行**是否以 `render`/`page`/`let `/`open `/`div`/`h1`… 开头（`:229-239`）。

---

## 10.3 front matter：`+++` 与 `// @`

Markdown / Djot / Zeta 页面用 **TOML front matter**，分隔符是 `+++`，不是 `---`：

```toml
+++
title = "Welcome to Zest"
layout = "post"
date = 2026-08-02
description = "What this template is: …"
tags = ["zest", "writing"]
categories = ["writing"]
+++
```
（`content/posts/2026-08-02-welcome-to-zest.djot:1-8`）

F# 页面用 `// @key value` 注解，写在文件顶部：

```fsharp
// @paginate 5
// @layout default
```
（`content/index.zest.fsx:1-2`）

Starter 用到的键：

| 键 | 作用 | 出处 |
| --- | --- | --- |
| `title` | `<title>`、列表项标题、feed 标题 | `default.zeta:13` |
| `layout` | 指定 `_layouts/` 里的文件（不含扩展名） | `default.zeta:8` |
| `date` | **字符串** `yyyy-MM-dd`；决定排序、归档分组、feed 条目 | `post.zeta:13-15` |
| `description` | 摘要，用于列表/feed/OG | `shell.zeta:23` |
| `tags` / `categories` | 数组；taxonomy 生成器据此产页 | `post.zeta:21-32` |
| `permalink` | 固定 URL（`/404.html`、`/feed.xml` 等） | `content/404.md:5` |
| `paginate` | 仅 F# 注解：本页交给分页器，值是窗口大小 | `index.zest.fsx:1` |

完整的键表与优先级（front matter > `// @` > 文件名 > 默认）见第 4 章。**`date` 不是 TOML 日期类型**，是裸字面量，模板里直接当字符串用（`<time datetime="{{ page.date }}">`）。

---

## 10.4 布局：三层结构

Starter 的分层约定写在 `_layouts/shell.zeta:1-10` 的注释里，代码也照着做：

```
_includes/   叶子组件，绝不引用布局
_layouts/    页面框架，可以 include 组件、可以 extends 另一个布局
content/     页面，只决定"选哪个布局"和自己那部分 body
```

引用链（`shell.zeta` ← `default.zeta` / `post.zeta`）：

```zeta
{# default.zeta:8 #}
{% extends "shell" %}

{% block content %}
<article class="entry">
  <h1 class="entry__title">{{ page.title | default(site.title) }}</h1>
  <div class="entry__body">{{ content | safe }}</div>
</article>
{% endblock %}
```

- `extends` / `include` 写**文件名，不带扩展名**（`{% include "header.zeta" %}` 也行，见 `shell.zeta:43`）。
- `{{ content | safe }}` 不能省：`content` 已经是渲染好的 HTML，少了 `safe` 会被转义成字面量。
- `default` 是**默认布局名**：没写 `layout` 的页面，以及 taxonomy/分页生成的页面，都走 `_layouts/default.zeta`（`default.zeta:4-7`，`SiteConfig.DefaultLayout`）。
- `{% block content %}` 只能被子布局覆盖一次；`shell` 里写的是默认实现 `{{ content | safe }}`（`shell.zeta:46`）。

`_includes/pager.zeta` 是个好例子：分片只管一件事，逻辑不超过条件分支。

```zeta
<nav class="pager" aria-label="Pagination">
  {% if pagination.prevUrl %}
  <a class="pager__step" href="{{ pagination.prevUrl }}">Newer</a>
  {% else %}
  <span class="pager__step pager__step--disabled">Newer</span>
  {% endif %}
  <span class="pager__status">Page {{ pagination.currentPage }} of {{ pagination.totalPages }}</span>
  …
</nav>
```

---

## 10.5 用 F# 写列表页：`index.zest.fsx`

Starter 首页是本章信息量最大的样例（`content/index.zest.fsx`，55 行，下面略去注释）：

```fsharp
// @paginate 5
// @layout default

open Zest.Markup

let items =
    pagination.items
    |> Array.map (fun post ->
        let children =
            [ timeClass "post-list__date" post.date [ text post.date ]
              h2Class "post-list__title" [ aHref post.url post.title ] ]
            @ (if post.description = "" then
                   []
               else
                   [ pClass "post-list__excerpt" [ text post.description ] ])

        liClass "post-list__item" [ fragmentLines children ])
    |> String.concat "\n"

let pagerStep (label: string) (url: string) =
    if url = "" then
        spanClass "pager__step pager__step--disabled" [ text label ]
    else
        aClass "pager__step" url [ text label ]

let pager =
    elem "nav" [ attr "class" "pager"; attr "aria-label" "Pagination" ]
        [ fragmentLines
              [ pagerStep "Newer" pagination.prevUrl
                spanClass "pager__status"
                    [ text (sprintf "Page %d of %d" pagination.currentPage pagination.totalPages) ]
                pagerStep "Older" pagination.nextUrl ] ]

let body =
    [ pClass "intro" [ text (siteData "site.description") ]
      olClass "post-list" [ items ]
      pager ]
    |> fragmentLines

printfn "%s" body
```

同一份列表在 `_includes/post-list.zeta` 里还有一个 Zeta 版本，类名一致，渲染结果也一致（`index.zest.fsx:13-15` 的注释）。用哪一份，取决于你要不要条件聚合逻辑。

有四件事值得记住：

1. **`pagination` 是引擎注入的绑定**（`Build/PaginationGenerator.fs:87-93`），字段有 `currentPage` / `totalPages` / `totalItems` / `perPage` / `prevUrl` / `nextUrl` / `items`。`items` 是页对象数组，元素带 `url`/`title`/`date`/`description`/`tags`/`slug`/`author`/`category`。
2. **`// @paginate 5` 的值优先**，缺省时才用 `[pagination] per_page`（`[pagination] per_page = 5`，`_config.toml:15-16`）。两处都改，才算真把每页条数改掉。
3. **`siteData "site.description"`** 是 `Collections.siteData`（第 9 章），读的是扁平化的 `site.*` 键，**不是** `Context.get().SiteData.["description"]`。
4. **`printfn "%s"` 和 `render [...]` 都行**，`render` 不过是 `printf "%s"`（`Dsl.fs:396`）。但一个文件里 `printfn` 只能有一次充当「最终输出」，写多了会把几段内容拼进同一页。

`archive.zest.fsx` 说明了为什么这一页非 F# 不可：按年分组（`Array.groupBy (fun p -> p.date.Substring(0, 4))`，`:17`）。Zeta 没有 group-by，文件注释 `:9` 就写着这句。

---

## 10.6 生成固定 URL 的文件：feeds / sitemap / robots

套路是固定的，三个文件一个模式（`feed.zest.fsx`、`atom.zest.fsx`、`sitemap.zest.fsx`）：

```fsharp
// @permalink /sitemap.xml
// @layout none
// @title Sitemap

open Zest.Markup

let data = Context.get().SiteData
let opt k = if data.ContainsKey(k) then data.[k].ToString() else ""
let siteUrl = let u = opt "site.base_url" in if u <> "" then u else "https://example.com"

let home: Feeds.SitemapItem[] =
    [| { url = "/"; date = ""; priority = 1.0 } |]

let contentPages =
    sitePages ()
    |> Array.filter (fun p ->
        p.url <> "/404.html"
        && p.url <> "/feed.xml"
        && p.url <> "/atom.xml"
        && p.url <> "/sitemap.xml"
        && p.url <> "/robots.txt")
    |> Array.map (fun p ->
        let priority =
            if p.url = "/about/" || p.url = "/archive/" then 0.8
            else 0.6
        { url = p.url; date = p.date; priority = priority } : Feeds.SitemapItem)

printfn "%s" (Feeds.sitemapXml siteUrl (Array.append home contentPages))
```
（`content/sitemap.zest.fsx:1-36`，删去了注释）

要点有四条：

- **`// @layout none`**：机器可读文件不能被 HTML 框架包住。
- **`// @permalink`** 决定输出路径，得和内容自洽：`feed.zest.fsx:25-26` 的注释明确要求 `Feeds.rssXml` 的第一个参数与 `@permalink` 一致，那是 RSS 的自引用链接。
- **`site.base_url`** 来自 `[site] url`，末尾 `/` 已被裁掉（`ConfigLoader.cs:108`），所以拼 `/feed.xml` 不会出现 `//`。
- 首页由分页器渲染，**不在 `sitePages()` 里**，所以 `sitemap.zest.fsx:16-17` 手工补了一条 `{ url = "/"; … }`。

---

## 10.7 两个 hook 脚本

### `_prebuild.fsx`：渲染之前，能改数据

```fsharp
// Expose the build year to templates as {{ site.buildYear }}
addGlobal "buildYear" (System.DateTime.UtcNow.Year)
```
（`_prebuild.fsx:15`）

注释里列了可用助手：`addGlobal`、`addGlobalFunction`、`addFilter`、`loadJson`、`loadToml`、`loadEnv`、`consoleLog`、`exec`（`:10-11`）。典型用法（`:19-31`）：

```fsharp
addGlobal "authors" (loadJson "_data/authors.json")
addFilter "shout" "upper"                                   // {{ title | shout }}
match (exec "git" [ "rev-parse"; "--short"; "HEAD" ]).code with
| 0 -> addGlobal "commit" ((exec "git" [ "rev-parse"; "--short"; "HEAD" ]).stdout.Trim())
| _ -> consoleLog "not a git checkout"
```

`addFilter` 只收**规格字符串**（`upper`、`trim | truncate(20)`），因为过滤器规格要跨进程交给 FSI（第 5 章、第 7 章）。

### `_finalize.fsx`：全部写完之后，只能动产物

```fsharp
rewriteFiles ".html" formatHtml
```
（`_finalize.fsx:26`）

这是 Starter 唯一启用的后处理。文件头注释（`:7-25`）给了三条硬约束：

- 它**不能**回灌模板值，那是 `_prebuild` 的事；
- 只能写输出目录（`writeFile` 被限制在 `_site/` 内）；
- `rewriteFiles` 会遍历整个输出目录，只重写内容真的变了的文件。所以未变更的重建不会破坏时间戳，也不会打断增量缓存。

可用助手：`formatHtml` `minifyHtml` `formatCss` `minifyCss` `formatJs` `minifyJs` `md` `imageDefaults` `processImages` `rewriteFiles` `writeFile` `readFile` `exists` `listFiles` `sizeOf` `toJson` `setFailOnError`（`:12-14`，实现见第 7 章 `FinalizeScript.fs`）。此外还有 `pages`（含 `route`/`output`）和 `build`（`page_count`/`output_bytes`）两个绑定（`:36-46`）。

---

## 10.8 样式：`assets/css/style.zess`

Starter 的样式不再是一份巨型文件，而是按 Zess 2 的“模块 / 片段 / 打包入口”拆分：

```text
Starter/assets/css/
├── style.zess        入口：组装片段、声明层顺序、页面级覆盖
├── _tokens.zess      token 定义 + :root 自定义属性
├── _mixins.zess      共享混入（surface、focus-ring）
├── _base.zess        重置与基础排版
├── _layout.zess      页面骨架、页眉、页脚
└── _components.zess  条目、列表、分页、标签与归档组件
```

入口只做四件事：

```zess
@use "./_tokens.zess" as t;

@bundle "./_tokens.zess" into layer(tokens);
@bundle "./_base.zess" into layer(base);
@bundle "./_layout.zess" into layer(layout);
@bundle "./_components.zess" into layer(components);

@layer overrides { /* 响应式、打印、减少动态 */ }
```

- `@use` 只拿定义，片段自己的 CSS 不会跟着导入；
- `@bundle` 才决定输出顺序和 cascade layer，产物开头自动生成 `@layer tokens, base, layout, components;`；
- 片段内通过 `$t.color-*` 等命名空间读取 token，或使用 `:root` 暴露的 CSS 自定义属性做运行时主题；
- 公共声明放入 `_mixins.zess`，`blockquote` 与焦点环复用混入，避免复制片段；
- `_` 开头文件不会单独变成 CSS，只有主入口产出一份 `style.css`；布局继续在 `/assets/css/style.css` 引用它。

写样式时的约定：

1. 新 token 进 `_tokens.zess`，同时决定是编译期值、运行时变量，还是两者都要；
2. 可复用声明进混入；只在多个组件出现才提取，避免为抽象而抽象；
3. 新组件片段用 `_components.zess` 或独立 `_name.zess`，再由 `style.zess` 用 `@bundle` 排进层；
4. 响应式/打印覆盖留在入口的 `@layer overrides`，不要散落到基础片段里；
5. 不要手改 `_site/` 下的 CSS；压缩由 Pipeline 在 `_finalize.fsx` 里处理，Zess 只生成展开的 CSS。

## 10.9 常用任务配方

| 任务 | 做法 | 涉及位置 |
| --- | --- | --- |
| 发一篇新文章 | 在 `content/posts/` 新建 `YYYY-MM-DD-slug.md` 或 `.djot`，写 `+++` front matter（`title`/`date`/`tags`） | `welcome-to-zest.djot:1-8` |
| 改首页每页条数 | 改 `// @paginate 5` **和** `[pagination] per_page` | `index.zest.fsx:1`、`_config.toml:16` |
| 换首页布局 | 改 `// @layout <name>`，文件放 `_layouts/<name>.zeta` | `default.zeta:8` |
| 加一个公共组件 | 新增 `_includes/xxx.zeta`，在布局里 `{% include "xxx.zeta" %}` | `shell.zeta:43` |
| 要一个没有 HTML 外壳的文件 | `// @layout none` + `// @permalink /x.xml` | `sitemap.zest.fsx:1-2` |
| 页面输出想要绝对 URL | 用 `site.base_url`（已去尾斜杠）拼接 | `shell.zeta:24`、`sitemap.zest.fsx:10` |
| 格式化/压缩 HTML | 在 `_finalize.fsx` 里 `rewriteFiles ".html" formatHtml` 或 `minifyHtml` | `_finalize.fsx:26,32` |
| 构建时失败在死链上 | 在 `_finalize.fsx` 里遍历 `pages` + `readFile`/`exists`，最后 `setFailOnError` | `_finalize.fsx:34-42` |
| 暴露构建年份/提交号给模板 | `_prebuild.fsx` 的 `addGlobal` + `{{ site.buildYear }}` | `_prebuild.fsx:15,27-31` |
| 加自定义模板过滤器 | `addFilter "name" "spec"`，用 `{{ x \| name }}` | `_prebuild.fsx:25` |

---

## 10.10 注意事项

1. **front matter 是 `+++` 不是 `---`**。写 `---` 会被当正文渲染，第 4 章的解析器只认 `+++`。
2. **`date` 是字符串**，格式 `yyyy-MM-dd`。`content/posts/` 的文件名也带日期，但排序和显示用的是 front matter 里的 `date`（`archive.zest.fsx:17` 直接 `Substring(0,4)`）。
3. **`// @layout none` 必须显式写**：漏了就会掉进 `default` 布局，XML/JSON 文件前面凭空多出一整段 `<html>`。
4. **机器可读文件的 `@permalink` 必须和文件内的自引用一致**（feed 的 self link），否则订阅器拿到的地址是错的。
5. **分页窗口大小有两处**：注解优先，配置给缺省值。只改一处，就会发现「有些页没变」。
6. **`sitePages()` 不含分页器生成的窗口**（`sitemap.zest.fsx:12-15`），也不含 taxonomy 生成页；要就手工补。
7. **hook 脚本只认根目录的固定文件名**（`_prebuild.fsx`/`_finalize.fsx`），放子目录既不会被发现，也不会被发布。
8. **`_finalize.fsx` 能碰的只有产物**：想改模板数据，回 `_prebuild.fsx`。
9. **`rewriteFiles` 是全覆盖的**：输出目录里后来新增的文件它也处理。所以别在 `_finalize.fsx` 之后手动改 `_site/`，下次构建一样会被覆盖。
10. **布局里的 `content` 必须 `| safe`**，否则整页 HTML 会变成转义后的文本。
