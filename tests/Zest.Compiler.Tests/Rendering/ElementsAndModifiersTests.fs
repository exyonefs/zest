namespace Zest.Compiler.Tests.Rendering

open System
open System.Collections.Generic
open Xunit
open Zest.Compiler.Model
open Zest.Compiler.Rendering
open Zest.Tests.TestSupport

module ElementsAndModifiersTests =

    [<Fact>]
    let Elements_CommonTags_ProduceExpectedHtml () =
        Assert.Equal("<div><span>hi</span></div>", HtmlWriter.render [ Elements.div [ Elements.span [ Elements.text "hi" ] ] ])
        Assert.Equal("<h1>Title</h1>", HtmlWriter.render [ Elements.h1 [ Elements.text "Title" ] ])
        Assert.Equal("<ul><li>a</li></ul>", HtmlWriter.render [ Elements.ul [ Elements.li [ Elements.text "a" ] ] ])

    [<Fact>]
    let Elements_LinkHelpers_SetHrefAndTarget () =
        Assert.Equal("<a href=\"/x\">go</a>", HtmlWriter.render [ Elements.aHref "/x" "go" ])
        let html = HtmlWriter.render [ Elements.aBlank "https://example.com" "go" ]
        Assert.Contains("target=\"_blank\"", html)
        Assert.Contains("rel=\"noopener noreferrer\"", html)

    [<Fact>]
    let Attributes_Helpers_ProducePairs () =
        Assert.Equal(("id", "x"), Attributes.id "x")
        Assert.Equal(("class", "c"), Attributes.cls "c")
        Assert.Equal(("data-role", "admin"), Attributes.data "role" "admin")
        Assert.Equal(("aria-label", "Close"), Attributes.ariaLabel "Close")

    [<Fact>]
    let Modifiers_WithClass_MergesExistingClass () =
        let node = Elements.div [] |> Modifiers.withClass "a" |> Modifiers.withClass "b"
        Assert.Equal("<div class=\"a b\"></div>", HtmlWriter.render [ node ])

    [<Fact>]
    let Modifiers_WithoutClass_RemovesClass () =
        let node = Elements.div [] |> Modifiers.withClass "a b" |> Modifiers.withoutClass "a"
        Assert.Equal("<div class=\"b\"></div>", HtmlWriter.render [ node ])

    [<Fact>]
    let Modifiers_WithStyleAndId_SetAttributes () =
        let node = Elements.div [] |> Modifiers.withStyle "color:red" |> Modifiers.withId "main"
        let html = HtmlWriter.render [ node ]
        Assert.Contains("style=\"color:red\"", html)
        Assert.Contains("id=\"main\"", html)

    [<Fact>]
    let Modifiers_ShowIfAndRenderOpt_DropNodes () =
        Assert.Equal("x", HtmlWriter.render [ Modifiers.showIf true (Elements.text "x") ])
        Assert.Equal("", HtmlWriter.render [ Modifiers.showIf false (Elements.text "x") ])
        Assert.Equal("", HtmlWriter.render [ Modifiers.renderOpt (None: string option) Elements.text ])

    [<Fact>]
    let Modifiers_Each_MapsItems () =
        let nodes = Modifiers.each [ 1; 2 ] (fun n -> Elements.text (string n))
        Assert.Equal("12", HtmlWriter.render [ nodes ])

    [<Fact>]
    let Modifiers_ClassShortcuts_AddClass () =
        Assert.Equal("<div class=\"card\"></div>", HtmlWriter.render [ Modifiers.divC "card" [] ])

    [<Fact>]
    let Components_CardBadgeAlert_RenderExpectedClasses () =
        Assert.Contains("class=\"card\"", HtmlWriter.render [ Components.card [] ])
        Assert.Contains("class=\"badge\"", HtmlWriter.render [ Components.badge "new" ])
        Assert.Contains("class=\"alert alert-warn\"", HtmlWriter.render [ Components.alert "warn" [] ])

    [<Fact>]
    let Components_Pagination_MarksCurrentAndDisablesEdges () =
        let html = HtmlWriter.render [ Components.pagination 1 3 (fun p -> sprintf "/p/%d" p) ]
        Assert.Contains("page-item active", html)
        Assert.Contains("page-prev disabled", html)
        Assert.Contains("page-next", html)

    [<Fact>]
    let Components_CodeBlock_EscapesSource () =
        let html = HtmlWriter.render [ Components.codeBlock "fsharp" "let x = \"<y>\"" ]
        Assert.Contains("language-fsharp", html)
        Assert.DoesNotContain("<y>", html)
