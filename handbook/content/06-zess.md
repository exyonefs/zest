+++
title = "第 6 章 Zess 样式编译器"
+++

# 第 6 章 Zess 样式编译器

**写给**：主题作者，以及要扩展样式语法的维护者。
**代码**：`src/Zest.Zess/**`（16 个文件，独立 NuGet 包）。
**位置**：Zess 是 CSS 的**超集**，不是「另一门 CSS」。合法 CSS 基本都能直接过，只有少数关键字会被规范化。

---

## 6.1 公开 API

```fsharp
module Zess                                                // Zess.fs

/// 文本 → CSS（无路径上下文，用于内存场景 / zest zess 单文件）
let processText (content: string) : string                 // :221

/// 文本 → CSS；basePath 用于解析 @use 的相对路径（构建期用这个）
let processTextWithBase (basePath: string) (content: string) : string   // :240

/// 文本 → CSS + source map JSON
let processTextWithMap (basePath: string) (content: string) : string * string   // :253

/// 文件 → CSS（自动带 basePath）
let processFile (path: string) : string                     // :266

/// 文件 → 目标文件（自动建目录，写 CSS 与可选 .map）
let processFileTo (sourcePath: string) (targetPath: string) : unit   // :285

let clearCaches () : unit                                  // :305
```

**出错怎么办**：

- 解析期出问题，`eprintfn "Zess parse error: ..."` 之后跳过该行；
- 求值期任何异常都会被捕获，最终输出一段 `/* Zess ERROR: ... */` 注释，而不是抛给构建（`Engine.fs:206-218`）。

→ 所以「构建成功，但 CSS 里多了一段注释」，就是样式编译失败却没拦住构建。

---

## 6.2 编译管线

```
源码
 ├─ CoreParser.extractVars / extractImports      @use / @import → 模块树
 ├─ 递归解析被 @use 的文件（Modules.resolveImports）
 ├─ 语法模式判定（Parser.selectMode）
 ├─ 各文件 parse → ZessNode list
 ├─ 合并变量（用户覆盖导入；`!default` 只在未定义时生效）
 ├─ 解析 AST 常量值（导入文件里可引用的变量）
 ├─ AST 合并（导入在前、用户在后 → 用户可覆盖）
 └─ CssWriter.compile → CSS (+ source map)
```

三个关键点（`Engine.fs:54-158`）：

- **导入的 AST 先写，用户的 AST 后写**，同名选择器自然由用户覆盖。这也是「可覆写的工具类库」能成立的原因。
- 变量解析是**多轮固定点**（`Evaluator.resolveValue`，最多 8 轮）。链式引用能解开，互相引用的变量也会在有界次数内停下。
- 声明值在**输出时**才解析（`CssWriter.fs:389`），所以循环体里可以引用循环变量。

---

## 6.3 三种语法模式

`Parser.selectMode`（`Parsing/Parser.fs`）看的是**整份源码的特征**，不做逐行混合：

| 模式 | 判定 | 特征 |
| --- | --- | --- |
| `BraceMode` | 存在 `{` | 标准 SCSS 风格 |
| `BracketMode` | 出现 `[` 作为规则块 | 单行规则：`h1 [ font-size: 2rem; ]` |
| `IndentMode` | 默认 | 缩进敏感，无花括号 |

Bracket 模式会先被 `BraceParser` 规范成花括号形式，再走同一套解析器，所以两种花括号语法共享后面所有逻辑。

### 示例（三种写法等价）

```zess
// ① 花括号
.card {
  padding: 16px;
  &:hover { color: red; }
}
```

```zess
// ② 方括号（starter 使用）
let gap = 16px
.card [ padding: gap; ]
.card:hover  [ color: red; ]
```

```zess
// ③ 缩进
.card
  padding: 16px
  &:hover
    color: red
```

---

## 6.4 语言特性

### 变量

```zess
$brand: #0d6efd;          // SCSS 风格
$brand: #000 !default;    // 未定义时才生效
let gap = 16px            // F# 风格（方括号/缩进模式下更自然）
```

引用可以写 `$brand`，也可以写裸名 `brand`，`resolvePass` 两种都认（`Evaluator.fs`）。链式引用最多 8 轮。

### 规则、嵌套、父选择器

```zess
.card {
  padding: gap;
  &__title { font-weight: 700; }     // BEM：&__title
  &:hover  { opacity: .9; }          // & 展开父选择器
  .dark & { background: #000; }      // & 出现在任意位置
}
```

### 数学与颜色

`MathEvaluator` 管 `+ - * /`、括号与单位，`ColorPipeline` 管颜色函数（`lighten`、`darken`、`mix`、`rgba` 等）。两者都在**值解析阶段**执行，因此能出现在任何声明值里：`width: 100% - gap * 2`。

### 控制流

```zess
@if $theme == "dark" { ... } @else if $theme == "light" { ... } @else { ... }
@each $name, $color in $palette { .text-#{$name} { color: $color; } }
@for $i from 1 through 4 { .mt-#{$i} { margin-top: #{$i * 4}px; } }
```

- `@each` 认列表与 map 两种形态（`CssWriter.fs:414-426`）。
- 循环变量替换作用在**选择器、声明、嵌套节点**三处（`substituteNodeVars`，`CssWriter.fs:202`）。
- 每次迭代的结果都会缓存（`cacheStore`，`CssWriter.fs:332`），大循环不会重复求值。

### mixin

```zess
@mixin button($bg, $fg: #fff) {
  background: $bg;
  color: $fg;
  @content;                    // 插入调用方内容
}
.btn { @include button(#0d6dfd) { border: 0; } }
```

`@include` 在 `CssWriter.fs:223-260` 展开：参数名换成实参值（没给就用默认值）后替换进 mixin 体，`@content` 注入调用方的块。

### 继承与复用

```zess
.btn-base { padding: 8px 16px; border-radius: 6px; }
.btn { @extend .btn-base; color: #fff; }
```

`@extend` 把目标选择器追加进被继承规则的语义组，输出为并列选择器。

### 导出 CSS 变量

```zess
@export $brand;        // → :root { --brand: #0d6efd; }
@export $brand as --color-brand;
```

`@export` 把 Zess 里算好的值写成 CSS 自定义属性。这样运行时无论是 CSS、内联样式还是 JS，都能像普通变量一样读到它。

### 响应式快捷标签

`@sm` / `@md` / `@lg` / `@xl` 等断点简写会展开成 `@media (min-width: ...)`，阈值见 `BuiltinStyles.fs` 的断点表。完整形式照样能写：

```zess
@media (max-width: 640px) { .nav { display: none; } }
```

### 容错指令

| 指令 | 行为 |
| --- | --- |
| `@warn "msg"` | 打印到 stderr，继续编译 |
| `@error "msg"` / `@debug` | 打印并终止当前文件（输出 `/* Zess ERROR */`） |

### 其它

- `@use "zest:..."` / `@import "..."`：模块导入（见 6.5）。
- `@charset`、`@font-face`、`@keyframes`、`@supports`、`@page`、`@layer`、`@container` 等 at-rule 原样透传，未知 at-rule 也不报错。

---

## 6.5 内置模块（`@use "zest:..."`）

`UseResolver.fs:18-50` 定义了内置命名空间。**没有隐式自动注入**：不写 `@use`，就不会生成对应的工具类。

| 模块 | 内容 |
| --- | --- |
| `zest:utilities` | 组合工具类（默认打包的一组，见 `BuiltinStyles.utilities`） |
| `zest:reset` | 基础重置 |
| `zest:palette` / `zest:colors` | 调色板变量 + `text-*`/`bg-*` 工具类 |
| `zest:layout` / `zest:layout-mixins` | 容器/栅格与对应 mixin |
| `zest:animations` | 常用关键帧与动画类 |
| `zest:gradients` | 渐变工具类 |
| `zest:filters` | `blur`/`grayscale` 等滤镜工具类 |
| `zest:composition` | 流式布局组合器 |
| `zest:all` | 以上全部 |

```zess
@use "zest:palette"
@use "zest:utilities"
```

解析顺序（`UseResolver`）：

1. `zest:` 前缀 → 内置，不读盘；
2. 相对路径 → 相对**当前文件所在目录**（也就是 `processTextWithBase` 的 `basePath`）；
3. 绝对路径不做限制，但 `Cache` 会记录依赖，文件一改就触发重编译。

`@use` 的命名空间与变量可见性由 `Modules.fs` 处理；导入文件里的 `!default` 变量不会覆盖用户已经定义的同名变量。

---

## 6.6 输出与优化

最后生成文本的是 `CssWriter`（`Rendering/CssWriter.fs`）：

| 能力 | 说明 | 位置 |
| --- | --- | --- |
| 选择器缓存 | `classCache` 缓存已拼好的类名 | `:117` |
| 厂商前缀 | `prefixMap` 按属性补 `-webkit-` 等 | `:62` |
| 值规范化 | `letter-spacing: none` → `normal`（`Evaluator.normalizePropertyValue`） | `Evaluator.fs:432` |
| 压缩 | `minify` 选项（`zest zess --minify` 走此路径） | `Engine` 参数 |
| Source map | `processTextWithMap` 返回 `(css, mapJson)` | `Engine.fs:253` |

`processFileTo` 会在目标文件旁写 `xxx.css.map`，并在 CSS 末尾追加 `/*# sourceMappingURL=xxx.css.map */`。

---

## 6.7 缓存

三层（模块注释 `Cache.fs:1-12`）：

| 层 | 键 | 失效条件 |
| --- | --- | --- |
| `resultCache` | 源码 FNV-1a 哈希（上限 2048 条） | 源码变化 |
| `parseCache` | 同上 | 源码变化 |
| 文件级缓存（`assets/.zess-cache.log`） | 路径 | `mtime` + `SHA-256` 不一致，或**任一依赖文件**变了 |

`AssetWriter.copyAssets` 靠 `Cache` 判断「能不能跳过编译」；`zest clean` 会删掉 `.zess-cache.log`。

> 文件级缓存记了依赖，所以改 `_vars.zess` 会让所有 `@use` 它的样式重新编译。别手动删缓存条目，直接 `zest clean --cache`。

---

## 6.8 在构建中的位置

`AssetWriter.copyAssets`（`Build/AssetWriter.fs`）遍历 `assets/`：

- `*.zess`（非 `_` 前缀）→ `Zess.processFileTo` → 输出同名 `.css`；
- `_*.zess` → 只作为 partial 被 `@use`，本身不产出；
- **没有**资产指纹功能（`[build] cache_busting` 已删除）。需要的话，在 `_finalize.fsx` 里用 `rewriteFiles` 自己加 `?v=…`。

也可以单独跑：

```bash
zest zess assets/css/style.zess -o dist/style.css --map
```

---

## 6.9 注意事项

1. **语法模式按整文件判定**，别在同一个文件里混用花括号和纯缩进。
2. **只有 `@else if`，没有 `@elseif`**（这点与 Zeta 不同）。
3. **错误不阻断构建**，失败的表现是 CSS 里多出 `/* Zess ERROR: ... */`。
4. **`!default` 的语义是「未定义才赋值」**，导入顺序决定最终值。先 `@use` 工具库、后写自己的变量，才能覆盖。
5. **`@extend` 只作用于当前文件已解析的规则**，跨文件 `@extend` 可能因为合并顺序而失效。
6. **`@export` 后面跟的是 CSS 变量名**，不要带 `$`。
7. **裸名变量解析发生在输出阶段**，所以 `content: "brand"` 这样的字符串字面量可能被当成变量；必要时加引号或换个写法。
