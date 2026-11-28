namespace Zest.Markup.Tests

open System
open System.IO
open Xunit
open Zest.Markup
open Zest.Tests.TestSupport

module CollectionsTests =

    let private fakeContext () =
        withTempDir (fun dir ->
            let path = Path.Combine(dir, "context.json")
            writeFile path """{"pages":[
                {"url":"/posts/a/","title":"Alpha","date":"2026-01-02","slug":"a","description":"d","tags":["fsharp"],"author":"Ada","category":"news"},
                {"url":"/posts/b/","title":"Beta","date":"2026-03-04","slug":"b","description":"d","tags":["ssg"],"author":"Bob","category":"tech"},
                {"url":"/about/","title":"About","date":"","slug":"about","description":"d","tags":[],"author":"","category":""}
            ],"includes":{"header":"<h1>H</h1>"},"siteData":{"title":"Site","author.name":"Ada"}}"""
            Context.set (ZestContext path)

            Assert.Equal(3, (Collections.sitePages ()).Length)
            assertListEqual [ "Beta"; "Alpha" ] (Collections.recentPages 2 |> Array.map (fun p -> p.title) |> Array.toList)
            Assert.Equal(1, (Collections.pagesByTag "FSharp").Length)
            assertListEqual [ "fsharp"; "ssg" ] (Collections.allTags () |> Array.toList)
            Assert.Equal(1, (Collections.searchPages "alpha").Length)
            Assert.Equal(2, (Collections.pagesByDir "posts").Length)
            Assert.Equal(2, (Collections.paginate 2 (fun n -> sprintf "/p/%d" n) (Collections.sitePages ())).Length)
            Assert.Equal("<h1>H</h1>", Collections.includePartial "header")
            Assert.Equal("Site", Collections.siteData "title"))

    [<Fact>]
    let Collections_WithInjectedContext_AnswerQueries () = fakeContext ()
