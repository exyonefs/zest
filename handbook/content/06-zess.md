+++
title = "第 6 章 Zess 样式编译器"
+++

# 第 6 章 Zess 样式编译器

**写给**：主题作者、Starter 样式维护者，以及扩展 Zess 语法的开发者。
**代码**：`src/Zest.Zess/**`（独立 NuGet 包，无第三方依赖）。

Zess 现在分成两层职责：

- **语言编译**：把变量、混入、嵌套、控制流等 Zess 语法变成 CSS 片段；
- **构建图**：用 `@use` 取定义、`@bundle` 组装 CSS，决定顺序、层、缓存与产物。

CSS 压缩**不属于 Zess**。Zess 永远输出展开后的 CSS，站点构建完成后再由 `Zest.Pipeline.Formatting.minifyCss` 压缩。

---

## 6.1 包结构与编译顺序

目录与 `Zest.Zeta` 使用同一套分层规范：

| 目录 | 职责 |
| --- | --- |
| `Model/` | 公共契约：`ZessBuildOptions`、诊断、产物、资源、统计 |
| `Runtime/` | glob、内容寻址产物库、旧版文件缓存 |
| `Syntax/` | AST：`ZessNode`、`Declaration`、`SourcePos` |
| `Parsing/` | 块解析、表达式扫描、`@use`/`@forward`/`@bundle` 指令扫描 |
| `Evaluation/` | 变量与内建函数、模块接口、片段求值、打包图 |
| `Rendering/` | CSS 写出与旧版行级 source map |
| `Engine.fs` | 构建编排，以及 `ZessBuilder` / `Zess` / `Bundle` 公开入口 |

F# 编译顺序：

```text
Model/ZessTypes
 → Runtime/ZessGlob · ZessArtifactStore
 → Syntax/Ast → Parsing/CoreParser
 → Evaluation/BuiltinFunctions · ColorPipeline · MathEvaluator · Evaluator
 → Parsing/BraceParser · IndentParser · Parser
 → Evaluation/BuiltinStyles · UseResolver · UseModules
 → Runtime/CompilationCache → Rendering/CssWriter
 → Parsing/DirectiveScanner → Evaluation/BundleCompiler
 → Engine.fs
```

旧入口 `Zess.processText` / `processFile` / `processFileTo`、`Bundle.compileDirectory` 仍保留；站点构建已改走新引擎。

---

## 6.2 新构建 API

```fsharp
let options = {
    ZessBuildOptions.Create("assets/css") with
        CacheDirectory = Some ".zest/cache/v2/zess"
        AssetMode = RootRelative
}

let builder = ZessBuilder(options)

let one = builder.BuildFile("assets/css/style.zess")
let many = builder.Build([ "assets/css/style.zess"; "assets/css/admin.zess" ])
let written = builder.BuildTo([ "assets/css/style.zess" ], "_site/assets/css")
```

| 成员 | 行为 |
| --- | --- |
| `BuildFile(path)` | 编译单个入口，返回内存产物 |
| `Build(paths)` | 共享同一次内容缓存的并行多入口构建 |
| `BuildTo(paths, outputDir)` | 先处理资源，再原子替换 CSS；失败入口不覆盖旧产物 |

`ZessBuildOptions`：

| 字段 | 说明 |
| --- | --- |
| `RootDirectory` | 解析路径的根；`@use`/`@bundle` 不允许逃出它 |
| `CacheDirectory` | 可选；跨进程复用的内容寻址片段缓存 |
| `MaxDegreeOfParallelism` | 图发现和入口编译的并行度 |
| `AllowEmptyGlobs` | glob 无匹配时是否允许为空 |
| `AssetMode` | `Preserve` 原样保留 URL；`RootRelative` 解析相对 `url()`、改写为根相对路径并登记资源 |

`ZessBuildResult` 同时给出 `Outputs`、`Diagnostics`、`Stats`、`Elapsed`。诊断使用稳定代码（例如 `ZES1204` 空 glob、`ZES1402` bundle 循环、`ZES1501` 重复打包），源码错误不会变成可发布的 CSS 注释。

`Stats` 故意暴露 `FilesRead`、`FilesParsed`、`FragmentsCompiled`、`FragmentsReused`、`DiskCacheHits`：测试和基准据此证明第二次构建**没有**重新解析或编译。

---

## 6.3 `@use`：只取定义，不输出 CSS

```zess
@use "./_tokens.zess" as t;
@use "./_mixins.zess" as mx with ($radius: 4px);

.card {
  color: $t.color-text;
  @include mx.surface;
}
```

- 模块的顶层 CSS 不会随 `@use` 输出，只有被 `@bundle` 选中时才进入产物；
- 变量通过 `$alias.name` 访问，混入通过 `@include alias.name` 调用；
- 模板块内的变量、混入名会被加上模块前缀，避免多个文件同名互相覆盖；
- `@use ... with ($name: value)` 只能配置目标中声明为 `!default` 的变量，值必须是单行字面量，且只能在模块首次求值前配置；
- `@forward` 转发目标模块的导出，供二次分发使用；
- `@use` / `@forward` 构成循环时报告完整模块链。

模块的依赖关系参与内容键：被导入文件变化后，依赖它的片段不会复用旧结果。

---

## 6.4 `@bundle`：主文件决定最终 CSS

```zess
@bundle "./_tokens.zess" into layer(tokens);
@bundle "./_base.zess" into layer(base);
@bundle "./_layout.zess" into layer(layout);
@bundle "./_components.zess" into layer(components);
```

语法：

```zess
@bundle "<path-or-glob>"
    [except "<glob>" ["<glob>" ...]]
    [into layer(<name>)]
    [repeat]
    [allow-empty];
```

行为：

- 单个文件、glob 和排除模式都相对**声明指令的文件**解析；glob 命中按规范相对路径排序，与文件系统遍历顺序无关；
- 片段递归展开：子片段里的 `@bundle` 先完成，再占据父片段中的位置；
- 同一规范文件在一个产物中只输出一次；重复出现报 `ZES1501`，确实需要两次时写 `repeat`；
- `into layer(name)` 把片段包进 CSS cascade layer，并在产物开头按首次出现顺序输出 `@layer a, b;`；
- 打包循环报 `ZES1402`，并给出引用链；
- `.css` 可以参与排序、分层、URL 改写和压缩（压缩在 Pipeline），不会被当成 Zess 解析；
- CSS `@import` 仍表示浏览器导入，不会自动内联；
- 空匹配默认报错，`allow-empty` 或选项 `AllowEmptyGlobs` 可放行。

`@bundle` 是唯一决定 CSS 归属和顺序的指令；`@use` 不偷偷附带样式，删除一个语言依赖不会改变已有规则数量。

---

## 6.5 模块求值与隔离

`Evaluation/BundleCompiler.fs` 先为“文件 + 配置”分配接口键：

```text
接口键 = hash(引擎版本, 路径, 内容哈希, 配置,
             全部 @use 目标的接口键, 全部 @forward 目标的接口键)
片段键 = hash(引擎版本, 路径, 内容哈希, 自身默认接口键,
             资源模式, 每个 @bundle 目标的片段键)
```

为实际求值模块时：

1. 用配置替换 `$name: ... !default`；
2. 提取本模块变量与 `@mixin` 名，并按接口键生成前缀；
3. 重写本模块的变量引用、混入定义和混入调用；跨模块混入解析到目标前缀；
4. 递归合并依赖的导出，但只把当前文件编译为 CSS 片段；
5. `CssWriter.compileUncached` 生成片段，`@bundle` 占位规则再被已编译子片段替换。

这样既复用了旧的表达式/颜色/数学/混入执行器，又给新构建图提供了模块作用域和稳定的缓存身份。

---

## 6.6 内容寻址缓存与并发

- 文件读取和指令扫描按发现波次并行；独立入口并行编译；
- 同一片段键只编译一次，并发调用等待同一个任务；
- 内存缓存以片段键为身份，可跨多次 `Build` 复用；
- 可选磁盘缓存位于宿主提供的目录，格式带版本和 CSS 摘要；条目损坏、截断或版本不符按未命中处理；
- **失效依据是输入内容哈希**，不是修改时间。同尺寸改写并保留 mtime 仍会得到新键；缓存只是加速层，删除后结果不变；
- `BuildTo` 写 CSS 与资源都使用同目录临时文件加原子替换。

第二遍构建同一内容时 `FragmentsCompiled = 0`、`FilesParsed = 0`；只有计划或键真正变化才重新求值。

---

## 6.7 资源与产物

`AssetMode = RootRelative` 时，片段里的相对 `url()`：

1. 相对声明它的文件解析；
2. 校验目标在 `RootDirectory` 内且存在；
3. 改写为 `/相对根目录` 路径，并把资源登记到片段；
4. 父片段合并子片段的资源清单；
5. `BuildTo` 把资源复制到输出目录下相同相对路径，和 CSS 一起原子写入。

`data:`、绝对 URL、片段引用、`var()` 等不参与改写。缺少资源或越界是构建错误（`ZES1601` / `ZES1602`），不会留下半成品 CSS。

新构建 API 暂不生成 source map；需要映射的旧入口仍可使用 `Zess.processTextWithMap`。新语法尚未实现的编辑器/函数式语言扩展不会在文档里冒充可用功能。

---

## 6.8 压缩边界

Zess **不压缩 CSS**：

- `CssWriter` 不再包含压缩器，也不再响应 `@option minify`；
- `ZessBuildOptions` 没有压缩开关，`BuildTo` 写出展开的 CSS；
- 需要压缩时，站点在 `_finalize.fsx` 调用 `Formatting.minifyCss`，实现位于 `Zest.Pipeline/Formatting/CssFormatting.fs`。

这样压缩规则（空白、自定义属性、URL、字面量保护）只有一份实现，Zess 的输出也是可测试的稳定中间产物。

---

## 6.9 Starter 中的真实用法

Starter 的样式已经拆成定义模块、混入模块和 CSS 片段：

```text
assets/css/
├── style.zess       入口：@use 定义，@bundle 片段，放页面级覆盖
├── _tokens.zess     设计 token；定义 + 可选 :root CSS
├── _mixins.zess     共享声明混入
├── _base.zess       重置与基础排版
├── _layout.zess     页面框架
└── _components.zess 内容组件
```

`style.zess` 不直接堆叠全部规则，只负责层顺序和响应式/打印覆盖；每个片段自己 `@use` 所需定义。构建时只有 `style.zess` 是入口，`_` 开头的文件只作为模块或片段被引用。
