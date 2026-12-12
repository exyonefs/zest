namespace Zest.Compiler.Rendering
open System
open System.Collections.Generic
open System.Net
open System.Text
open System.Text.RegularExpressions
open Zest.Compiler.Model
// ============================================================
// Page Computation Expression — Enhanced DSL
// ============================================================

type PageBuilder () =
    // ── Implicit yield core methods ────────────────────────────────
    /// Implicit yield for a body that starts with a custom operation (for
    /// example `page { djot "…" }`); custom operations carry their own state.
    member _.Yield(()) : ContentPage = ContentPage.empty

    /// Implicit yield: a single HtmlNode is automatically appended as content.
    member _.Yield(node: HtmlNode) : ContentPage =
        { ContentPage.empty with ContentNodes = [node] }

    /// Implicit yield: a list of HtmlNode is set as content directly.
    member _.Yield(nodes: HtmlNode list) : ContentPage =
        { ContentPage.empty with ContentNodes = nodes }

    /// Implicit yield from a string. A `.zest.fsx` writes markup, and every
    /// `Zest.Markup.Dsl` helper returns an HTML string, so a bare string is
    /// appended as a `Raw` node rather than escaped as text — `page { div [] [] }`
    /// has to mean the element, not `&lt;div&gt;`.
    member _.Yield(text: string) : ContentPage =
        { ContentPage.empty with ContentNodes = [Raw text] }

    /// Combine two page states by concatenating their content nodes.
    member _.Combine(a: ContentPage, b: ContentPage) : ContentPage =
        { a with ContentNodes = a.ContentNodes @ b.ContentNodes }

    /// Delay evaluation for proper computation expression semantics.
    member _.Delay(f: unit -> ContentPage) : ContentPage = f ()

    /// Zero: empty page state (used for empty branches).
    member _.Zero() : ContentPage = ContentPage.empty

    /// For: enables `for x in items do expr` inside the page CE.
    member _.For(items: 'a seq, f: 'a -> ContentPage) : ContentPage =
        let results = items |> Seq.map f |> Seq.toList
        let merged =
            results
            |> List.fold (fun acc p -> { acc with ContentNodes = acc.ContentNodes @ p.ContentNodes }) ContentPage.empty
        merged

    /// TryWith: try/catch error handling inside the page CE.
    member _.TryWith(body: unit -> ContentPage, handler: exn -> ContentPage) : ContentPage =
        try body ()
        with ex ->
            handler ex

    /// TryFinally: try/finally inside the page CE.
    member _.TryFinally(body: unit -> ContentPage, compensation: unit -> unit) : ContentPage =
        try body ()
        finally compensation ()

    /// Using: resource management inside the page CE.
    member _.Using(resource: 'T :> IDisposable, body: 'T -> ContentPage) : ContentPage =
        try body resource
        finally
            match box resource with
            | null -> ()
            | _ -> resource.Dispose()

    member _.Run(state: ContentPage) = { state with Content = state.ContentNodes |> HtmlWriter.render }

    // ── Page metadata operations ──────────────────────────────────
    [<CustomOperation "layout">]
    member _.Layout(s: ContentPage, v)    = { s with Layout = Some v }
    [<CustomOperation "title">]
    member _.Title(s: ContentPage, v)     = { s with Title = v }
    [<CustomOperation "permalink">]
    member _.Permalink(s: ContentPage, v) = { s with Permalink = Some v; Url = v }
    [<CustomOperation "slug">]
    member _.Slug(s: ContentPage, v)      = { s with Slug = v }
    [<CustomOperation "tags">]
    member _.Tags(s: ContentPage, v)      = { s with Tags = v }
    [<CustomOperation "tag">]
    member _.Tag(s: ContentPage, v)       = { s with Tags = v :: s.Tags }
    [<CustomOperation "date">]
    member _.Date(s: ContentPage, v)      = { s with Date = Some v }
    [<CustomOperation "description">]
    member _.Description(s: ContentPage, v) =
        let d = Dictionary<string, obj>()
        for kv in s.Data do d.[kv.Key] <- kv.Value
        d.["description"] <- box v
        { s with Data = d }
    [<CustomOperation "data">]
    member _.Data(s: ContentPage, key, value : obj) =
        let d = Dictionary<string, obj>()
        for kv in s.Data do d.[kv.Key] <- kv.Value
        d.[key] <- value
        { s with Data = d }

    // ── Content operations ────────────────────────────────────────
    [<CustomOperation "content">]
    member _.Content(s: ContentPage, nodes : HtmlNode list) =
        { s with ContentNodes = nodes }

    // ── Append content (for incremental content building) ─────────
    [<CustomOperation "append">]
    member _.Append(s: ContentPage, nodes : HtmlNode list) =
        { s with ContentNodes = s.ContentNodes @ nodes }

    // ── Prepend content ───────────────────────────────────────────
    [<CustomOperation "prepend">]
    member _.Prepend(s: ContentPage, nodes : HtmlNode list) =
        { s with ContentNodes = nodes @ s.ContentNodes }

    // ── Conditional content (if/then/else in CE) ──────────────────
    [<CustomOperation "if_content">]
    member _.IfContent(s: ContentPage, cond: bool, nodes: HtmlNode list) =
        if cond then
            { s with ContentNodes = s.ContentNodes @ nodes }
        else s

    // ── Switch/match content (pattern-match style) ────────────────
    [<CustomOperation "match_content">]
    member _.MatchContent(s: ContentPage, cases: (bool * HtmlNode list) list) =
        let matched = cases |> List.tryFind (fun (c, _) -> c)
        match matched with
        | Some(_, nodes) -> { s with ContentNodes = s.ContentNodes @ nodes }
        | None -> s

    // ── For-each content (list comprehension in CE) ───────────────
    [<CustomOperation "for_each">]
    member _.ForEach(s: ContentPage, items: 'a list, render: 'a -> HtmlNode) =
        let nodes = items |> List.map render
        { s with ContentNodes = s.ContentNodes @ nodes }

    // ── Set page data from a map ──────────────────────────────────
    [<CustomOperation "data_from">]
    member _.DataFrom(s: ContentPage, pairs: (string * obj) list) =
        let d = Dictionary<string, obj>()
        for kv in s.Data do d.[kv.Key] <- kv.Value
        for (k, v) in pairs do d.[k] <- v
        { s with Data = d }

    // ── Override output path ──────────────────────────────────────
    [<CustomOperation "output">]
    member _.Output(s: ContentPage, path: string) =
        { s with OutputPath = path }

    // ── Set source path (for programmatic pages) ──────────────────
    [<CustomOperation "source">]
    member _.Source(s: ContentPage, path: string) =
        { s with SourcePath = path }

    // ── Author metadata ───────────────────────────────────────────
    [<CustomOperation "author">]
    member _.Author(s: ContentPage, v: string) =
        let d = Dictionary<string, obj>()
        for kv in s.Data do d.[kv.Key] <- kv.Value
        d.["author"] <- box v
        { s with Data = d }

    // ── Category metadata ─────────────────────────────────────────
    [<CustomOperation "category">]
    member _.Category(s: ContentPage, v: string) =
        let d = Dictionary<string, obj>()
        for kv in s.Data do d.[kv.Key] <- kv.Value
        d.["category"] <- box v
        { s with Data = d }

    // ── Thumbnail image URL ───────────────────────────────────────
    [<CustomOperation "thumbnail">]
    member _.Thumbnail(s: ContentPage, v: string) =
        let d = Dictionary<string, obj>()
        for kv in s.Data do d.[kv.Key] <- kv.Value
        d.["thumbnail"] <- box v
        { s with Data = d }

    // ── Redirect from URL (for alias/redirect pages) ──────────────
    [<CustomOperation "redirect_from">]
    member _.RedirectFrom(s: ContentPage, v: string) =
        let d = Dictionary<string, obj>()
        for kv in s.Data do d.[kv.Key] <- kv.Value
        d.["redirect_from"] <- box v
        { s with Data = d }

    // ══════════════════════════════════════════════════════════════
    // ── NEW: Syntactic sugar custom operations ────────────────────
    // ══════════════════════════════════════════════════════════════

    // ── when': shorthand conditional content append ───────────────
    /// Append content only when a condition is true.
    /// Syntax sugar for `if_content`.
    /// Usage: `when' (isPublished) [ h1 [text "Published"] ]`
    [<CustomOperation "when'">]
    member _.When(s: ContentPage, cond: bool, nodes: HtmlNode list) =
        if cond then { s with ContentNodes = s.ContentNodes @ nodes }
        else s

    // ── unless: negative conditional content append ───────────────
    /// Append content only when a condition is false (negated `when'`).
    /// Usage: `unless (isDraft) [ p [text "Public post"] ]`
    [<CustomOperation "unless">]
    member _.Unless(s: ContentPage, cond: bool, nodes: HtmlNode list) =
        if not cond then { s with ContentNodes = s.ContentNodes @ nodes }
        else s

    // ── choose_content: inline ternary for content ────────────────
    /// Choose between two content branches based on a condition.
    /// Usage: `choose_content (hasImage) [ img "a.jpg" "alt" ] [ text "No image" ]`
    [<CustomOperation "choose_content">]
    member _.ChooseContent(s: ContentPage, cond: bool, ifTrue: HtmlNode list, ifFalse: HtmlNode list) =
        let nodes = if cond then ifTrue else ifFalse
        { s with ContentNodes = s.ContentNodes @ nodes }

    // ── for_pages: iterate over site pages ────────────────────────
    /// Render content for each page in a list using a template function.
    /// Usage: `for_pages (recent_pages 5) (fun p -> li [a p.url [text p.title]])`
    [<CustomOperation "for_pages">]
    member _.ForPages(s: ContentPage, pages: 'a list, render: 'a -> HtmlNode) =
        let nodes = pages |> List.map render
        { s with ContentNodes = s.ContentNodes @ nodes }

    // ── for_range: iterate over an integer range ──────────────────
    /// Render content for each integer in a range.
    /// Usage: `for_range 1 5 (fun i -> li [text (string i)])`
    [<CustomOperation "for_range">]
    member _.ForRange(s: ContentPage, start: int, endInclusive: int, render: int -> HtmlNode) =
        let nodes = [start..endInclusive] |> List.map render
        { s with ContentNodes = s.ContentNodes @ nodes }

    // ── repeat: repeat a node N times ─────────────────────────────
    /// Repeat the same content N times.
    /// Usage: `repeat 3 [ br () ]`
    [<CustomOperation "repeat">]
    member _.Repeat(s: ContentPage, count: int, nodes: HtmlNode list) =
        let repeated = [1..count] |> List.collect (fun _ -> nodes)
        { s with ContentNodes = s.ContentNodes @ repeated }

    // ── spaced: insert separator between content items ────────────
    /// Append content items interspersed with a separator node.
    /// Usage: `spaced (hr ()) [ p [text "A"]; p [text "B"] ]`
    [<CustomOperation "spaced">]
    member _.Spaced(s: ContentPage, sep: HtmlNode, items: HtmlNode list) =
        // `List.tail` throws on an empty list; an empty item list simply adds
        // nothing.
        let spaced =
            match items with
            | [] -> []
            | _ -> items |> List.collect (fun n -> [sep; n]) |> List.tail
        { s with ContentNodes = s.ContentNodes @ spaced }

    // ── raw / raw_html: inject raw HTML string ────────────────────
    /// Inject raw (unescaped) HTML string as content.
    /// Usage: `raw "<p>already rendered</p>"`
    [<CustomOperation "raw">]
    member _.Raw(s: ContentPage, html: string) =
        { s with ContentNodes = s.ContentNodes @ [Authoring.raw html] }

    /// Alias for `raw`, retained for existing templates.
    [<CustomOperation "raw_html">]
    member this.RawHtml(s: ContentPage, html: string) = this.Raw(s, html)

    // ── css: inject a <style> block ───────────────────────────────
    /// Inject a CSS style block.
    /// Usage: `css ".hero { color: red }"`
    [<CustomOperation "css">]
    member _.Css(s: ContentPage, cssText: string) =
        { s with ContentNodes = s.ContentNodes @ [Element("style", [], [Raw cssText])] }

    // ── js / javascript: inject a <script> block ──────────────────
    /// Inject a JavaScript block, dedented and escaped by the shared helper.
    /// Usage: `js "console.log('loaded')"`
    [<CustomOperation "js">]
    member _.Js(s: ContentPage, code: string) =
        { s with ContentNodes = s.ContentNodes @ [Authoring.js code] }

    /// Alias for `js` — full name `javascript` for explicitness.
    [<CustomOperation "javascript">]
    member this.JavaScript(s: ContentPage, code: string) = this.Js(s, code)

    /// Like `js`, but emits `<script type="module">`.
    [<CustomOperation "jsModule">]
    member _.JsModule(s: ContentPage, code: string) =
        { s with ContentNodes = s.ContentNodes @ [Authoring.jsModule code] }

    // ── md / markdown: inject Markdown rendered to HTML ───────────
    /// Inject Markdown content, dedented and rendered by the shared helper.
    /// Usage: `md """# Hello\n\nWorld"""`
    [<CustomOperation "md">]
    member _.Md(s: ContentPage, mdText: string) =
        { s with ContentNodes = s.ContentNodes @ [Authoring.md mdText] }

    /// Alias for `md` — full name `markdown` for explicitness.
    [<CustomOperation "markdown">]
    member this.Markdown(s: ContentPage, mdText: string) = this.Md(s, mdText)

    // ── djot: inject Djot rendered to HTML ──────────────────────
    /// Inject Djot content, dedented and rendered by the shared helper.
    /// Usage: `djot """# Hello\n\n_World_"""`
    [<CustomOperation "djot">]
    member _.Djot(s: ContentPage, djotText: string) =
        { s with ContentNodes = s.ContentNodes @ [Authoring.djot djotText] }

    // ── zess: inject a compiled Zess style block ─────────────────
    /// Compile a Zess snippet and inject it as a `<style>` block.
    /// Usage: `zess """let c = #112233\n.a { color: $c; }"""`
    [<CustomOperation "zess">]
    member _.Zess(s: ContentPage, zessSource: string) =
        { s with ContentNodes = s.ContentNodes @ [Authoring.zess zessSource] }

/// Partial view builder — render a reusable template fragment.
/// Usage: `partial "card" { divC "card" [...] }`
type PartialBuilder(name: string) =
    member _.Yield _ = ([] : HtmlNode list)
    member _.Run(nodes: HtmlNode list) =
        Element("div", ["data-partial", name], nodes)

/// Match expression builder — pattern-match style content rendering.
type MatchBuilder<'T>() =
    member _.Yield _ = ([] : (bool * HtmlNode list) list)
    [<CustomOperation "when'">]
    member _.When(state: (bool * HtmlNode list) list, cond: 'T -> bool, nodes: HtmlNode list) =
        state @ [(true, nodes)]  // placeholder; actual eval deferred
    member _.Run(cases: (bool * HtmlNode list) list) =
        cases |> List.tryFind fst |> Option.map snd |> Option.defaultValue []

module PageBuilder =
    /// Computation expression entry point: `page { title "..."; content [...] }`.
    let page = PageBuilder()
