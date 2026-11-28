namespace Zest.Compiler.Tests.Execution

open System
open System.Collections.Generic
open Xunit
open Zest.Compiler.Execution
open Zest.Compiler.Model
open Zest.Tests.TestSupport
open Zest.Tests.CompilerSupport

module PageStoreTests =

    let private page url title tags date =
        { ContentPage.empty with
            Url = url
            Title = title
            Tags = tags
            Date = date
            SourcePath = "posts/" + title + ".md" }

    [<Fact>]
    let SetAllPages_QueriesUseInMemoryState () =
        resetCaches ()
        let pages =
            [ page "/a/" "Alpha" [ "fsharp" ] (Some(DateTime(2026, 1, 2)))
              page "/b/" "Beta" [ "ssg" ] (Some(DateTime(2026, 3, 4)))
              page "/c/" "Gamma" [ "fsharp"; "ssg" ] None ]
        PageStore.setAllPages pages
        Assert.Equal(3, PageStore.getPageCount ())
        assertListEqual [ "Alpha"; "Gamma" ] (PageStore.getPagesByTag "fsharp" |> List.map (fun p -> p.Title))
        assertListEqual [ "Beta"; "Alpha" ] (PageStore.getRecentPages 3 |> List.map (fun p -> p.Title))
        assertListEqual [ "Alpha" ] (PageStore.searchPages "alpha" |> List.map (fun p -> p.Title))
        assertListEqual [ "fsharp"; "ssg" ] (PageStore.getAllTags ())

    [<Fact>]
    let GetRecentPages_TruncatesToRequestedCount () =
        resetCaches ()
        PageStore.setAllPages [ page "/a/" "A" [] (Some DateTime.Now); page "/b/" "B" [] (Some DateTime.Now) ]
        Assert.Single(PageStore.getRecentPages 1)

    [<Fact>]
    let GetPagesByDateRange_InvalidDates_ReturnEmpty () =
        resetCaches ()
        PageStore.setAllPages [ page "/a/" "A" [] (Some DateTime.Now) ]
        Assert.Empty(PageStore.getPagesByDateRange "not-a-date" "also-bad")

    [<Fact>]
    let GetPagesByDateRange_ValidRange_FiltersPages () =
        resetCaches ()
        PageStore.setAllPages
            [ page "/a/" "A" [] (Some(DateTime(2026, 1, 2)))
              page "/b/" "B" [] (Some(DateTime(2026, 5, 6))) ]
        let actual = PageStore.getPagesByDateRange "2026-01-01" "2026-03-01"
        Assert.Equal(1, actual.Length)
        Assert.Equal("A", actual.Head.Title)

    [<Fact>]
    let IncludesAndGlobalData_AreReadable () =
        resetCaches ()
        PageStore.setIncludes (dict [ "header", "<h1>Hi</h1>" ])
        let globalData: IDictionary<string, obj> = dict [ "author", box "Ada"; "social.url", box "https://x" ]
        PageStore.setGlobalData globalData
        Assert.Equal("<h1>Hi</h1>", PageStore.includePartial "header")
        Assert.Contains("not found", PageStore.includePartial "missing")
        Assert.Equal("Ada", PageStore.getDataString "author")
        Assert.Equal("", PageStore.getDataString "missing")
        Assert.Equal("https://x", string ((PageStore.getDataSection "social").["url"]))
