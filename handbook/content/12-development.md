+++
title = "第 12 章 开发、测试与排查"
+++

# 第 12 章 开发、测试与排查

**写给**：要给 Zest 提 PR、加过滤器/命令/Zess 模块的人，以及得在现场定位构建失败的人。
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

`Directory.Build.props` 的全局设置（动它会影响所有项目，`:8-62`）：

- `TargetFramework = net10.0`、`LangVersion = latest`、`AnalysisLevel = latest-recommended`、`EnforceCodeStyleInBuild = true`；
- `Deterministic = true`；`ContinuousIntegrationBuild` 只在 `GITHUB_ACTIONS=true` 时开启；
- **默认不产符号、不产 XML 文档**（`DebugType = none`、`DebugSymbols = false`）。要采覆盖率必须显式 `-p:DebugType=portable`，CI 的 test job 就是这么做的；
- `IsPackable = false` 是默认值：Compiler/Markup 随 `zest` 工具包发布；`Zest.Djot`、`Zest.Zess`、`Zest.Zeta` 显式开启，各自发布；
- F# 项目额外 `NoWarn = 0025;0026;0064;3218`，并固定 `FSharpCoreImplicitPackageVersion = 10.1.204`；
- 所有版本从 `.config/packages.toml` 读出（`ZestVersion` / `ZestDjotVersion` / `ZestZessVersion` / `ZestZetaVersion`）；CLI 帮助横幅嵌入同一份文件。项目文件里不再硬编码版本号。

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

- 集成测试要**先 build**：`tests_external` 用 `CliProcess` 启动真实进程，`dotnet test ... --no-build` 依赖已有产物。CI 的 test job 会先 `dotnet build zest.sln -c Release -p:DebugType=portable -p:DebugSymbols=true` 再测（`.github/workflows/build.yml:159`）。
- 只跑一个用例：`--filter` 支持 xUnit 的 `FullyQualifiedName~`、`DisplayName~`。
- 覆盖率门槛：`tests/check-coverage.ps1` 要求**核心项目 80%**（`build.yml:182-183`），runsettings 在 `tests/coverage.runsettings`。所以新增代码要么自带测试，要么正好走在已有测试路径上。

---

## 12.3 测试分层

| 层 | 位置 | 覆盖什么 |
| --- | --- | --- |
| 引擎单元 | `tests/Zest.Compiler.Tests/*.fs` | Zess 求值/写出、Zeta 标签与过滤器、FrontMatter、SitePaths、增量缓存、格式化、Escape |
| DSL 单元 | `tests/Zest.Markup.Tests` | `Dsl`/`DslSugar`/`Values`（`md`/`djot`/`zess`）/`Collections`/`Seo` 等纯函数 |
| CLI | `tests/Zest.Cli.Tests` | `CliOptionsTests`（`CliParser` 选项/默认值）、`ConfigLoaderTests`（键解析、默认值、校验） |
| 端到端 | `tests_external/Zest.Cli.IntegrationTests/CliIntegrationTests.fs` | `--version`/`--help`/未知命令的退出码；`init --empty` 与 `init`（Starter）的落地文件；`zess file -o out.css` 的编译结果与 `.map`；`build` 的产物存在性 |

端到端是**唯一**能证明「页面真的生成出来了」的一层。改过 `FsiRunner`/`PageEvaluator`/`AssetWriter` 之后，务必跑这一层；动过第 7 章的 FSI 会话协议，更是非跑不可。

`CliProcess`（`tests_external/Zest.Cli.IntegrationTests/CliProcess.fs`）负责定位 `zest` 可执行文件、设置工作目录、捕获 stdout/stderr、带超时等退出码。用它现成的 `CliProcess.run workingDir args`（`:21`，返回 `CliResult`，带 `ExitCode`/`Output`/`Error`），别自己 `Process.Start`。

---

## 12.4 打包与发布

```
dotnet pack src/Zest.Cli/Zest.Cli.csproj -c Release -o artifacts
dotnet publish src/Zest.Cli/Zest.Cli.csproj -c Release -r win-x64 --self-contained false -o artifacts/win-x64
```

- `Zest.Cli` 是 **dotnet tool**：`PackAsTool` + `ToolCommandName = zest` + `PackageId = zest`（`Zest.Cli.csproj:16-19`）。`dotnet tool install -g zest` 装的就是 `Program.cs` 那个入口。
- **Starter 文件必须逐个列进 `Zest.Cli.csproj`**（`EmbeddedResource`，`:70-103`；`LogicalName` 用反斜杠保留相对路径，`InitCommand` 靠它还原目录结构）。新增模板文件忘了加，表现是 `zest init` 少文件；删了文件忘清理，表现是 `MSB3552`。
- CI（`.github/workflows/build.yml`）是**四个并行 job**：
  - `nuget`（`:15-72`）：`restore` → `build -c Release` → `pack --no-build` → 校验 nuspec → 只在 `v*` tag 上推 NuGet；
  - `build`（`:75-138`）：矩阵发布 `win-x64` / `linux-x64` / `linux-arm64` / `osx-arm64`，`--self-contained false`，产物打 zip/tar.gz；
  - `test`（`:141-191`）：带 portable 符号 build → 三个单元测试项目 → 集成测试 → `tests/check-coverage.ps1` 80% 门禁 → 上传 `artifacts/test-results`；
  - `release`（`:194-210`）：`v*` tag 时汇总全部 artifact，建 GitHub Release。

---

## 12.5 五个扩展点（按改动成本排序）

### 12.5.1 新增 Zeta 过滤器

1. 在 `src/Zest.Compiler/Execution/ZetaFilters.fs` 的 `registerAllFilters`（`:91`）里加一行：
   ```fsharp
   engine.RegisterFilter "shout" (fun v _ -> box (string v).ToUpperInvariant())
   ```
2. 类型是 `ZetaFilter = obj -> string list -> obj`（第 5 章）。**返回值必须装箱**，否则模板侧取值会类型错。
3. 加测试：`tests/Zest.Compiler.Tests` 里已有 Zeta 过滤器用例，照着抄就行。
4. 若希望 `_prebuild.fsx` 注册的解释器过滤器（`addFilter "x" "spec"`）也共用这张表，注意 `setPrebuildFilters`（`ZetaFilters.fs:23`）是**先清空再写入**：脚本声明的过滤器只在本次构建有效。

### 12.5.2 新增 Zess 内置模块（`@use "zest:xxx"`）

1. 在 `src/Zest.Zess/Evaluation/UseResolver.fs` 登记 `zest:xxx` 对应的源码；样式内容放 `Evaluation/BuiltinStyles.fs`。
2. 内置模块与用户模块遵守同一规则：`@use` 只导出变量和混入，顶层 CSS 必须由入口 `@bundle "zest:xxx"` 显式放入产物。
3. 模块接口按内容哈希缓存；新增或修改模块会改变接口键，无需手清旧编译结果。测试用 `Zess.clearCaches()` 只重置旧版缓存；新构建会话使用独立内容缓存，不应依赖进程级“清空所有”。
4. 加测试并跑 `tests/Zest.Zess.Tests`。`@bundle` 分层、glob、缓存复用和错误代码的用例在 `CompilerTests.fs`。

### 12.5.3 新增 CLI 命令

1. 在 `src/Zest.Cli/Cli/CliParser.cs` 的命令分发里加 `case`；
2. 新建 `src/Zest.Cli/Command/XxxCommand.cs`，签名与 `BuildCommand`/`ServeCommand` 一致（收 `string[] args`，返回 `int` 退出码）；
3. 在 `Program.cs` 里接线，并让 `--help` 文案跟上（帮助文本在 `CliParser`/`help.toml`）；
4. 加 `tests/Zest.Cli.Tests` 用例，再在集成测试里跑一次真实进程。

### 12.5.4 新增 Markup 元素或助手

- 元素：`src/Zest.Markup/Dsl/Dsl.fs`，用 `elem` / `voidElem` / `attr` 组合。**记得同步 `voidTags`**（`Dsl.fs:43`）和第 8 章那份副本。
- 组合助手：`DslSugar.fs`（返回 `string`）。不要在那儿引入 `Zest.Compiler.Rendering` 的 `HtmlNode`，否则 `Zest.Markup` 的字符串语义会分叉。

### 12.5.5 改 Starter 模板

1. 改 `src/Zest.Cli/Starter/**`；
2. **同步 `Zest.Cli.csproj` 的嵌入清单**（见 12.4）；
3. 跑集成测试：`InitStarter_CreatesConfigAndContent`（`CliIntegrationTests.fs:44-52`）断言 `_config.toml`、`content/index.zest.fsx`、`assets/css/style.zess` 存在。增删 Starter 文件，这条会立刻失败——它就是清单同步的守门人。

---

## 12.6 排查手册

| 现象 | 先看哪里 | 常见原因 |
| --- | --- | --- |
| 页面空白 / 少内容 | FSI stdout 是否为空 | 脚本忘了 `printfn`/`render`，或误解了 `// @layout none` |
| `error FS0039: 未定义 …` | 脚本首行 `open` | 用了非 `[<AutoOpen>]` 的模块（`Values`/`Seo`/`Feeds`）却没 `open`（第 9 章） |
| 构建"成功"但内容没更新 | 输出目录里的 `.zest-cache.log` / `.zest-deps.log` | 增量缓存判定为未变更；用 `zest build --no-incremental` 复核（文件位置见 `IncrementalCache`） |
| 每次构建都很慢（首个脚本几秒） | `FsiSession.getColdStartMs` | FSI 冷启动，正常现象；后续脚本复用同一进程 |
| 某页 HTML 被截断 | 页面里是否出现 `</script`/`</style` 字面量 | `Dsl.style` 不做 rawTagClose 消毒（第 9 章 9.14） |
| 布局没生效 | front matter 的 `layout` 名 | 名字是**不带 `.zeta` 的文件名**；拼错会静默落到 `default` |
| 资产 404 | `assets/` 是否被 `exclude` 命中 | 路径段以 `_`/`.` 开头的默认不发布（第 11 章） |
| `zest clean` 删错东西 | `[build] output` | 该键有项目内路径校验，但仍要确认它不是仓库根 |
| 日志太少 | `zest build -v` / `log_level = "Debug"` | 默认 `Info`；文件日志在 `.zest/logs/zest.log`（`log_to_file = true` 时） |

定位构建问题有三个手段：

1. `-v` 打开详细日志（`LogWriter.Configure`，`Runtime/LogWriter.cs:58`）；
2. 翻构建产物里的缓存日志，确认这一页是「跳过」还是「重算」；
3. 用 `zest zess file.zess` 单独编译一个样式文件，把问题从构建链路里摘出来（第 2 章）。

---

## 12.7 代码约定（读代码前必须知道）

- **F# 文件顺序即依赖顺序**：新增 `.fs` 必须手工插进 `.fsproj` 的正确位置，否则编译失败或循环引用。
- **注释就是规范**：仓库里大量用注释记「为什么不能这样写」，比如 `Elements.fs:91-95` 的空属性 bug 复盘、`Dsl.fs:48-51` 为什么 `voidElem` 要退化成闭合标签、`Context.fs:30-34` 为什么必须把 JSON 转成原生类型。改代码时顺手改注释，否则下一个维护者会再踩一遍。
- **两份 `voidTags`、两份 `dedent`、两份转义**是已知的重复：`HtmlWriter.fs:15` ↔ `Dsl.fs:43`、`Authoring.dedent` ↔ `Values.dedent`、`Escape` ↔ `Dsl.htmlEncode`。要改就成对改。
- **跨进程有限制**：任何要在 FSI 里用的值都必须是字符串或可序列化对象（第 7 章）。`addFilter` 只能传规格字符串，就是这条限制的直接后果。
- **不要给 `Zest.Markup` 加对 `Zest.Compiler.Rendering` 的 `open`**：那会让 `text`/`raw`/`divC` 这些同名符号在作者脚本里产生歧义。需要 `page { }` 时，照 `FsiRunner.buildPreamble` 的做法写 `let page = Zest.Compiler.Rendering.PageBuilder()`，不要 `open` 整个命名空间。

---

## 12.8 注意事项

1. **集成测试要真实可执行文件**：只跑 `tests/` 不够。`tests_external` 覆盖 FSI 与文件系统的交互，是回归防线。
2. **覆盖率门禁 80%**：新增分支没有测试，CI 会直接卡住。
3. **版本只在 `.config/packages.toml`**：`version` 是 CLI/工具，`djot`/`zess`/`zeta` 是组件包。别在项目文件里写死 `Version`，`Directory.Build.props` 会把它们映射成全局属性。
4. **Starter 与 csproj 必须同步**：模板文件一增一删，嵌入清单都得动。
5. **`--no-incremental` 只影响本次**：它不改配置，也不删缓存文件。要做干净发布，用 `zest clean` 加 `build`。
6. **测试里用 `Zess.clearCaches()`**：三层缓存是进程级的，跨用例会互相污染。
7. **默认没有 PDB**：`Directory.Build.props:18-19` 关掉了符号。本地调试要断点或覆盖率，加 `-p:DebugType=portable -p:DebugSymbols=true` 重新构建。
8. **别在注释里写「未来会支持」**：本仓库的注释就是行为说明。历史上 `page { }` 曾「实现了但没接线」，`Shortcodes`/`Partials`/`PageData`/`PagedResult` 曾是无人调用的模块，`permalink_format`/`cache_busting` 曾是解析后无人消费的配置键。这些现已清理：`page { }` 接进了前导代码，其余删除。再留悬空实现，文档又会失效。
