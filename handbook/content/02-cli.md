+++
title = "第 2 章 命令行与运行时"
+++

# 第 2 章 命令行与运行时

**受众**：使用者（2.1-2.8）、维护 CLI 的开发者（2.9-2.11）。
**代码**：`src/Zest.Cli/**`（C#，net10.0，`PackAsTool`）。

---

## 2.1 入口与命令分发

`Program.Main`（`Program.cs:17`）只做两件事：**按第一个参数选控制器**，其余参数原样透传。

```csharp
// Program.cs:27-40
var command = args[0].ToLowerInvariant();
return command switch {
    "build"                    => BuildCommand.Execute(args),
    "zess"                     => ZessCommand.Execute(args),
    "serve" or "dev"           => ServeCommand.Execute(args),
    "preview"                  => ServeCommand.ExecutePreview(args),
    "init"                     => InitCommand.Execute(args),
    "clean"                    => CleanCommand.Execute(args),
    "--version" or "-v"        => ShowVersion(),
    "--help" or "-h" or "help" => PrintHelp(),
    _                          => UnknownCommand(command)
};
```

| 命令 | 别名 | 作用 | 实现 |
| --- | --- | --- | --- |
| `zest build [path]` | — | 一次性构建 | `Command/BuildCommand.cs:15` |
| `zest serve` | `zest dev` | 构建 + 开发服务器 + 热重载 | `Command/ServeCommand.cs:19` |
| `zest preview` | — | 只服务已有 `_site`，不构建 | `Command/ServeCommand.cs:70` |
| `zest init [path]` | — | 脚手架（内嵌 starter 或 `--empty`） | `Command/InitCommand.cs:30` |
| `zest clean [path]` | — | 清缓存 / 清输出 | `Command/CleanCommand.cs:27` |
| `zest zess <in> [-o out]` | — | 独立编译 `.zess` | `Command/ZessCommand.cs:14` |
| `zest --help` / `-h` | `help` | 帮助（文案来自 `help.toml`） | `Program.cs:65` |
| `zest --version` / `-v` | — | 版本横幅 | `Program.cs:59` |

> `-v` 的语义取决于位置：**首个参数**是 version；作为子命令参数时是 `--verbose`（`CliParser.TryReadCommonOption`）。

### 退出码

| 码 | 含义 | 位置 |
| --- | --- | --- |
| `0` | 成功（含 `--help`、`--version`） | 各命令 |
| `1` | 参数错误、配置错误、构建失败、未捕获异常 | `Program.cs:42-49`、`BuildCommand.cs:80` |

未捕获异常统一在 `Main` 兜底：先 `BuildAnimator.Restore()`（进度动画会临时替换 `Console.Out/Error`），再 `LogWriter.Error`，返回 1。

---

## 2.2 通用选项

每个命令都接受（`CliParser.TryReadCommonOption`）：

| 选项 | 效果 |
| --- | --- |
| `--verbose` / `-v` | 日志级别强制为 `Debug` |
| `--quiet` / `-q` | 日志级别强制为 `Warn` |
| `--help` / `-h` | 打印该命令帮助（来自 `help.toml`），退出 0 |

**未知选项一律报错**，不静默忽略（`CliParser.cs:9-11` 的设计说明）：静默丢弃与"参数没生效"无法区分。

---

## 2.3 `zest build`

```bash
zest build                       # 在当前项目构建
zest build ./mysite              # 指定项目目录（内部 Directory.SetCurrentDirectory）
zest build --no-incremental      # 本次强制全量重建
zest build --watch               # 构建后常驻监听，变更即重建
```

流程（`BuildCommand.cs`）：

1. `CliParser.ParseBuild` 解析；`--help` 提前返回。
2. `path` 存在性检查 → `Directory.SetCurrentDirectory`（`:35-44`）。
3. `ConfigLoader.Load()`；`ConfigException` 打印后返回 1（`:46-55`）。
4. `--no-incremental` → `config.WithIncrementalBuild(false)`（**只影响本次**，`:58-59`）。
5. `LogWriter.Configure(...)`（配置值 + CLI 覆盖，`:62`）。
6. `new BuildDriver().Execute(config)` → `BuildDriver.PrintResult`。
7. `--watch` → `BuildWatcher.StartWatcher(config)` 并阻塞到 Ctrl+C（`:73-78`）。
8. `finally { FsiSession.shutdown(); }`——**必须**杀掉常驻的 `dotnet fsi` 子进程，否则终端被占用（`:82-88`）。

`BuildDriver.Execute(config, forceRefresh)`（`Runtime/BuildDriver.cs:26`）：
- `forceRefresh = true` 时先 `IncrementalCache.clearDiskCache(outDir)` + `EngineHost.clearCaches()`；
- 启动 `BuildAnimator`（80ms 轮询 `BuildProgress` 画进度）；
- 调 `BuildRunner.execute`；异常时构造错误 `BuildResult` 后再抛。

`BuildWatcher`（`Runtime/BuildWatcher.cs:69`）复用 `ContentWatcher`，因此 **`build --watch` 与 `serve` 监听同一批文件**；每次重建前重新读 `_config.toml`（`:95-96`），配置写错则沿用旧配置并报错（`:112-123`）。

---

## 2.4 `zest serve`（开发服务器）

```bash
zest serve --port 4000 --host 0.0.0.0 --open --spa --dir
```

| 选项 | 语义 |
| --- | --- |
| `--port` / `-p` | 覆盖 `[site] dev_server_port`（`ServeCommand.cs:41-44`） |
| `--host` | 监听地址，默认 `localhost` |
| `--open` / `-o` | 启动后打开浏览器 |
| `--spa` | 未命中路径回退到 `index.html` |
| `--dir` | 允许目录列表 |

`DevServer`（`Runtime/DevServer.cs:15`）的启动顺序：

1. `OnStarted` → `StartFileWatcher`（`:85-92`）；
2. **强制全量构建**（`forceRefresh: true`，`:57`）——注释说明：避免沿用上次运行留下的增量缓存，导致"刚启动就缺页"；
3. `LiveReloadHub` 在 `[site] live_reload_port`（默认 35729）启动 WebSocket；端口占用**不致命**，注入脚本会退回 SSE（`:60-62`）；
4. 每次重建前：检测 `Zest.Compiler.dll` 是否被替换（`IncrementalCache.hasEngineChanged`）→ 变则清缓存全量重建；输出目录被外部删除则重建；`EngineHost.clearCaches()` 让布局/包含改动立即生效（`:98-117`）；
5. 重建串行化（`_rebuildLock`），CSS-only 变更只广播样式注入（`:127-130`）。

**开发期的特殊能力**：请求 `.zess` 时**即时编译**返回 CSS，而不是要求先构建（`TryHandleSpecialFile`，`:67-72`）。

**相关配置**：`[site] dev_server_port`（默认 8080）、`[site] live_reload_port`（默认 35729）。

---

## 2.5 `zest preview`

```bash
zest preview --port 4000 --watch --livereload
```

- 直接服务 `_site`，**不做初始构建**（`ServeCommand.cs:70-108`）。
- `--watch`：文件变更触发增量重建；`--livereload`：额外启动 WebSocket + SSE（`PreviewServer.cs` 中 `EnableSse => _liveReload`）。
- 端口来自 `--port`（默认 8080），**不读** `dev_server_port`。

> 与 `serve` 的差异只有一个：有没有"首次构建 + 即时 `.zess` 编译"。`serve` 用 `dev_server_port`，`preview` 用 `--port`。

---

## 2.6 `zest init`

```bash
zest init            # 内嵌 starter（含示例内容/布局/样式）
zest init ./blog     # 指定目录
zest init --empty    # 只建空目录骨架
```

- 模板以 `EmbeddedResource` 打进 CLI（`LogicalName` 前缀 `Zest.Cli.Starter.`，`InitCommand.cs:17-18`），因此 `dotnet tool install` 后无需磁盘模板。
- 目录非空时**交互确认**，拒绝则返回 1（`:56-66`）。
- `--empty` 会写 `content/index.md`、`_layouts/default.zeta`、`_includes/`、`assets/`（`:86-119`）。
- 复制时跳过 `.git/.svn/.hg/bin/obj/node_modules`，并以**无 BOM UTF-8** 写入（`:21-28`）。

starter 的真实内容见 `src/Zest.Cli/Starter/**`，第 10 章直接引用它作为示例。

---

## 2.7 `zest clean`

```bash
zest clean                 # 默认清缓存 + 清输出
zest clean --cache         # 只清缓存
zest clean --output        # 只清输出目录
zest clean ./mysite --cache
```

- 缓存文件名列表含历史格式（`.zest-cache.log`、`.zest-cache.toml`、`.zest-cache.json`、`.zess-cache` 等），在**项目根与输出目录**两处查找（`CleanCommand.cs:18-25/124-148`）。
- 输出目录来自配置；配置损坏时回退 `_site` 并告警（`:96-104`）——`clean` 是"坏项目的逃生舱"，不能因为它失败。
- 递归删除前再次校验"严格位于项目内且不等于项目根"（`:165-170`）。
- 文件被占用只报错不抛异常（`:177-182`）。

---

## 2.8 `zest zess`

```bash
zest zess assets/main.zess                 # → assets/main.css
zest zess assets/main.zess -o dist/app.css
zest zess assets/main.zess --map           # 额外写 app.css.map
```

实现（`ZessCommand.cs:47-68`）：读文件 → `Zess.processText`（或 `processTextWithMap` 返回 `(css, map)`）→ 写目标文件。

> 参数错误（无输入、文件不存在）抛 `ArgumentException`/`FileNotFoundException`，由 `Program.Main` 兜底打印为 `Fatal error: ...`，退出码 1。

---

## 2.9 运行时组件表

| 组件 | 职责 | 位置 |
| --- | --- | --- |
| `BuildDriver` | 包一层 `BuildRunner`：强制刷新、动画、结果打印 | `Runtime/BuildDriver.cs` |
| `BuildAnimator` | 80ms 轮询 `BuildProgress` 绘制/停止进度条 | `Runtime/BuildAnimator.cs` |
| `LogWriter` | 4 级日志（Debug/Info/Warn/Error）+ 文件镜像 + 时间戳 + 模块标签 | `Runtime/LogWriter.cs` |
| `ContentWatcher` | `FileSystemWatcher` 封装：300ms 去抖、1s 上限、64KB 缓冲、CSS-only 判定 | `Runtime/ContentWatcher.cs:28` |
| `BuildWatcher` | `build --watch` 的常驻循环 | `Runtime/BuildWatcher.cs:67` |
| `DevServer` | 开发服务器：首建 + 监听 + 增量重建 + 热重载 + 即时 `.zess` | `Runtime/DevServer.cs:15` |
| `PreviewServer` | 静态预览：可选 watch / livereload | `Runtime/PreviewServer.cs` |
| `HttpServerBase` | `HttpListener` 基类：静态文件、SSE、SPA 回退、目录列表、错误页 | `Runtime/HttpServerBase.cs` |
| `LiveReloadHub` | WebSocket 广播 + SSE 回退，注入客户端脚本 | `Runtime/LiveReloadHub.cs` |
| `PathMapper` | URL → 磁盘路径（防目录穿越） | `Runtime/PathMapper.cs` |
| `MimeMapper` | 扩展名 → Content-Type | `Runtime/MimeMapper.cs` |
| `ErrorPage` / `HttpResponses` | 404/500 页面与响应辅助 | 同名文件 |
| `DirectoryListing` | `--dir` 的目录索引 HTML | `Runtime/DirectoryListing.cs` |
| `ExcludedPaths` | 监听时忽略的目录名（输出目录、`.git` 等） | `Runtime/ExcludedPaths.cs` |
| `HelpRenderer` | 从内嵌 `help.toml` 读命令/选项文案 | `Cli/HelpRenderer.cs` |

`ContentWatcher` 的三个关键参数（源码注释 `:15-27`）：缓冲 64KB（默认 8KB 在大项目会丢事件）、去抖 300ms/上限 1s（持续写入不会饿死重建）、CSS-only 批量则回调 `cssOnly=true`。

监听扩展名集合来自编译器常量而非手写清单（`BuildWatcher.cs:17-56`），包含 `.fsx/.md/.markdown/.html/.htm/.zeta/.njk/.css/.zess/.js/.toml` 与图片字体。**注意** `page.zest.fsx` 的扩展名是 `.fsx`，所以 `.fsx` 覆盖了它。

---

## 2.10 配置加载与项目根解析

```csharp
// Runtime/BuildDriver 之外，所有命令都走 ConfigLoader
SiteConfig ConfigLoader.Load(string? projectPath = null)   // Config/ConfigLoader.cs:42
```

1. **找根**：`RootFinder.Find(hint)`（`Config/RootFinder.cs:21`）从 hint（或当前目录）向上找 `_config.toml` 或 `content/`；**找不到就返回起点**——"任何目录都能建站"是刻意设计（注释 `:15-19`）。
2. **缓存**：路径 + 文件 mtime 都不变才复用解析结果；**失败从不缓存**，修正文件后无需重启（`ConfigLoader.cs:51-82`）。
3. **边界校验**：`[build] output` 必须严格在项目内且不等于项目根，否则抛 `ConfigException`（`:151-169`）。
4. `_config.toml` 完全可选；缺失时全部走 `SiteConfigDefaults.create()`（`:57-58`）。

配置键的完整清单见 [第 11 章](11-configuration.md)。

---

## 2.11 注意事项

1. **`zest build <path>` 会改变进程工作目录**（`Directory.SetCurrentDirectory`）。同一进程内后续逻辑都以此为根；这也是 `BuildRunner` 用 `Directory.GetCurrentDirectory()` 的原因。
2. **`clean` 与 `build` 的路径校验是两套实现**（`ConfigLoader.ValidatedOutputDir` vs `CleanCommand.IsInsideProject`），改其一请同时检查另一处。
3. **`serve` 的首次构建是强制的全量**，即使配置了增量；这是刻意行为，不要"优化"掉。
4. **热重载端口与 HTTP 端口分开**（`live_reload_port`），跨设备调试需同时放行两个端口。
5. **`build --watch` 不会重启 `dotnet fsi`**；改了 `_prebuild.fsx` 会触发重建并重跑脚本，但 FSI 进程本身复用（`FsiRunner.resetSession` 负责重置）。
6. **不要在 `Program.Main` 之外新增命令分发**：帮助文案、`--help`、退出码都依赖 `help.toml` 与 `Program` 的单一 switch。
