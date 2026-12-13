namespace Zest.Compiler.Tests.Execution

open System
open System.Collections.Generic
open Xunit
open Zest.Compiler.Execution
open Zest.Compiler.Model
open Zest.Tests.TestSupport
open Zest.Tests.CompilerSupport

module PageEvaluatorTests =

    [<Fact>]
    let ExtractMetaWithText_MarkdownHeading_BecomesTitle () =
        resetCaches ()
        let config = SiteConfigDefaults.create ()
        let page = PageEvaluator.extractMetaWithText "posts/hello.md" config "# Hello World\n\nBody" |> Option.get
        Assert.Equal("Hello World", page.Title)
        Assert.Equal("hello", page.Slug)
        Assert.Equal("/posts/hello/", page.Url)
        Assert.Equal("posts/hello/index.html", page.OutputPath)

    [<Fact>]
    let ExtractMetaWithText_DjotHeading_BecomesTitle () =
        resetCaches ()
        let config = SiteConfigDefaults.create ()
        let page = PageEvaluator.extractMetaWithText "posts/hello.djot" config "# Hello Djot\n\nBody" |> Option.get
        Assert.Equal("Hello Djot", page.Title)
        Assert.Equal("/posts/hello/", page.Url)
        Assert.Equal("posts/hello/index.html", page.OutputPath)

    [<Fact>]
    let ExtractMetaWithText_DjSuffix_IsTreatedAsDjot () =
        resetCaches ()
        let config = SiteConfigDefaults.create ()
        let page = PageEvaluator.extractMetaWithText "posts/hello.dj" config "# Hello .dj\n\nBody" |> Option.get
        Assert.Equal("Hello .dj", page.Title)
        Assert.Equal("/posts/hello/", page.Url)
        Assert.Equal("posts/hello/index.html", page.OutputPath)

    [<Fact>]
    let ExtractMetaWithText_SlugOverride_ReplacesFileNameRoute () =
        resetCaches ()
        let config = SiteConfigDefaults.create ()
        let text = "+++\ntitle = \"Custom\"\nslug = \"guides/install\"\n+++\nBody"
        let page = PageEvaluator.extractMetaWithText "posts/hello.md" config text |> Option.get
        Assert.Equal("/posts/guides/install/", page.Url)
        Assert.Equal("posts/guides/install/index.html", page.OutputPath)
        Assert.Equal("guides/install", page.Slug)

    [<Fact>]
    let ExtractMetaWithText_PermalinkBeatsSlug () =
        resetCaches ()
        let config = SiteConfigDefaults.create ()
        let text = "+++\npermalink = \"/fixed/\"\nslug = \"ignored\"\n+++\nBody"
        let page = PageEvaluator.extractMetaWithText "posts/hello.md" config text |> Option.get
        Assert.Equal("/fixed/", page.Url)
        Assert.Equal("fixed/index.html", page.OutputPath)

    [<Fact>]
    let ExtractMetaWithText_ExplicitTitleAndPermalink_AreUsed () =
        resetCaches ()
        let config = SiteConfigDefaults.create ()
        let text = "+++\ntitle = \"Custom\"\npermalink = \"/about/\"\ntags = [\"a\", \"b\"]\n+++\nBody"
        let page = PageEvaluator.extractMetaWithText "posts/hello.md" config text |> Option.get
        Assert.Equal("Custom", page.Title)
        Assert.Equal("/about/", page.Url)
        Assert.Equal("about/index.html", page.OutputPath)
        assertListEqual [ "a"; "b" ] page.Tags

    [<Fact>]
    let ExtractMetaWithText_DraftFlag_IsCarriedToPage () =
        resetCaches ()
        let config = SiteConfigDefaults.create ()
        let page = PageEvaluator.extractMetaWithText "draft.md" config "+++\ndraft = true\n+++\nBody" |> Option.get
        Assert.True(page.Draft)

    [<Fact>]
    let ExtractMetaWithText_ExtraFields_AreExposedInData () =
        resetCaches ()
        let config = SiteConfigDefaults.create ()
        let page = PageEvaluator.extractMetaWithText "x.md" config "+++\nsummary = \"short\"\n+++\nBody" |> Option.get
        Assert.Equal("short", string page.Data.["summary"])

    [<Fact>]
    let ApplyMetaFields_CopiesTagsCategoriesAndDates () =
        let data = Dictionary<string, obj>()
        let meta =
            { ContentMeta.empty with
                Tags = [ "fsharp" ]
                Categories = [ "tech" ]
                Author = Some "Ada"
                Updated = Some(DateTime(2026, 8, 2))
                Description = Some "desc" }
        PageEvaluator.applyMetaFields data meta
        Assert.True(data.ContainsKey "tags")
        Assert.True(data.ContainsKey "categories")
        Assert.Equal("Ada", string data.["author"])
        Assert.Equal("2026-08-02", string data.["updated"])
        Assert.Equal("desc", string data.["description"])
