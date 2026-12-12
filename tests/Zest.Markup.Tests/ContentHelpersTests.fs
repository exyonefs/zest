namespace Zest.Markup.Tests

open Xunit
open Zest.Markup

module ContentHelpersTests =

    [<Fact>]
    let Djot_RendersMarkupToHtml () =
        Assert.Equal("<p>Hello <em>djot</em>.</p>\n", Values.djot "Hello _djot_.")

    [<Fact>]
    let ``Zess_CompilesToAStyleBlock`` () =
        let html = Values.zess "let primary = #112233\n.a { color: $primary; }"
        Assert.Contains("<style>", html)
        Assert.Contains("color: #112233;", html)
        Assert.DoesNotContain("$primary", html)
