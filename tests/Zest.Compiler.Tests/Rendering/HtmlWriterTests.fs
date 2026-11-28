namespace Zest.Compiler.Tests.Rendering

open System
open System.Collections.Generic
open Xunit
open Zest.Compiler.Model
open Zest.Compiler.Rendering
open Zest.Tests.TestSupport

module HtmlWriterTests =

    [<Fact>]
    let Render_TextNode_EscapesContent () =
        Assert.Equal("&lt;hello&gt;", HtmlWriter.render [ Elements.text "<hello>" ])

    [<Fact>]
    let Render_RawNode_IsEmittedVerbatim () =
        Assert.Equal("<b>x</b>", HtmlWriter.render [ Elements.raw "<b>x</b>" ])

    [<Fact>]
    let Render_Element_WithAttributes () =
        let node = Element("a", [ "href", "/x?a=1&b=2"; "class", "link" ], [ Elements.text "go" ])
        let html = HtmlWriter.render [ node ]
        Assert.Contains("<a ", html)
        Assert.Contains("href=\"/x?a=1&amp;b=2\"", html)
        Assert.Contains("class=\"link\"", html)
        Assert.EndsWith(">go</a>", html)

    [<Fact>]
    let Render_VoidElements_HaveNoClosingTag () =
        Assert.Equal("<br>", HtmlWriter.render [ Elements.br ])
        Assert.Equal("<hr>", HtmlWriter.render [ Elements.hr ])
        Assert.Equal("<img src=\"x.png\" alt=\"x\">", HtmlWriter.render [ Elements.img "x.png" "x" ])

    [<Fact>]
    let Render_BooleanAttribute_UsesBareName () =
        let node = Element("input", [ "disabled", "" ], [])
        Assert.Equal("<input disabled>", HtmlWriter.render [ node ])

    [<Fact>]
    let Render_InvalidAttributeName_IsDropped () =
        let node = Element("div", [ "bad name", "x"; "id", "ok" ], [])
        let html = HtmlWriter.render [ node ]
        Assert.DoesNotContain("bad name", html)
        Assert.Contains("id=\"ok\"", html)

    [<Fact>]
    let Render_ConditionalNode_OnlyRendersWhenTrue () =
        Assert.Equal("yes", HtmlWriter.render [ Conditional(true, Elements.text "yes") ])
        Assert.Equal("", HtmlWriter.render [ Conditional(false, Elements.text "no") ])

    [<Fact>]
    let Render_Fragment_FlattensChildren () =
        let node = Elements.frag [ Elements.text "a"; Elements.text "b" ]
        Assert.Equal("ab", HtmlWriter.render [ node ])

    [<Fact>]
    let RenderPretty_BlockElement_IndentsChildren () =
        let html = HtmlWriter.renderPretty [ Elements.div [ Elements.p [ Elements.text "hi" ] ] ]
        Assert.Contains("\n  <p>", html)
        Assert.Contains("</div>", html)

    [<Fact>]
    let RenderPretty_PreContent_IsNotIndented () =
        let html = HtmlWriter.renderPretty [ Elements.pre [ Elements.text "code" ] ]
        Assert.DoesNotContain("\n", html)
