namespace Zest.Markup

open System
open System.Text.RegularExpressions
open Tomlyn
open Tomlyn.Model

// ============================================================
// Values — Control flow, string interp, collections, math
// ============================================================

module Values =
    open Dsl

    // ── Control flow helpers ─────────────────────────────────────

    let switchStr (value: string) (cases: (string * string) list) (defaultCase: string) =
        cases
        |> List.tryFind (fun (v, _) -> v = value)
        |> Option.map snd
        |> Option.defaultValue defaultCase

    let condStr (cases: (bool * string) list) (fallback: string) =
        cases |> List.tryFind fst |> Option.map snd |> Option.defaultValue fallback

    let chainCond (conditions: (bool * string) list) (fallback: string) =
        conditions |> List.tryFind fst |> Option.map snd |> Option.defaultValue fallback

    let choose (cond: bool) (ifTrue: string) (ifFalse: string) =
        if cond then ifTrue else ifFalse

    // ── String interpolation ─────────────────────────────────────

    let interp (template: string) (vars: (string * string) list) =
        let dict = dict vars
        Regex.Replace(
            template,
            @"\{(\w+)\}",
            fun m ->
                match dict.TryGetValue(m.Groups.[1].Value) with
                | true, v -> v
                | _ -> m.Value
        )

    let interpSafe (template: string) (vars: (string * string) list) =
        let dict = dict vars
        Regex.Replace(
            template,
            @"\{(\w+)\}",
            fun m ->
                match dict.TryGetValue(m.Groups.[1].Value) with
                | true, v -> htmlEncode v
                | _ -> m.Value
        )

    // ── Collection helpers ───────────────────────────────────────

    let takeN (n: int) (items: string list) = items |> List.truncate n

    let skipN (n: int) (items: string list) =
        items |> List.skip (min n items.Length)

    let filterBy (pred: string -> bool) (items: string list) =
        items |> List.filter pred

    let mapBy (f: string -> string) (items: string list) =
        items |> List.map f

    let groupBy (keyFn: string -> string) (items: string list) =
        items
        |> List.groupBy keyFn
        |> List.map (fun (k, g) -> k, List.ofSeq g)

    // `chunk` lives in DslSugar alone — it is generic ('a list) and tolerant of
    // size <= 0, so scripts use the bare name without opening `Values`.

    let intersperseStr (sep: string) (items: string list) =
        items |> List.collect (fun x -> [sep; x]) |> List.tail

    let zipLists (a: string list) (b: string list) = List.zip a b

    // ── Math helpers ─────────────────────────────────────────────

    let sum (items: int list) = items |> List.sum

    let avg (items: int list) =
        if items.IsEmpty then 0
        else (items |> List.sum) / items.Length

    let minVal (items: int list) = items |> List.min
    let maxVal (items: int list) = items |> List.max

    // ── File I/O helpers ─────────────────────────────────────────
    // Thin wrappers so FSI scripts can read/write files without opening
    // System.IO explicitly.

    /// Read all text from a file path. Returns "" if the file is missing.
    let readAllText (path: string) =
        if IO.File.Exists path then IO.File.ReadAllText(path) else ""

    /// Write text to a file path, creating parent directories as needed.
    let writeAllText (path: string) (content: string) =
        let dir = IO.Path.GetDirectoryName(path)
        if not (String.IsNullOrEmpty dir) then IO.Directory.CreateDirectory(dir) |> ignore
        IO.File.WriteAllText(path, content)

    /// Read all lines from a file. Returns empty list if missing.
    let readAllLines (path: string) =
        if IO.File.Exists path then IO.File.ReadAllLines(path) |> List.ofArray else []

    // ── Config loaders ───────────────────────────────────────────

    /// Parse a flat YAML mapping (key: value per line) into a Map.
    /// Handles the common frontmatter shape; nested mappings are flattened
    /// with dotted keys (e.g. `author:\n  name: x` → "author.name" → "x").
    let parseYaml (text: string) : Map<string, string> =
        let lines = text.Split('\n') |> Array.map (fun l -> l.TrimEnd('\r'))
        let result = ResizeArray<string * string>()
        let mutable prefixStack : (string * int) list = []
        for raw in lines do
            if raw.TrimStart().StartsWith("#") || String.IsNullOrWhiteSpace raw then () else
            // Leading-space count = indentation depth (cheap, allocation-free).
            let indent = raw.Length - raw.TrimStart(' ').Length
            // pop stack entries deeper than current indent
            while prefixStack.Length > 0 && (snd prefixStack.[0]) >= indent do
                prefixStack <- prefixStack.Tail
            let line = raw.Trim()
            let colon = line.IndexOf(':')
            if colon < 0 then () else
            let key = line.[..colon-1].Trim()
            let rest = line.[colon+1..].Trim().Trim('"', '\'')
            let fullKey =
                if prefixStack.IsEmpty then key
                else (fst prefixStack.[0]) + "." + key
            if rest = "" then
                // begins a nested block
                prefixStack <- (fullKey, indent) :: prefixStack
            else
                result.Add(fullKey, rest)
        Map.ofSeq result

    /// Load a YAML file into a Map<string, string>.
    let loadYaml (path: string) = readAllText path |> parseYaml

    /// Parse a TOML document into a Map<string, string> using Tomlyn.
    /// Nested tables are flattened to dotted keys.
    let parseToml (text: string) : Map<string, string> =
        let result = ResizeArray<string * string>()
        let rec walk (prefix: string) (tbl: TomlTable) =
            for kv in tbl do
                let key = if prefix = "" then kv.Key else prefix + "." + kv.Key
                match kv.Value with
                | :? TomlTable as nested -> walk key nested
                | :? TomlArray as arr ->
                    let vals = arr |> Seq.map (fun v -> v.ToString()) |> String.concat ","
                    result.Add(key, vals)
                | v -> result.Add(key, v.ToString())
        let model = Toml.ToModel(text)
        walk "" model
        Map.ofSeq result

    /// Load a TOML file into a Map<string, string>.
    let loadToml (path: string) = readAllText path |> parseToml

    /// Get a value from a Map with a default.
    let configGet (key: string) (defaultValue: string) (cfg: Map<string, string>) =
        match cfg.TryFind key with Some v -> v | None -> defaultValue

    // ── Inline content: raw / md / markdown / djot / zess / js ───
    // The string DSL returns plain strings that drop into `render [ ... ]`.
    // Every helper delegates to Zest.Compiler.Rendering.Authoring, the single
    // implementation also used by the HtmlNode helpers and the `page { }` CE,
    // so dedent, Markdown rendering and script escaping cannot drift apart.

    let private renderInline (node: Zest.Compiler.Model.HtmlNode) : string =
        Zest.Compiler.Rendering.HtmlWriter.renderNode node

    /// Strip common leading whitespace from a triple-quoted string. Alias of
    /// the shared helper, so string and node DSLs apply the same rule.
    let dedent (text: string) : string =
        Zest.Compiler.Rendering.Authoring.dedent text

    /// Render an inline Markdown string to an HTML string, dedented first so
    /// indented triple-quoted bodies keep working.
    let md (markdownText: string) : string =
        renderInline (Zest.Compiler.Rendering.Authoring.md markdownText)

    /// Alias for `md` — full name `markdown` for explicitness/readability.
    let markdown (markdownText: string) : string = md markdownText

    /// Alias for `md` — dedent is now built in, so both names behave the same.
    let mdDedent (markdownText: string) : string = md markdownText

    /// Render an inline Djot string to an HTML string, dedented first.
    let djot (djotText: string) : string =
        renderInline (Zest.Compiler.Rendering.Authoring.djot djotText)

    /// Compile an inline Zess snippet and return a `<style>` block string.
    /// The source is dedented first, matching `md` and `djot`.
    let zess (zessSource: string) : string =
        renderInline (Zest.Compiler.Rendering.Authoring.zess zessSource)

    /// Embed an inline JavaScript block as `<script>…</script>`, dedented and
    /// passed through the shared `jsSafe` escape. Use `jsonBlock` for typed
    /// data injection.
    let js (code: string) : string =
        renderInline (Zest.Compiler.Rendering.Authoring.js code)

    /// Alias for `js` — full name `javascript` for explicitness/readability.
    let javascript (code: string) : string = js code

    /// Like `js`, but emits `<script type="module">` for ES module scripts.
    let jsModule (code: string) : string =
        renderInline (Zest.Compiler.Rendering.Authoring.jsModule code)

    // ── Data injection (L3) ─────────────────────────────────────
    // F# computes typed data; the client consumes it as JSON. Avoids the
    /// error-prone `sprintf "var x = %d" n` string-concatenation pattern.

    /// Inject F#-computed data as a JSON literal consumed by client-side JS.
    /// Emits `<script>window.NAME = JSON</script>` where JSON is produced by
    /// `System.Text.Json` (handles all string escaping) and then run through
    /// `jsSafe` so `</`, U+2028 and U+2029 — which would prematurely terminate
    /// the `<script>` block — are neutralised. Client code reads
    /// `window.NAME`. This is the type-safe alternative to F# string-built JS.
    let jsonBlock (name: string) (data: obj) : string =
        let json =
            System.Text.Json.JsonSerializer.Serialize(data)
            |> jsSafe
        sprintf "<script>window.%s = %s</script>" name json
