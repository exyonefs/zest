+++
title = "第 12 章 开发、测试与排查"
+++

# 第 12 章 开发、测试与排查

**受众**：要给 Zest 提 PR、加过滤器/命令/Zess 模块的人，以及要在现场定位构建失败的人。
**代码**：`zest.sln`、`Directory.Build.props`、`.config/meta.toml`、`.config/packages.toml`、`.github/workflows/build.yml`、`tests/**`、`tests_external/**`。

---

## 12.1 仓库结构与构建配置

| 项目 | 角色 | 目标框架 |
| --- | --- | --- |
| `src/Zest.Compiler` | 引擎（F#）：Model / Templating / Rendering / Execution / Build | `net10.0` |
| `src/Zest.Markup` | 作者 DSL（F#），引用 Compiler | `net10.0` |
| `src/Zest.Cli` | 命令行 + Starter 模板（C#） | `net10.0` |
| `src/Zest.Djot` | Djot 解析器/渲染器，独立 NuGet 包 | `net10.0` |
| `src/Zest.Zess` | Zess CSS 编译器，独立 NuGet 包 | `net10.0` |
| `src/Zest.Zeta` | Zeta 模板引擎，独立 NuGet 包 | `net10.0` |
| `tests/Zest.Compiler.Tests` | 引擎单元/集成测试（含覆盖率采集） | `net10.0` |
| `tests/Zest.Markup.Tests` | DSL 单元测试 | `net10.0` |
| `tests/Zest.Cli.Tests` | CLI 选项与配置解析测试 | `net10.0` |
| `tests/Zest.Djot.Tests` | Djot 参考语料与适配器测试 | `net10.0` |
| `tests/Zest.Zess.Tests` | Zess 语言、颜色与批量编译测试 | `net10.0` |
| `tests/Zest.Zeta.Tests` | 模板引擎行为测试 | `net10.0` |
| `tests/Shared` | `TestSupport.fs` / `CompilerSupport.fs`，被各测试项目通过 `Compile Include` 链接 | — |
| `tests_external/Zest.Cli.IntegrationTests` | **真实进程**端到端测试 | `net10.0` |

`Directory.Build.props` 的全局设置（改它会影响所有项目，`:8-62`）：

- `TargetFramework = net10.0`、`LangVersion = latest`、`AnalysisLevel = latest-recommended`、`EnforceCodeStyleInBuild = true`；
- `Deterministic = true`，`ContinuousIntegrationBuild` 仅在 `GITHUB_ACTIONS=true` 时开启；
- **默认不产符号、不产 XML 文档**（`DebugType = none`、`DebugSymbols = false`）—— 需要覆盖率时必须显式 `-p:DebugType=portable`（CI 的 test job 就这么做）；
- `IsPackable = false` 是默认值：Compiler/Markup 随 `zest` 工具包发布；`Zest.Djot`、`Zest.Zess`、`Zest.Zeta` 显式开启并各自发布；
- F# 项目额外 `NoWarn = 0025;0026;0064;3218`，并固定 `FSharpCoreImplicitPackageVersion = 10.1.204`；
- 所有版本从 `.config/packages.toml` 读出（`ZestVersion` / `ZestDjotVersion` / `ZestZessVersion` / `ZestZetaVersion`）；CLI 帮助横幅嵌入同一文件。项目文件不再硬编码版本号。

---

## 12.2 常用命令

```powershell
dotnet restore zest.sln
dotnet build zest.sln -c Release
dotnet test tests/Zest.Compiler.Tests/Zest.Compiler.Tests.fsproj
dotnet test tests/Zest.Markup.Tests/Zest.Markup.Tests.fsproj
dotnet test tests/Zest.Djot.Tests/Zest.Djot.Tests.fsproj
dotnet test tests/Zest.Zess.Tests/Zest.Zess.Tests.fsproj
dotnet test tests/Zest.Zeta.Tests/Zest.Zeta.Tests.fsproj
dotnet test tests_external/Zest.Cli.IntegrationTests/Zest.Cli.IntegrationTests.fsproj
dotnet test zest.sln --filter "FullyQualifiedName~FsiSession"
```

- 集成测试要**先 build**：`tests_external` 用 `CliProcess` 启动真实进程（`dotnet test ... --no-build` 依赖已有产物）。CI 的 test job 会先 `dotnet build zest.sln -c Release -p:DebugType=portable -p:DebugSymbols=true` 再测（`.github/workflows/build.yml:159`）。
- 只想跑一个用例：`--filter` 支持 xUnit 的 `FullyQualifiedName~`、`DisplayName~`。
- 覆盖率门槛：`tests/check-coverage.ps1` 要求**核心项目 80%**（`build.yml:182-183`），runsettings 在 `tests/coverage.runsettings`。所以新增代码要么有测试，要么命中已有测试路径。

---

## 12.3 测试分层

| 层 | 位置 | 覆盖什么 |
| --- | --- | --- |
| 引擎单元 | `tests/Zest.Compiler.Tests/*.fs` | Zess 求值/写出、Zeta 标签与过滤器、FrontMatter、SitePaths、增量缓存、格式化、Escape |
| DSL 单元 | `tests/Zest.Markup.Tests` | `Dsl`/`DslSugar`/`Values`（`md`/`djot`/`zess`）/`Collections`/`Seo` 等纯函数 |
| CLI | `tests/Zest.Cli.Tests` | `CliOptionsTests`（`CliParser` 选项/默认值）、`ConfigLoaderTests`（键解析、默认值、校验） |
| 端到端 | `tests_external/Zest.Cli.IntegrationTests/CliIntegrationTests.fs` | `--version`/`--help`/未知命令的退出码；`init --empty` 与 `init`（Starter）的落地文件；`zess file -o out.css` 的编译结果与 `.map`；`build` 的产物存在性 |

端到端用例是**唯一**能证明"页面真的生成出来了"的一层。改 `FsiRunner`/`PageEvaluator`/`AssetWriter` 之后，务必跑这一层（第 7 章的 FSI 会话协议改动尤其如此）。

`CliProcess`（`tests_external/Zest.Cli.IntegrationTests/CliProcess.fs`）负责：定位 `zest` 可执行文件、设置工作目录、捕获 stdout/stderr、带超时等待退出码。复用 `CliProcess.run workingDir args`（`:21`，返回 `CliResult`，有 `ExitCode`/`Output`/`Error`）而不是自己 `Process.Start`。

---

## 12.4 打包与发布

```
dotnet pack src/Zest.Cli/Zest.Cli.csproj -c Release -o artifacts
dotnet publish src/Zest.Cli/Zest.Cli.csproj -c Release -r win-x64 --self-contained false -o artifacts/win-x64
```

- `Zest.Cli` 是 **dotnet tool**：`PackAsTool` + `ToolCommandName = zest` + `PackageId = zest`（`Zest.Cli.csproj:16-19`）。所以 `dotnet tool install -g zest` 装的正是 `Program.cs` 那个入口。
- **Starter 文件必须逐个列进 `Zest.Cli.csproj`**（`EmbeddedResource`，`:70-103`；`LogicalName` 用反斜杠保留相对路径，`InitCommand` 靠它还原目录结构）。新增一个模板文件却忘了加进去，表现是 `zest init` 少文件；删掉文件忘了清理，表现是 `MSB3552`。
- CI（`.github/workflows/build.yml`）是**四个并行 job**：
  - `nuget`（`:15-72`）：`restore` → `build -c Release` → `pack --no-build` → 校验 nuspec → 仅在 `v*` tag 上推 NuGet；
  - `build`（`:75-138`）：矩阵发布 `win-x64` / `linux-x64` / `linux-arm64` / `osx-arm64`，`--self-contained false`，产物打 zip/tar.gz；
  - `test`（`:141-191`）：带 portable 符号 build → 三个单元测试项目 → 集成测试 → `tests/check-coverage.ps1` 80% 门禁 → 上传 `artifacts/test-results`；
  - `release`（`:194-210`）：`v*` tag 时汇总全部 artifact 建 GitHub Release。

---

## 12.5 五个扩展点（按改动成本排序）

### 12.5.1 新增 Zeta 过滤器

1. 在 `src/Zest.Compiler/Execution/ZetaFilters.fs` 的 `registerAllFilters`（`:91`）里加一行：
   ```fsharp
   engine.RegisterFilter "shout" (fun v _ -> box (string v).ToUpperInvariant())
   ```
2. 类型是 `ZetaFilter = obj -> string list -> obj`（第 5 章）；**返回值必须装箱**，否则模板侧取值会类型错。
3. 加测试：`tests/Zest.Compiler.Tests` 里已有 Zeta 过滤器用例，照抄即可。
4. 若想让 `_prebuild.fsx` 注册的解释器过滤器（`addFilter "x" "spec"`）也走同一张表，注意 `setPrebuildFilters`（`ZetaFilters.fs:23`）是**先清空再写入**的：脚本声明的过滤器只在本次构建有效。

### 12.5.2 新增 Zess 内置模块（`@use "zest:xxx"`）

1. 在 `src/Zest.Evaluation/UseResolver.fs`（`@use` 解析）与 `Evaluation/UseModules.fs` / `Evaluation/BuiltinStyles.fs`（内置规则与样式）里，把 `zest:xxx` 映射到一份新规则；
2. 模块内只允许声明变量与 `@mixin`（Zess 没有函数，只有 mixin）；
3. 加测试并跑 `tests/Zest.Compiler.Tests` 的 Zess 套件 —— 缓存层（第 6 章的三层缓存）会跨用例残留，测试里要 `Zess.clearCaches()`。

### 12.5.3 新增 CLI 命令

1. 在 `src/Zest.Cli/Cli/CliParser.cs` 的命令分发里加 `case`；
2. 新建 `src/Zest.Cli/Command/XxxCommand.cs`，签名与 `BuildCommand`/`ServeCommand` 一致（接收 `string[] args`，返回 `int` 退出码）；
3. 在 `Program.cs` 里接线并让 `--help` 文案同步（帮助文本在 `CliParser`/`help.toml`）；
4. 加 `tests/Zest.Cli.Tests` 用例，并在集成测试里跑一次真实进程。

### 12.5.4 新增 Markup 元素或助手

- 元素：`src/Zest.Markup/Dsl/Dsl.fs`，用 `elem "/voidElem/attr"` 组合；**别忘同步 `voidTags`**（`Dsl.fs:43`）与第 8 章那份副本。
- 组合助手：`DslSugar.fs`（返回 `string`）；不要在那里引入 `Zest.Compiler.Rendering` 的 `HtmlNode` —— 会让 `Zest.Markup` 的字符串语义分叉。

### 12.5.5 改 Starter 模板

1. 改 `src/Zest.Cli/Starter/**`；
2. **同步 `Zest.Cli.csproj` 的嵌入清单**（见 12.4）；
3. 跑集成测试：`InitStarter_CreatesConfigAndContent`（`CliIntegrationTests.fs:44-52`）断言 `_config.toml`、`content/index.zest.fsx`、`assets/css/style.zess` 存在 —— 增删 Starter 文件后这条会立刻失败，是清单同步的守门人。

---

## 12.6 排查手册

| 现象 | 先看哪里 | 常见原因 |
| --- | --- | --- |
| 页面空白 / 少内容 | FSI stdout 是否为空 | 脚本忘了 `printfn`/`render`，或 `// @layout none` 误解 |
| `error FS0039: 未定义 …` | 脚本首行 `open` | 用了非 `[<AutoOpen>]` 的模块（`Values`/`Seo`/`Feeds`）却没 `open`（第 9 章） |
| 构建"成功"但内容没更新 | 输出目录里的 `.zest-cache.log` / `.zest-deps.log` | 增量缓存判定为未变更；用 `zest build --no-incremental` 复核（文件位置见 `IncrementalCache`） |
| 每次构建都很慢（首个脚本几秒） | `FsiSession.getColdStartMs` | FSI 冷启动，属正常；后续脚本复用同一进程 |
| 某页 HTML 被截断 | 页面里是否出现 `</script`/`</style` 字面量 | `Dsl.style` 不做 rawTagClose 消毒（第 9 章 9.14） |
| 布局没生效 | front matter 的 `layout` 名 | 名字是**不带 `.zeta` 的文件名**；拼错会静默落到 `default` |
| 资产 404 | `assets/` 是否被 `exclude` 命中 | 路径段以 `_`/`.` 开头的默认不发布（第 11 章） |
| `zest clean` 删错东西 | `[build] output` | 该键有项目内边界校验，但仍要确认不是仓库根 |
| 日志太少 | `zest build -v` / `log_level = "Debug"` | 默认 `Info`；文件日志在 `.zest/logs/zest.log`（`log_to_file = true` 时） |

定位构建问题的三个手段：

1. `-v` 打开详细日志（`LogWriter.Configure`，`Runtime/LogWriter.cs:58`）；
2. 打开构建产物里的缓存日志，确认"跳过"还是"重算"；
3. 用 `zest zess file.zess` 单独编译一个样式文件，把问题从构建链路里隔离出来（第 2 章）。

---

## 12.7 代码约定（读代码前必须知道）

- **F# 文件顺序即依赖顺序**：新增 `.fs` 必须手工插入 `.fsproj` 的正确位置，否则编译失败或循环引用。
- **注释就是规范**：本仓库大量用注释记录"为什么不能这样写"（如 `Elements.fs:91-95` 的空属性 bug 复盘、`Dsl.fs:48-51` 为什么 `voidElem` 要退化成闭合标签、`Context.fs:30-34` 为什么必须把 JSON 转成原生类型）。改代码时同步改注释，否则下一个维护者会踩回去。
- **两份 `voidTags`、两份 `dedent`、两份转义**是已知重复：`HtmlWriter.fs:15` ↔ `Dsl.fs:43`、`Authoring.dedent` ↔ `Values.dedent`、`Escape` ↔ `Dsl.htmlEncode`。改动必须成对。
- **跨进程边界**：任何要在 FSI 里用的值都必须是字符串或可序列化对象（第 7 章）。`addFilter` 只能传规格字符串，就是这个约束的直接后果。
- **不要给 `Zest.Markup` 加对 `Zest.Compiler.Rendering` 的 `open`**：会让同名符号（`text`/`raw`/`divC`）在作者脚本里产生歧义。需要 `page { }` 时照 `FsiRunner.buildPreamble` 的做法写 `let page = Zest.Compiler.Rendering.PageBuilder()`，不要 `open` 整个命名空间。

---

## 12.8 注意事项

1. **集成测试要真实可执行文件**：只跑 `tests/` 不够，`tests_external` 覆盖了 FSI 与文件系统交互，是回归防线。
2. **覆盖率门禁 80%**：新增分支没有测试会直接卡 CI。
3. **版本只在 `.config/packages.toml`**：`version` 是 CLI/工具，`djot`/`zess`/`zeta` 是组件包；不要在项目文件里写死 `Version`。`Directory.Build.props` 会把它们映射为全局属性。
4. **Starter 与 csproj 必须同步**：模板文件的增删都要动嵌入清单。
5. **`--no-incremental` 只影响本次**：它不改配置、不删缓存文件；要做干净发布请用 `zest clean` + `build`。
6. **测试里用 `Zess.clearCaches()`**：三层缓存是进程级的，跨用例会互相污染。
7. **默认没有 PDB**：`Directory.Build.props:18-19` 关掉了符号，本地调试若要断点/覆盖率，加 `-p:DebugType=portable -p:DebugSymbols=true` 重新构建。
8. **别在注释里写"未来会支持"**：本仓库的注释是行为契约。历史上 `page { }` 曾"实现了但没接线"，`Shortcodes`/`Partials`/`PageData`/`PagedResult` 曾是无人调用的模块，`permalink_format`/`cache_busting` 曾是解析后无人消费的配置键——这些现已清理（`page { }` 接进前导代码，其余删除）。新增悬空实现会让文档再次失效。
