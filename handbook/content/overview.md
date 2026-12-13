+++
title = "手册说明"
+++

# 手册说明

> 本手册按仓库里的实际代码写成，基准版本 `5099956`。
> 手册与代码冲突时以代码为准；已经确认的文档漂移记在 [README 与实现的对账](#readme-与实现的对账)。

---

## 1. 谁读这本手册

| 角色 | 你会做什么 | 建议阅读 |
| --- | --- | --- |
| **内容作者** | 写 `.md` / `.zeta` / `.zest.fsx` 页面，写 `_layouts` 布局，配置 `_config.toml` | 第 4、5、10、11 章 |
| **主题/样式作者** | 用 `Zest.Markup` 的 F# DSL 与 `Zess` 写模板与样式表 | 第 6、9、10 章 |
| **编译器维护者** | 修改构建流水线、模板引擎、增量缓存，扩展 hook API | 第 1、3、7、8、12 章 |

只想看产品介绍的读者，去读仓库根的 `README.md`；想系统学 Zeta 或 Nunjucks 的读者，去找对应语言的教程。这本手册两者都不负责。

## 2. 这本手册能替你做什么

1. **查接口**：每个模块给出真实符号名、真实签名、真实文件与行号，不是伪代码。
2. **追链路**：从 `zest build` 一直到写出 `_site/index.html`，逐步标出调用点。
3. **认成熟度**：把模块分成「构建主链路在用」「库可用但没接入主链路」「只在内部使用」三类，避免把没接线的代码当成已经生效。
4. **少踩坑**：每章末尾列出实际行为带来的注意事项，包括 `README.md` 与实现不一致的地方。

## 3. 覆盖范围

| 覆盖 | 不覆盖 |
| --- | --- |
| `src/Zest.Compiler`（F#）全部模块 | 测试用例的逐条断言（只引用其作为行为证据） |
| `src/Zest.Markup`（F#，13 个编译单元）全部模块 | `.github/` CI 配置细节 |
| `src/Zest.Djot` / `Zest.Zess` / `Zest.Zeta` 三个独立包 | 各包内部算法逐行讲解（只讲公开接口与接入点） |
| `src/Zest.Cli`（C#，命令层与运行时）全部模块 | 第三方库（Markdig / Tomlyn / ImageSharp）内部实现 |
| 构建产物、缓存文件、hook 协议 | 已发布的历史版本差异 |

## 4. 这本手册是怎么写出来的

拆一本可维护的手册本身也是一项工程。下面这套流程当初按顺序走了一遍，后续维护可以照着复用。

### 4.1 先定切分维度

切分按「项目 → 目录 → 模块 → 符号」四级往下走，不按功能随意切。原因很实际：`Zest.Compiler.fsproj` 里的 `<Compile Include>` 顺序就是官方依赖顺序——F# 自上而下编译——照它排，模块图不用猜。

### 4.2 建立事实基线，再逐模块采集

基线先立三样东西：

- 读 `Directory.Build.props` 与 3 个 `src` 项目文件，确定目标框架、包引用、项目引用方向；
- 读 `.sln` 与 `tests/`，确定验证入口；
- 记下 HEAD 短哈希，作为「手册描述的是哪一版代码」的锚点。

然后对每个模块采集四样：

1. 这个模块做什么（文件头注释 + 公开类型）；
2. 接口（真实 `let` / `member` 签名与行号）；
3. 依赖（`open` 语句 + fsproj 顺序）；
4. 调用点（`grep` 出谁调用它，据此判断在不在主链路）。

采集完再串一次完整构建，从 `Program.Main` 出发，沿 `BuildCommand.Execute → BuildDriver → BuildRunner.execute → PagePipeline.processContent → LayoutChain.applyLayoutsBatched → Engine.Render` 走通，记录每个阶段的数据形态与文件位置。

### 4.3 写作与交叉校验

同一章里必须分清三种状态，否则读者会误判：

- ✅ 构建主链路实际调用；
- ⚠️ 已编译、可被脚本 `#r` 调用，但主链路未接入；
- 🔒 仅供内部使用（`internal` / `private`）。

每个模块固定按五段写：这个模块做什么 → 关键接口 → 依赖关系 → 调用方式（附可运行示例）→ 注意事项。

写完抽查：手册里的符号名与行号能否 `grep` 命中；凡 `README.md` 与本手册冲突处，逐条列进「对账」一节。

### 4.4 维护规则

改动下列任一项时，对应章节必须同步：`*.fsproj`/`*.csproj` 的编译顺序（第 1、12 章）、hook 注入的 F# 前导代码（第 7 章）、Zeta 标签/过滤器（第 5 章）、Zess 语法（第 6 章）、`_config.toml` 键（第 11 章）、Djot 语法（第 13 章）。

## 5. 章节索引

| 章 | 文件 | 内容 | 主要代码位置 |
| --- | --- | --- | --- |
| 1 | [01-architecture.md](01-architecture.md) | 项目分层、编译顺序、依赖 DAG、模块成熟度总表、构建总览 | `src/*/*.fsproj`、`Directory.Build.props` |
| 2 | [02-cli.md](02-cli.md) | 命令分发、选项解析、退出码、DevServer/Preview/Watcher/LiveReload/Logger/Starter | `src/Zest.Cli/**` |
| 3 | [03-build-pipeline.md](03-build-pipeline.md) | `BuildRunner` 14 个阶段、内容管线、布局链、增量缓存、taxonomy/分页、资产 | `Zest.Compiler/Build/**` |
| 4 | [04-content-model.md](04-content-model.md) | `SiteConfig`、文件类型、目录约定、front matter / `// @` 注解、permalink | `Zest.Compiler/Model/**`、`Build/FrontMatterParser.fs`、`Build/PermalinkRouter.fs` |
| 5 | [05-zeta.md](05-zeta.md) | Zeta 模板语法、变量模型、过滤器、Loader、错误类型 | `Zest.Zeta/**`、`Zest.Compiler/Templating/**` |
| 6 | [06-zess.md](06-zess.md) | Zess 三种语法、编译管线、`@use` 模块、内置函数、缓存 | `Zest.Zess/**` |
| 7 | [07-execution.md](07-execution.md) | FSI 会话、批量求值、`PageStore`、两个 hook 脚本、DSL 程序集隔离 | `Zest.Compiler/Execution/**` |
| 8 | [08-rendering.md](08-rendering.md) | `HtmlNode`、Elements/Attributes/Modifiers、HtmlWriter、Markdown、PageBuilder 等 | `Zest.Compiler/Rendering/**` |
| 9 | [09-markup-dsl.md](09-markup-dsl.md) | 面向作者的 F# DSL：元素助手、`djot`/`zess` 内容助手、`Collections`、`Seo`/`Feeds` | `src/Zest.Markup/**` |
| 10 | [10-authoring.md](10-authoring.md) | 写作指南：页面脚本模板、布局、分页、taxonomy、hook 示例 | 全部，含 `Zest.Cli/Starter/**` 真实样例 |
| 11 | [11-configuration.md](11-configuration.md) | `_config.toml` 全量键位参考与优先级 | `Zest.Cli/Config/ConfigLoader.cs`、`Model/SiteConfig.fs` |
| 12 | [12-development.md](12-development.md) | 构建/测试/打包、新增模块 checklist、故障排查 | `*.sln`、`tests/**` |
| 13 | [13-djot.djot](13-djot.djot) | Djot 块级/行内语法、属性、div、数学、与 Markdown 的差异 | `Zest.Djot/**`、`Rendering/Djot.fs` |

## 6. README 与实现的对账

下面这些漂移是逐项核对时确认的，手册一律按实现描述：

| 主题 | 仓库根 `README.md` 的说法 | 代码实际行为 | 证据 |
| --- | --- | --- | --- |
| 变量赋值标签 | `{% assign %}` | 只实现 `{% set %}`；`assign` 无对应分支 | `Zest.Zeta/Rendering/Renderer.fs` 的标签分派表、`Tokens.fs` |
| 帮助文案与版本 | — | 文案在 `.config/help.toml`，版本在 `.config/packages.toml`；两者都作为内嵌资源合并 | `.config/help.toml`、`.config/packages.toml`、`Zest.Cli/Zest.Cli.csproj` |
| HTML 美化/压缩 | 未提阶段 | 明确**不是**构建阶段，只能由 `_finalize.fsx` 的 `rewriteFiles`/`formatHtml`/`minifyHtml` 完成 | `Build/BuildRunner.fs:260-265` |
| ~~`Rendering.Partials` / `Shortcodes` / `PageData` / `PagedResult`~~ | 未提 | **已删除**：与 `PageStore.includePartial`、Zeta `include`、`Collections.paginate`、`Context` 重复且无人调用 | 文件与测试一并移除 |
| `page { }` 计算表达式 | 未提 | 37 个 `[<CustomOperation>]`（`MatchBuilder` 另有 1 个）。前导代码以 `let page = Zest.Compiler.Rendering.PageBuilder()` 暴露，**站点脚本可用**，隐式 yield 的字符串按 HTML 原样输出 | `FsiRunner.fs:114/280`、`Rendering/PageBuilder.fs:15-66` |
| `[build] parallel` | 未提 | 已接线：`PagePipeline.parallelOptions`（`:67`）把 `false` 翻成 `MaxDegreeOfParallelism = 1` | `Build/PagePipeline.fs:67` |
| `[site] permalink_format` / `[build] cache_busting` | 未提 | **已删除**：曾解析进 `SiteConfig` 但无消费者；URL 用 front matter `permalink`，指纹用 `_finalize.fsx` 的 `rewriteFiles` | `Model/SiteConfig.fs` 已无对应字段 |

## 7. 阅读约定

- 路径一律相对仓库根，例如 `src/Zest.Compiler/Build/BuildRunner.fs:38`。
- `→` 表示「调用」或「产出」，看上下文定。
- 模块状态用三个标记：✅ 主链路、⚠️ 可调用未接入、🔒 内部。
- 代码块里的示例都取自仓库真实文件（标注出处）；没有标注的是等价改写。
