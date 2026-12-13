namespace Zest.Compiler.Tests.Build

open System
open System.Collections.Generic
open Xunit
open Zest.Compiler.Build
open Zest.Compiler.Model
open Zest.Tests.TestSupport

module PermalinkRouterTests =

    [<Fact>]
    let Slugify_DelegatesToSharedSlugFormatter () =
        Assert.Equal("hello-world", PermalinkRouter.slugify "Hello World")

    [<Fact>]
    let ComputePermalink_EmptyValue_MapsToSiteRoot () =
        Assert.Equal(("/", "index.html"), PermalinkRouter.computePermalink "")

    [<Fact>]
    let ComputePermalink_DirectoryStyle_UsesIndexHtml () =
        Assert.Equal(("/about/", "about/index.html"), PermalinkRouter.computePermalink "/about/")

    [<Fact>]
    let ComputePermalink_FileStyle_KeepsFileName () =
        Assert.Equal(("/feed.xml", "feed.xml"), PermalinkRouter.computePermalink "/feed.xml")

    [<Fact>]
    let ComputePermalink_RepeatedSlashes_AreCollapsed () =
        Assert.Equal(("/a/b/", "a/b/index.html"), PermalinkRouter.computePermalink "//a//b/")

    [<Theory>]
    [<InlineData("/../etc/passwd")>]
    [<InlineData("/a/./b")>]
    [<InlineData("/a\n/b")>]
    let ComputePermalink_UnsafeSegments_Throw (permalink: string) =
        let ex = Assert.Throws<ArgumentException>(fun () -> PermalinkRouter.computePermalink permalink |> ignore)
        Assert.Contains("permalink", ex.Message)

    [<Fact>]
    let DefaultRoute_IndexFile_MapsToDirectory () =
        Assert.Equal(("/", "index.html"), PermalinkRouter.defaultRoute "index.md" "index")
        Assert.Equal(("/", "index.html"), PermalinkRouter.defaultRoute "default.md" "default")

    [<Fact>]
    let DefaultRoute_NestedPage_UsesSlugDirectory () =
        Assert.Equal(("/posts/hello-world/", "posts/hello-world/index.html"),
                     PermalinkRouter.defaultRoute "posts/hello.md" "hello-world")

    [<Fact>]
    let DefaultRoute_PlatformSeparators_AreNormalised () =
        let relPath = "posts" + string System.IO.Path.DirectorySeparatorChar + "hello.md"
        Assert.Equal(("/posts/hello/", "posts/hello/index.html"), PermalinkRouter.defaultRoute relPath "hello")

    [<Fact>]
    let SlugRoute_SingleSegment_ReplacesFileName () =
        Assert.Equal(("/posts/custom-path/", "posts/custom-path/index.html"),
                     PermalinkRouter.slugRoute "posts/hello.md" "custom-path")

    [<Fact>]
    let SlugRoute_MultipleSegments_NestUnderContentDirectory () =
        Assert.Equal(("/posts/guides/install/", "posts/guides/install/index.html"),
                     PermalinkRouter.slugRoute "posts/hello.md" "guides/install")

    [<Fact>]
    let SlugRoute_RootPage_UsesSlugAtSiteRoot () =
        Assert.Equal(("/welcome/", "welcome/index.html"),
                     PermalinkRouter.slugRoute "hello.md" "welcome")

    [<Theory>]
    [<InlineData("")>]
    [<InlineData("/")>]
    [<InlineData("../escape")>]
    [<InlineData("a/./b")>]
    let SlugRoute_UnsafeOrEmptySlug_Throws (slug: string) =
        let ex = Assert.Throws<ArgumentException>(fun () -> PermalinkRouter.slugRoute "posts/hello.md" slug |> ignore)
        Assert.Contains("slug", ex.Message)
