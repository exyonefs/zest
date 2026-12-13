+++
title = "第 11 章 配置全表：_config.toml"
+++

# 第 11 章 配置全表：`_config.toml`

**写给**：部署和运维站点的人，以及要查「这个键为什么没生效」的人。
**代码**：`src/Zest.Cli/Config/ConfigLoader.cs`（唯一的解析器）加上 `src/Zest.Compiler/Model/SiteConfig.fs`（默认值、校验、派生属性）。
**一条判据**：`SiteConfig` 是**唯一的下游视图**，引擎只认这个 record，不认 TOML。所以「配置键是否生效」等价于「`SiteConfig` 的字段有没有人读」。

---

## 11.1 加载流程与生效时机

```
RootFinder 找到 _config.toml 所在目录（第 2 章）
  → ConfigLoader.Load(path)                     // :36-82，按 (path, mtime) 缓存
      → Parse(site, build, pagination, …)       // :101-141
  → SiteConfigValidation.validate               // SiteConfig.fs:191-217，一次报全部错误
  → SiteConfigValidation.normalize              // :224-227，能夹紧的就夹紧
  → BuildRunner / DevServer 使用
```

- **缓存键是文件路径加写入时间**（`ConfigLoader.cs:60-82`）：同一进程里改文件会重读；`ClearCache`（`:308`）留给测试用。
- **校验消息带键名**（如 `Config key [site] log_level 'warnn' is not one of: …`），而且**一次列全所有问题**，不是报第一个就停（`SiteConfig.fs:177-182` 注释）。
- **`[build] output` 要过路径检查**（`ConfigLoader.cs:151-176`）：必须解析到项目根之内，否则抛 `ConfigException`。原因很实在——`zest clean` 会删这里。
- CLI 参数**后置覆盖**：`-v`/`-q` 覆盖日志级别（`BuildCommand.cs:62`），`serve --port` 覆盖 `dev_server_port`（`ServeCommand.cs:41-43`）。

---

## 11.2 键总表

「状态」一列的含义：✅ 生效；⚠️ 解析进了 `SiteConfig`，但**没有任何消费点**，写了也白写。

### `[site]`

| 键 | 类型 | 默认（`SiteConfig.fs:148-157`） | 生效为 | 状态 |
| --- | --- | --- | --- | --- |
| `title` | string | `"My Zest Site"` | `site.title` | ✅ |
| `url` | string | `"http://localhost:8080"` | `site.base_url`（**末尾 `/` 被裁掉**，`ConfigLoader.cs:108`） | ✅ |
| `description` | string | `"A site built with Zest SSG"` | `site.description` | ✅ |
| `content_dir` | string | `""`（自动：有 `content/` 用它，否则项目根，`SitePaths.fs:67-72`） | 扫描起点 | ✅ |
| `default_layout` | string | `"default"` | 未写 `layout` 的页面 | ✅ |
| `dev_server_port` | int | `8080` | `zest serve` 端口 | ✅ |
| `live_reload_port` | int | `35729` | LiveReload WebSocket | ✅ |
| `version` | string | `"1.0"` | `site.version` | ✅ |
| `author` | string | `""` | `site.author` | ✅ |
| `language` | string | `"en"` | `site.language`；i18n 查找前缀 | ✅ |
| `log_level` | string | `"Info"` | `LogWriter.Configure`；合法值 `Debug`/`Info`/`Warn`/`Error`/`Off`，大小写不敏感 | ✅ |
| `log_to_file` | bool | `false` | 日志落盘 | ✅ |
| `log_timestamps` | bool | `true` | 行首时间戳 | ✅ |

### `[build]`

| 键 | 类型 | 默认 | 生效为 | 状态 |
| --- | --- | --- | --- | --- |
| `output` | string | `"_site"` | 输出根（必须在项目内） | ✅ |
| `parallel` | bool | `true` | `SiteConfig.EnableParallelBuild` → `PagePipeline.parallelOptions`（`:67`），`false` 时各阶段 `MaxDegreeOfParallelism = 1` | ✅ |
| `incremental` | bool | `true` | `BuildRunner.fs:94,213,258`、`PagePipeline.fs:86` | ✅ |
| `finalize_on_error` | bool | `true` | `BuildRunner.fs:274`（有错也跑 `_finalize`） | ✅ |

### `[pagination]`

| 键 | 类型 | 默认 | 说明 | 状态 |
| --- | --- | --- | --- | --- |
| `per_page` | int | `10`（`SiteConfig.fs:171`） | 分页窗口；`// @paginate N` 没写时用它（`PaginationGenerator.fs:289`） | ✅ |

### 根级数组（**不在任何表里**）

| 键 | 类型 | 说明 |
| --- | --- | --- |
| `include` | string[] | 强制纳入，**优先于**自动排除（`SitePaths.fs:145`）。想发布 `README.md` 或 `_foo.md` 时用 |
| `exclude` | string[] | 强制排除（`SitePaths.fs:147`） |

匹配规则（`SitePaths.fs:92-135`）：

- `*` 只在**单个路径段**内匹配，`**` 跨段，`?` 匹配单字符；
- 尾部 `/*` 自动当成 `/**`，意思是「这个目录及其全部内容」；
- **含 `/` 的模式匹配相对路径，不含的匹配文件名**（`README.md` 会命中任意目录下的 `README.md`）；
- 匹配大小写不敏感（`RegexOptions.IgnoreCase`）；
- 一条都没命中，就回到默认规则：路径段以 `_` 或 `.` 开头的一律不发布（`SitePaths.fs:78-86`）。

### `[[taxonomies]]`

```toml
[[taxonomies]]
name = "tag"          # front matter 里的键名
plural = "tags"       # URL 段与目录名
```

- 缺省是 `tag/tags` 加 `category/categories`（`SiteConfig.fs:163`）。
- 消费点在 `TaxonomyGenerator.fs:229`，生成 `/<plural>/` 与 `/<plural>/<term>/`。
- **只要写了一个 `[[taxonomies]]` 数组，默认值就整体被替换**（`ConfigLoader.cs:207-215` 用数组覆盖 `fallback`）。漏写 `category`，分类页就不再生成。
- `name`/`plural` 留空会进校验错误（`SiteConfig.fs:207-211`）。

### `[menu.<name>]`

```toml
[[menu.main]]
label = "Home"
url = "/"
weight = 10
```

- 解析成 `MenuItem(Label, Url, Weight)`，**按 `weight` 升序排好**（`ConfigLoader.cs:228-236`）。
- 注入 globalData 后是 `menu.<name>`，值是一段 **JSON 字符串**（`BuildRunner.fs:125-130`，手工 `sprintf` 拼的），Zeta 侧再解析。
- `label`/`url` 缺失时分别回落 `""` 与 `"#"`；`weight` 不是整数就按 `0`。

### `[[defaults]]`

```toml
[[defaults]]
path = "posts/**"
[defaults.values]
layout = "post"
author = "Zest Team"
```

- 结构是 `PageDefaults(Path, Map<string,string>)`（`ConfigLoader.cs:242-259`），`values` 全部按 **string** 读，数字和日期也一样。
- 消费点在 `PageEvaluator.fs:20-27`，**第一个匹配的模式生效**，不合并多个。
- `path` 为空会进校验错误。

### `[params]`

```toml
[params]
tagline = "static, but F#"

[params.colors]
accent = "#2f6f4e"
```

- 递归转成原生 .NET 类型（`TomlToNative`，`ConfigLoader.cs:284-302`），模板里能写 `site.params.colors.accent`。
- 优先级（`BuildRunner.fs:133-139` 注释）：`_data/params.toml` 低于 `_config.toml [params]`，深度合并，子表只覆盖同名键。
- 同时写进 `params`（对象）和 `params.<key>`（扁平）两种形式（`:160-175`）。

---

## 11.3 Starter 的 `_config.toml`

```toml
[site]
title = "Zest Starter"
description = "A minimal, readable Zest site."

url = "https://example.com"     # 末尾 / 会被裁掉；模板用 site.base_url
language = "en"
```

要点：

- 只写**想改的**键，其余交给默认值（`ConfigLoader` 的 `Str/Int/Bool` 全都带 fallback）。
- `url` 决定所有绝对链接（feed、sitemap、OG、`{{ site.base_url }}{{ page.url }}`），部署前必须改。
- 要用 `include`/`exclude`，**写在文件根级**，不是 `[build]` 里（第 4 章强调过一次，这里再说一遍）。写在 `[build]` 下会被静默忽略。

---

## 11.4 校验规则清单

`SiteConfigValidation.validate`（`SiteConfig.fs:191-217`）可能报这些错：

| 条件 | 消息要点 |
| --- | --- |
| `log_level` 不在 `LogLevel.names` 里 | 列出全部合法值 |
| `dev_server_port` / `live_reload_port` 不在 1–65535 | 报实际值 |
| `[pagination] per_page < 1` | 报实际值 |
| `[build] output` 为空 | 不允许空（另有路径逃逸检查，`ConfigLoader.cs:151-176`） |
| `[[taxonomies]]` 的 `name`/`plural` 为空 | 会生成空 URL 段 |
| `[[defaults]] path` 为空 | 模式无意义 |

`normalize`（`:219-222`）只做一件事：`PaginationPerPage = max 1`。能安全夹紧的就夹紧，报错项保持原样。

---

## 11.5 环境变量与 CLI 覆盖

| 手段 | 覆盖什么 | 位置 |
| --- | --- | --- |
| `zest build -v` / `-q` | 日志级别（`Verbose`/`Quiet`） | `BuildCommand.cs:62` |
| `zest serve --port N` | `dev_server_port` | `ServeCommand.cs:41-43` |
| `_prebuild.fsx` 的 `addGlobal` | 任何 `site.*` / 自定义键（**运行时**，不改 config） | `PrebuildScript.fs:78` |
| `ZEST_CONFIG` 等环境变量 | **不存在** —— 配置只有 `_config.toml` 一处 | `RootFinder`（第 2 章） |

hook 脚本里可以用 `loadEnv`（`ScriptHost.fs:271`）读环境变量，但那属于脚本层，不进 `SiteConfig`。

---

## 11.6 注意事项（常见坑）

1. **`include`/`exclude` 写在 `[build]` 下会被忽略**：解析器只从**根级**读（`ConfigLoader.cs:136-137`）。
2. **`permalink_format` 与 `cache_busting` 已从 `SiteConfig` 删除**。这两个键都曾被解析、被校验，却没有任何消费者，属于「写了以为生效」的死配置。现在记录类型里没有它们，`_config.toml` 里留着也会被静默忽略（加载器不校验未知键）。要改 URL 结构，用 front matter 的 `permalink`；要破缓存，在 `_finalize.fsx` 里用 `rewriteFiles` 自己加 `?v=…`。
3. **`parallel = false` 是真的串行**：`PagePipeline.parallelOptions`（`:67`）把它翻成 `MaxDegreeOfParallelism = 1`，交给每个 `Parallel.ForEach`；默认 `true` 则用调度器上限。写 `false` 会明显变慢，不是空操作。
4. **`[site] url` 的尾斜杠被裁掉了**：模板里拼 `{{ site.base_url }}/x` 就对了，别指望它自带结尾斜杠。
5. **`[[taxonomies]]` 是整体替换**：只要加一条 `[[taxonomies]]` 而没写全，默认的 tag/category 就丢了。
6. **`[[defaults]]` 只取第一个匹配**：多个模式重叠时，写在前面的赢。顺序有含义。
7. **`[params]` 的值类型由 TOML 决定**：`accent = 100` 是 `long`，`accent = "100"` 是 `string`。模板里比较时两边的类型要一致。
8. **`[build] output` 不能指向项目外**：`../dist` 会抛 `ConfigException`（`ConfigLoader.cs:151-176`）。要发布到外部目录，用 CI 脚本搬。
9. **改配置不用重启 `zest serve`**：`ConfigLoader` 按 mtime 重读；但 `SiteConfig` 是**每次构建开始时**取一次，所以配置要到下一次增量构建才生效。
10. **`log_level` 只认 5 个值**：`Debug` / `Info` / `Warn` / `Error` / `Off`（`SiteConfig.fs:59`），解析**大小写不敏感**（`:63`）。写别的（`verbose`、`warning` 之类）会让校验失败并终止构建——`ParsedLogLevel` 为 `None` 就是错误项，不会静默回落。
