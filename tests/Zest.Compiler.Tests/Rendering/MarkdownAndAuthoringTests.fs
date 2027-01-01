namespace Zest.Compiler.Tests.Rendering

open System
open System.Collections.Generic
open Xunit
open Zest.Compiler.Model
open Zest.Compiler.Rendering
open Zest.Pipeline
open Zest.Tests.TestSupport

module MarkdownAndAuthoringTests =

    [<Fact>]
    let MarkdownToHtml_Heading_ContainsId () =
        let html = Markdown.toHtml "# Hello"
        Assert.Contains("<h1", html)
        Assert.Contains("Hello", html)

    [<Fact>]
    let MarkdownToHtml_Table_IsRendered () =
        Assert.Contains("<table>", Markdown.toHtml "| a | b |\n|---|---|\n| 1 | 2 |")

    [<Fact>]
    let MarkdownToHtml_JavascriptHref_IsSanitised () =
        let html = Markdown.toHtml "[click](javascript:alert(1))"
        Assert.DoesNotContain("javascript:", html)
        Assert.Contains("href=\"#\"", html)

    [<Fact>]
    let MarkdownToHtml_EmptyInput_ReturnsEmpty () =
        Assert.Equal("", Markdown.toHtml null)
        Assert.Equal("", Markdown.toHtml "")

    [<Fact>]
    let DjotToHtml_HeadingAndEmphasis_AreRendered () =
        let html = Djot.toHtml "# Hello\n\nThis is _djot_ and *strong*."
        Assert.Contains("<section id=\"Hello\">", html)
        Assert.Contains("<h1>Hello</h1>", html)
        Assert.Contains("<em>djot</em>", html)
        Assert.Contains("<strong>strong</strong>", html)

    [<Fact>]
    let DjotToHtml_EmptyInput_ReturnsEmpty () =
        Assert.Equal("", Djot.toHtml null)
        Assert.Equal("", Djot.toHtml "")

    [<Fact>]
    let Dedent_CommonIndent_IsRemoved () =
        let text = "    first\n    second"
        Assert.Equal("first\nsecond", Authoring.dedent text)

    [<Fact>]
    let Dedent_BlankLines_AreTrimmedButPreserved () =
        let text = "    first\n   \n    second"
        let result = Authoring.dedent text
        Assert.Equal(3, result.Split('\n').Length)
        Assert.Contains("first", result)

    [<Fact>]
    let Dedent_NoIndent_ReturnsOriginal () =
        Assert.Equal("a\nb", Authoring.dedent "a\nb")

    [<Fact>]
    let Authoring_MarkdownAndJavascript_AreRendered () =
        let mdHtml = HtmlWriter.render [ Authoring.md "**bold**" ]
        Assert.Contains("<strong>bold</strong>", mdHtml)
        let jsHtml = HtmlWriter.render [ Authoring.js "console.log(1)</script>" ]
        Assert.Contains("<\\/script>", jsHtml)
        Assert.DoesNotContain("console.log(1)</script>", jsHtml)

    [<Fact>]
    let Authoring_Stylesheet_RewritesZessExtension () =
        let html = HtmlWriter.render [ Authoring.stylesheet "assets/main.zess" ]
        Assert.Contains("href=\"assets/main.css\"", html)
