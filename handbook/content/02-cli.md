+++
title = "第 2 章 命令行与运行时"
+++

# 第 2 章 命令行与运行时

**写给**：用 CLI 的人（2.1–2.8），以及维护 CLI 的开发者（2.9–2.11）。
**代码**：`src/Zest.Cli/**`（C#，net10.0，`PackAsTool`）。

---

## 2.1 入口与命令分发

`Program.Main`（`Program.cs:17`）只干一件事：用第一个参数挑控制器，其余参数原样透传。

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

> `-v` 的含义看位置：放在**首个参数**是 version，跟在子命令后面是 `--verbose`（`CliParser.TryReadCommonOption`）。

### 退出码

| 码 | 含义 | 位置 |
| --- | --- | --- |
| `0` | 成功（含 `--help`、`--version`） | 各命令 |
| `1` | 参数错误、配置错误、构建失败、未捕获异常 | `Program.cs:42-49`、`BuildCommand.cs:80` |

未捕获异常统一在 `Main` 收口：先 `BuildAnimator.Restore()`（进度动画会临时替换 `Console.Out/Error`），再 `LogWriter.Error`，然后返回 1。

---

## 2.2 通用选项

每个命令都认（`CliParser.TryReadCommonOption`）：

| 选项 | 效果 |
| --- | --- |
| `--verbose` / `-v` | 日志级别强制为 `Debug` |
| `--quiet` / `-q` | 日志级别强制为 `Warn` |
| `--help` / `-h` | 打印该命令帮助（来自 `help.toml`），退出 0 |

未知选项一律报错，不静默忽略（`CliParser.cs:9-11` 的设计说明）：悄悄丢掉和「参数没生效」在用户眼里没区别。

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
4. `--no-incremental` → `config.WithIncrementalBuild(false)`，**只影响本次**（`:58-59`）。
5. `LogWriter.Configure(...)`，配置值与 CLI 覆盖合在这里（`:62`）。
6. `new BuildDriver().Execute(config)` → `BuildDriver.PrintResult`。
7. `--watch` → `BuildWatcher.StartWatcher(config)`，阻塞到 Ctrl+C（`:73-78`）。
8. `finally { FsiSession.shutdown(); }`。这一步**必须**做，否则常驻的 `dotnet fsi` 子进程不退出，终端一直被占着（`:82-88`）。

`BuildDriver.Execute(config, forceRefresh)`（`Runtime/BuildDriver.cs:26`）做三件事：`forceRefresh = true` 时先 `IncrementalCache.clearDiskCache(outDir)` 加 `ZetaHost.clearCaches()`；启动 `BuildAnimator`（80ms 轮询 `BuildProgress` 画进度）；调 `BuildRunner.execute`，异常时先构造错误 `BuildResult` 再抛。

`BuildWatcher`（`Runtime/BuildWatcher.cs:69`）复用 `ContentWatcher`，所以 **`build --watch` 与 `serve` 监听的是同一批文件**。每次重建前它会重读 `_config.toml`（`:95-96`）；配置写坏则沿用旧配置并报错（`:112-123`）。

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
2. **强制全量构建**（`forceRefresh: true`，`:57`）。注释给了理由：避免沿用上次运行留下的增量缓存，出现「刚启动就缺页」；
3. `LiveReloadHub` 在 `[site] live_reload_port`（默认 35729）起 WebSocket；端口被占**不致命**，注入脚本会退回 SSE（`:60-62`）；
4. 每次重建前查三件事：`Zest.Compiler.dll` 是否被替换（`IncrementalCache.hasEngineChanged`），变了就清缓存全量重建；输出目录是否被外部删掉，删了就重建；`ZetaHost.clearCaches()` 让布局与包含片段的改动立刻生效（`:98-117`）；
5. 重建串行化（`_rebuildLock`），只有 CSS 变更时仅广播样式注入（`:127-130`）。

开发期还有一项特殊能力：请求 `.zess` 时**即时编译**并返回 CSS，不必先构建（`TryHandleSpecialFile`，`:67-72`）。

**相关配置**：`[site] dev_server_port`（默认 8080）、`[site] live_reload_port`（默认 35729）。

---

## 2.5 `zest preview`

```bash
zest preview --port 4000 --watch --livereload
```

- 直接服务 `_site`，**不做初始构建**（`ServeCommand.cs:70-108`）。
- `--watch` 让文件变更触发增量重建；`--livereload` 额外起 WebSocket 与 SSE（`PreviewServer.cs` 中 `EnableSse => _liveReload`）。
- 端口只认 `--port`（默认 8080），**不读** `dev_server_port`。

> 它与 `serve` 的差别就一条：有没有「首次构建 + 即时 `.zess` 编译」。端口来源也不同，`serve` 用 `dev_server_port`，`preview` 用 `--port`。

---

## 2.6 `zest init`

```bash
zest init            # 内嵌 starter（含示例内容/布局/样式）
zest init ./blog     # 指定目录
zest init --empty    # 只建空目录骨架
```

- 模板以 `EmbeddedResource` 打进 CLI（`LogicalName` 前缀 `Zest.Cli.Starter.`，`InitCommand.cs:17-18`），`dotnet tool install` 之后不需要磁盘上的模板文件。
- 目录非空时**交互确认**，用户拒绝则返回 1（`:56-66`）。
- `--empty` 写出 `content/index.md`、`_layouts/default.zeta`、`_includes/`、`assets/`（`:86-119`）。
- 复制时跳过 `.git/.svn/.hg/bin/obj/node_modules`，文件以**无 BOM UTF-8** 写入（`:21-28`）。

starter 的真实内容在 `src/Zest.Cli/Starter/**`，第 10 章直接拿它当示例。

---

## 2.7 `zest clean`

```bash
zest clean                 # 默认清缓存 + 清输出
zest clean --cache         # 只清缓存
zest clean --output        # 只清输出目录
zest clean ./mysite --cache
```

- 缓存文件名列表包含历史格式（`.zest-cache.log`、`.zest-cache.toml`、`.zest-cache.json`、`.zess-cache` 等），在**项目根与输出目录**两处查找（`CleanCommand.cs:18-25/124-148`）。
- 输出目录取自配置；配置损坏时回退 `_site` 并告警（`:96-104`）。`clean` 是坏项目的逃生舱，不能因为它自己失败。
- 递归删除前再校验一次「严格位于项目内且不等于项目根」（`:165-170`）。
- 文件被占用只报错，不抛异常（`:177-182`）。

---

## 2.8 `zest zess`

```bash
zest zess assets/main.zess                 # → assets/main.css
zest zess assets/main.zess -o dist/app.css
zest zess assets/main.zess --map           # 额外写 app.css.map
```

实现很短（`ZessCommand.cs:47-68`）：读文件 → `Zess.processText`（或 `processTextWithMap` 返回 `(css, map)`）→ 写目标文件。

> 参数错误（没给输入、文件不存在）抛 `ArgumentException`/`FileNotFoundException`，最终由 `Program.Main` 打印成 `Fatal error: ...`，退出码 1。

---

## 2.9 运行时组件表

| 组件 | 作用 | 位置 |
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

`ContentWatcher` 有三个参数值得记住（源码注释 `:15-27`）：缓冲 64KB（默认 8KB 在大项目上会丢事件）；去抖 300ms、上限 1s（持续写入时重建不会被一直推迟）；整批都是 CSS 时回调 `cssOnly=true`。

监听哪些扩展名，取自编译器常量而不是手写清单（`BuildWatcher.cs:17-56`），包括 `.fsx/.md/.markdown/.html/.htm/.zeta/.njk/.css/.zess/.js/.toml` 以及图片字体。注意 `page.zest.fsx` 的扩展名是 `.fsx`，所以 `.fsx` 这一项就覆盖了它。

---

## 2.10 配置加载与项目根解析

```csharp
// Runtime/BuildDriver 之外，所有命令都走 ConfigLoader
SiteConfig ConfigLoader.Load(string? projectPath = null)   // Config/ConfigLoader.cs:42
```

整个过程分四步：

1. **找根**：`RootFinder.Find(hint)`（`Config/RootFinder.cs:21`）从 hint（或当前目录）向上找 `_config.toml` 或 `content/`；**找不到就返回起点**。「任何目录都能建站」是刻意设计的（注释 `:15-19`）。
2. **缓存**：路径与文件 mtime 都没变才复用解析结果；**失败不缓存**，改好文件不必重启（`ConfigLoader.cs:51-82`）。
3. **路径校验**：`[build] output` 必须严格在项目内且不等于项目根，否则抛 `ConfigException`（`:151-169`）。
4. `_config.toml` 完全可选；缺失时全部用 `SiteConfigDefaults.create()`（`:57-58`）。

配置键的完整清单见 [第 11 章](11-configuration.md)。

---

## 2.11 注意事项

1. **`zest build <path>` 会改变进程工作目录**（`Directory.SetCurrentDirectory`）。同一进程里后续逻辑都以此为准，`BuildRunner` 之所以用 `Directory.GetCurrentDirectory()` 也是这个原因。
2. **`clean` 与 `build` 各有一套路径校验**（`ConfigLoader.ValidatedOutputDir` vs `CleanCommand.IsInsideProject`），改一处请顺手看另一处。
3. **`serve` 的首次构建强制全量**，哪怕配置了增量。这是有意为之，别把它「优化」掉。
4. **热重载端口和 HTTP 端口是分开的**（`live_reload_port`），跨设备调试要同时放行两个端口。
5. **`build --watch` 不会重启 `dotnet fsi`**。改 `_prebuild.fsx` 会触发重建并重跑脚本，但 FSI 进程本身是复用的（重置由 `FsiRunner.resetSession` 负责）。
6. **不要在 `Program.Main` 之外另加命令分发**：帮助文案、`--help`、退出码都依赖 `help.toml` 与 `Program` 里那一个 switch。
