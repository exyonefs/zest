module Zest.Djot.Tests.DjotApiTests

open Xunit
open Zest.Djot

[<Fact>]
let ``toHtml renders a paragraph`` () =
    Assert.Equal("<p>Hello <em>djot</em>.</p>\n", Djot.toHtml "Hello _djot_.")

[<Fact>]
let ``empty input renders empty output`` () =
    Assert.Equal("", Djot.toHtml "")

[<Fact>]
let ``parse exposes the document tree`` () =
    let doc = Djot.parse "# Title"
    let section = doc.Children.[0]
    Assert.Equal("section", section.Tag)
    Assert.Equal("heading", section.Children.[0].Tag)
    Assert.Equal(1, section.Children.[0].Level)

[<Fact>]
let ``parseEvents returns 1-based events`` () =
    let events = Djot.parseEvents "hello" |> Seq.toList
    Assert.Equal((1, 1, "+para"), events.[0])
    Assert.Equal((1, 5, "str"), events.[1])
    Assert.Equal((6, 6, "-para"), events.[2])

[<Fact>]
let ``parseAndRenderEvents matches the reference format`` () =
    let actual = Djot.parseAndRenderEvents "\n|`|x\n"
    let expected = "[[\"blankline\",1,1]\n,[\"+para\",2,2]\n,[\"str\",2,2]\n,[\"+verbatim\",3,3]\n,[\"str\",4,5]\n,[\"-verbatim\",5,5]\n,[\"-para\",6,6]\n]\n"
    Assert.Equal(expected, actual)

[<Fact>]
let ``warnings are reported`` () =
    let warnings = ResizeArray<Zest.Djot.Model.Warning>()
    let html = Djot.toHtmlWith warnings.Add "`unclosed"
    Assert.Equal("<p><code>unclosed</code></p>\n", html)
    Assert.True(warnings.Count > 0)

[<Fact>]
let ``adapter renders and reports format`` () =
    let renderer = Adapter.DjotRenderer() :> Adapter.IMarkupRenderer
    Assert.Equal(Adapter.Djot, renderer.Format)
    let result = renderer.Render "plain"
    Assert.Equal("<p>plain</p>\n", result.Html)
    Assert.Empty result.Warnings

[<Fact>]
let ``block after a definition list is kept`` () =
    let html = Djot.toHtml ": term\n\n  definition\n\nAfter the list.\n"
    Assert.Contains("<dl>", html)
    Assert.Contains("<p>After the list.</p>", html)
