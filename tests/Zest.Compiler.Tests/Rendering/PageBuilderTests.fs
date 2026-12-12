namespace Zest.Compiler.Tests.Rendering

open Xunit
open Zest.Compiler.Rendering

module PageBuilderTests =

    [<Fact>]
    let PageBuilder_CreatesPageWithRenderedContent () =
        let builder = PageBuilder()
        let state = builder.Yield(Elements.div [ Elements.text "body" ])
        let page = builder.Run(builder.Layout(builder.Title(state, "Hello"), "post"))
        Assert.Equal("Hello", page.Title)
        Assert.Equal(Some "post", page.Layout)
        Assert.Equal("<div>body</div>", page.Content)

    [<Fact>]
    let PageBuilder_StringYield_IsTreatedAsHtml () =
        // A `.zest.fsx` writes markup: the string DSL helpers return HTML, so
        // yielding one must not escape it into `&lt;b&gt;`.
        let page = PageBuilder.page { "<b>x</b>" }
        Assert.Equal("<b>x</b>", page.Content)

    [<Fact>]
    let PageBuilder_ForLoop_ConcatenatesNodes () =
        let page = PageBuilder.page {
            yield [ Elements.li [ Elements.text "1" ]
                    Elements.li [ Elements.text "2" ]
                    Elements.li [ Elements.text "3" ] ]
        }
        Assert.Equal("<li>1</li><li>2</li><li>3</li>", page.Content)

    [<Fact>]
    let PageBuilder_DjotOperation_RendersDjotContent () =
        let page = PageBuilder.page { djot "Hello _djot_." }
        Assert.Contains("<em>djot</em>", page.Content)

    [<Fact>]
    let PageBuilder_ZessOperation_CompilesStyleBlock () =
        let page = PageBuilder.page { zess "let c = #112233\n.a { color: $c; }" }
        Assert.Contains("<style>", page.Content)
        Assert.Contains("color: #112233;", page.Content)
