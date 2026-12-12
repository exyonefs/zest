module Zest.Zeta.Tests.ZetaEngineTests

open System
open System.Collections.Generic
open System.IO
open Xunit
open Zest.Zeta
open Zest.Tests.TestSupport

let private context (pairs: (string * obj) list) =
    let bag = Dictionary<string, obj>()
    for key, value in pairs do bag.[key] <- value
    bag :> IDictionary<string, obj>

let private renderWith (engine: Engine) (template: string) (pairs: (string * obj) list) =
    match engine.Render template (context pairs) with
    | Ok html -> html
    | Error error -> failwith (error.ToString())

let private render (template: string) (pairs: (string * obj) list) =
    renderWith (Engine()) template pairs

let private engineWith (files: (string * string) list) =
    let engine = Engine()
    engine.SetLoadFile(fun path ->
        let name = Path.GetFileName path
        match files |> List.tryFind (fun (file, _) -> file = name) with
        | Some (_, content) -> Ok content
        | None -> Error(sprintf "Template not found: %s" path))
    engine

[<Fact>]
let Render_PlainText_ReturnsText () =
    Assert.Equal("hello", render "hello" [])

[<Fact>]
let Render_Variable_Interpolates () =
    Assert.Equal("Hello world", render "Hello {{ name }}" [ "name", box "world" ])

[<Fact>]
let Render_HtmlValue_IsEscaped () =
    Assert.Equal("&lt;b&gt;&quot;x&quot;&lt;/b&gt;", render "{{ html }}" [ "html", box "<b>\"x\"</b>" ])

[<Fact>]
let Render_SafeFilter_DoesNotEscape () =
    Assert.Equal("<b>x</b>", render "{{ html | safe }}" [ "html", box "<b>x</b>" ])

[<Fact>]
let Render_IfElse_SelectsBranch () =
    let template = "{% if show %}yes{% else %}no{% endif %}"
    Assert.Equal("yes", render template [ "show", box true ])
    Assert.Equal("no", render template [ "show", box false ])

[<Fact>]
let Render_For_LoopsOverItems () =
    let html = render "{% for item in items %}[{{ item }}]{% endfor %}" [ "items", box [| "a"; "b" |] ]
    Assert.Equal("[a][b]", html)

[<Fact>]
let Render_Set_DefinesVariable () =
    Assert.Equal("hi", render "{% set x = \"hi\" %}{{ x }}" [])

[<Fact>]
let Render_UpperFilter_UppercasesValue () =
    Assert.Equal("WORLD", render "{{ name | upper }}" [ "name", box "world" ])

[<Fact>]
let Render_DefaultFilter_UsesFallbackForMissingValue () =
    Assert.Equal("fallback", render "{{ missing | default(\"fallback\") }}" [])

[<Fact>]
let Render_CustomFilter_IsApplied () =
    let engine = Engine()
    engine.RegisterFilter "shout" (fun value _ -> box (string value + "!"))
    Assert.Equal("hi!", renderWith engine "{{ value | shout }}" [ "value", box "hi" ])

[<Fact>]
let Render_NestedContext_ResolvesDottedPath () =
    let site = Dictionary<string, obj>()
    site.["title"] <- box "Zest"
    Assert.Equal("Zest", render "{{ site.title }}" [ "site", box site ])

[<Fact>]
let Render_Include_RendersPartial () =
    let engine = engineWith [ "partial.zeta", "Hello {{ name }}" ]
    Assert.Equal("Hello world", renderWith engine "{% include \"partial.zeta\" %}" [ "name", box "world" ])

[<Fact>]
let Render_Extends_OverridesBlock () =
    let engine =
        engineWith [ "base.zeta", "<main>{% block content %}base{% endblock %}</main>" ]
    Assert.Equal("<main>child</main>", renderWith engine "{% extends \"base.zeta\" %}{% block content %}child{% endblock %}" [])

[<Fact>]
let Render_Macro_IsCallable () =
    let template = "{% macro greet(name) %}Hi {{ name }}{% endmacro %}{{ greet(\"Ada\") }}"
    Assert.Equal("Hi Ada", render template [])

[<Fact>]
let Render_RawBlock_KeepsTemplateSyntaxLiteral () =
    Assert.Equal("{{ name }}", render "{% raw %}{{ name }}{% endraw %}" [ "name", box "world" ])

[<Fact>]
let Render_MarkdownBlock_UsesInjectedRenderer () =
    let engine = Engine()
    engine.SetMarkdownRenderer(fun markdown -> "<md>" + markdown.Trim() + "</md>")
    Assert.Equal("<md># Hello</md>", renderWith engine "{% markdown %}# {{ title }}{% endmarkdown %}" [ "title", box "Hello" ])

[<Fact>]
let Render_MissingInclude_ReturnsError () =
    let engine = Engine()
    engine.SetLoadFile(fun path -> Error("Template not found: " + path))
    match engine.Render "{% include \"missing.zeta\" %}" (context []) with
    | Ok html -> Assert.Fail(sprintf "expected an error, got %s" html)
    | Error _ -> ()

[<Fact>]
let RenderFile_ReadsTemplateFromDisk () =
    withTempDir (fun dir ->
        let path = Path.Combine(dir, "hello.zeta")
        writeFile path "Hello {{ name }}"
        match (Engine()).RenderFile path (context [ "name", box "disk" ]) with
        | Ok html -> Assert.Equal("Hello disk", html)
        | Error error -> Assert.Fail(error.ToString()))

[<Fact>]
let RenderFile_MissingTemplate_ReturnsNotFound () =
    withTempDir (fun dir ->
        let path = Path.Combine(dir, "missing.zeta")
        match (Engine()).RenderFile path (context []) with
        | Ok html -> Assert.Fail(sprintf "expected NotFound, got %s" html)
        | Error (ZetaError.NotFound _) -> ()
        | Error other -> Assert.Fail(sprintf "expected NotFound, got %O" other))
