namespace Zest.Compiler.Tests.Rendering

open System
open System.Collections.Generic
open Xunit
open Zest.Compiler.Model
open Zest.Compiler.Rendering
open Zest.Tests.TestSupport

module PageAndPartialTests =

    [<Fact>]
    let PageBuilder_CreatesPageWithRenderedContent () =
        let builder = PageBuilder()
        let state = builder.Yield(Elements.div [ Elements.text "body" ])
        let page = builder.Run(builder.Layout(builder.Title(state, "Hello"), "post"))
        Assert.Equal("Hello", page.Title)
        Assert.Equal(Some "post", page.Layout)
        Assert.Equal("<div>body</div>", page.Content)

    [<Fact>]
    let PageBuilder_ForLoop_ConcatenatesNodes () =
        let page = PageBuilder.page {
            yield [ Elements.li [ Elements.text "1" ]
                    Elements.li [ Elements.text "2" ]
                    Elements.li [ Elements.text "3" ] ]
        }
        Assert.Equal("<li>1</li><li>2</li><li>3</li>", page.Content)

    [<Fact>]
    let PartialBuilder_WrapsNodesWithMarker () =
        let node = PartialBuilder("card") { yield Elements.text "x" }
        Assert.Contains("data-partial=\"card\"", HtmlWriter.render [ node ])

    [<Fact>]
    let Partials_Interp_ReplacesPlaceholders () =
        Assert.Equal("hello world", Partials.interp "hello {name}" [ "name", "world" ])

    [<Fact>]
    let PagedResult_Paginate_SplitsIntoPages () =
        let pages = PagedResult.paginate [ 1; 2; 3; 4; 5 ] 2 (fun p -> sprintf "/p/%d" p)
        Assert.Equal(3, pages.Length)
        assertListEqual [ 1; 2 ] pages.[0].Items
        Assert.Equal(3, pages.[0].TotalPages)
        Assert.Equal(5, pages.[0].TotalItems)
        Assert.True(pages.[0].PreviousUrl.IsNone)
        Assert.Equal(Some "/p/2", pages.[0].NextUrl)
        Assert.Equal(Some "/p/1", pages.[1].PreviousUrl)
        Assert.True(pages.[2].NextUrl.IsNone)

    [<Fact>]
    let PagedResult_PaginateEmptyList_ReturnsNoPages () =
        Assert.Empty(PagedResult.paginate ([]: int list) 10 (fun _ -> ""))

    [<Fact>]
    let PagedResult_NonPositivePageSize_TreatsAsOne () =
        let pages = PagedResult.paginate [ 1; 2 ] 0 (fun p -> string p)
        Assert.Equal(2, pages.Length)
        assertListEqual [ 1 ] pages.[0].Items

    [<Fact>]
    let PagedResult_RenderPagination_ShowsNavigation () =
        let pages = PagedResult.paginate [ 1; 2; 3 ] 2 (fun p -> sprintf "/p/%d" p)
        let html = HtmlWriter.render [ PagedResult.renderPagination pages.[1] ]
        Assert.Contains("Previous", html)
        Assert.Contains("Page 2 of 2", html)

    [<Fact>]
    let PageData_SiteDataAndSection_ReadDictionary () =
        let data = dict [ "title", box "Site"; "author.name", box "Ada"; "author.count", box 2 ]
        Assert.Equal("Site", PageData.siteData data "title")
        Assert.Equal("", PageData.siteData data "missing")
        let section = PageData.siteSection data "author"
        Assert.Equal(2, section.Count)
        Assert.Equal("Ada", string section.["name"])

    [<Fact>]
    let PageData_PageData_ReadsContentPage () =
        let data = Dictionary<string, obj>()
        data.["k"] <- box 42
        let page = { ContentPage.empty with Data = data :> IReadOnlyDictionary<string, obj> }
        Assert.Equal("42", PageData.pageData page "k")
        Assert.Equal("", PageData.pageData page "missing")
