+++
title = "手册说明"
+++

# 手册说明

> 本手册严格依据仓库中的实际代码编写，基准版本为 `5099956`（工作区当前 HEAD）。
> 凡手册与代码冲突，以代码为准；发现的文档漂移记录在 [README 与实现的对账](#readme-与实现的对账)。

---

## 1. 手册的受众

| 角色 | 你会做什么 | 建议阅读 |
| --- | --- | --- |
| **内容作者** | 写 `.md` / `.zeta` / `.zest.fsx` 页面，写 `_layouts` 布局，配置 `_config.toml` | 第 4、5、10、11 章 |
| **主题/样式作者** | 用 `Zest.Markup` 的 F# DSL 与 `Zess` 写模板与样式表 | 第 6、9、10 章 |
| **编译器维护者** | 修改构建流水线、模板引擎、增量缓存，扩展 hook API | 第 1、3、7、8、12 章 |

本手册**不**面向：只想了解产品卖点的读者（见仓库根 `README.md`）、Zeta/Nunjucks 语言的通用教程读者。

## 2. 手册的用途

1. **查接口**：每个模块给出真实符号名、真实签名、真实文件与行号。
2. **追链路**：从 `zest build` 到写出 `_site/index.html`，逐步标注调用点。
3. **判边界**：明确区分「构建主链路在用」「库可用但未接入主链路」「仅内部使用」三类模块。
4. **防踩坑**：每章末尾给出注意事项，全部来自代码中的实际行为（含 README 与实现不一致之处）。

## 3. 覆盖范围

| 覆盖 | 不覆盖 |
| --- | --- |
| `src/Zest.Compiler`（F#）全部模块 | 测试用例的逐条断言（只引用其作为行为证据） |
| `src/Zest.Markup`（F#，13 个编译单元）全部模块 | `.github/` CI 配置细节 |
| `src/Zest.Djot` / `Zest.Zess` / `Zest.Zeta` 三个独立包 | 各包内部算法逐行讲解（只讲公开契约与接入点） |
| `src/Zest.Cli`（C#，命令层与运行时）全部模块 | 第三方库（Markdig / Tomlyn / ImageSharp）内部实现 |
| 构建产物、缓存文件、hook 协议 | 已发布的历史版本差异 |

## 4. 拆分任务的可执行步骤

「把整套系统拆成一本可维护的手册」本身就是一个任务。以下是实际执行的步骤，也是后续维护时应复用的流程。

**Step 1 — 划定切分维度。** 以「项目 → 目录 → 模块 → 符号」四级切分，而不是按功能随意切分。理由：`Zest.Compiler.fsproj` 的 `<Compile Include>` 顺序就是官方依赖顺序（F# 自上而下编译），可以零猜测地还原模块图。

**Step 2 — 建立事实基线。**
- 读 `Directory.Build.props` 与 3 个 `src` 项目文件，确定目标框架、包引用、项目引用方向。
- 读 `.sln` 与 `tests/`，确定验证入口。
- 记录 HEAD 短哈希，作为「手册描述的是哪一版代码」的锚点。

**Step 3 — 逐模块采集事实。** 对每个模块采集四要素：
1. 职责（文件头注释 + 公开类型）；
2. 接口（真实 `let` / `member` 签名与行号）；
3. 依赖（`open` 语句 + fsproj 顺序）；
4. 调用点（`grep` 出谁调用它，判断是否在主链路）。

**Step 4 — 串主链路。** 从 `Program.Main` 出发，沿 `BuildCommand.Execute → BuildDriver → BuildRunner.execute → PagePipeline.processContent → LayoutChain.applyLayoutsBatched → Engine.Render` 走通一次构建，记录每个阶段的数据形态与文件位置。

**Step 5 — 标注成熟度。** 同一章节内必须区分：
- ✅ 构建主链路实际调用；
- ⚠️ 已编译、可被脚本 `#r` 调用，但主链路未接入；
- 🔒 仅供内部使用（`internal` / `private`）。

**Step 6 — 按「五段式」撰写。** 每个模块固定写：职责 → 关键接口 → 依赖关系 → 调用方式（附可运行示例）→ 注意事项。

**Step 7 — 交叉校验。** 抽查手册中的符号名与行号是否能 `grep` 命中；凡 `README.md` 与本手册冲突处，逐条列入手册的「对账」小节。

**Step 8 — 维护规则。** 改动下列任一项时，必须同步更新对应章节：`*.fsproj`/`*.csproj` 的编译顺序（第 1、12 章）、hook 注入的 F# 前导代码（第 7 章）、Zeta 标签/过滤器（第 5 章）、Zess 语法（第 6 章）、`_config.toml` 键（第 11 章）、Djot 语法（第 13 章）。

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

以下是本次逐项核对时确认的漂移，手册一律按实现描述：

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

- 路径均相对仓库根，例如 `src/Zest.Compiler/Build/BuildRunner.fs:38`。
- `→` 表示「调用 / 产出」。
- 模块状态标记：✅ 主链路、⚠️ 可调用未接入、🔒 内部。
- 代码块中的示例均取自仓库真实文件（标注出处），未标注的为等价改写。
