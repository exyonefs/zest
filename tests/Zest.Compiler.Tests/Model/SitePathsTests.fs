namespace Zest.Compiler.Tests.Model

open System
open System.IO
open Xunit
open Zest.Compiler.Model
open Zest.Tests.TestSupport

module SitePathsTests =

    [<Fact>]
    let ResolveContentDir_ExistingDirectory_Wins () =
        withTempDir (fun root ->
            Directory.CreateDirectory(Path.Combine(root, SiteDirectories.Content)) |> ignore
            let config = { SiteConfigDefaults.create () with ContentDir = "" }
            Assert.Equal(Path.Combine(root, SiteDirectories.Content), SitePaths.resolveContentDir root config))

    [<Fact>]
    let ResolveContentDir_NoDirectory_FallsBackToRoot () =
        withTempDir (fun root ->
            let config = { SiteConfigDefaults.create () with ContentDir = "" }
            Assert.Equal(root, SitePaths.resolveContentDir root config))

    [<Fact>]
    let ResolveContentDir_ExplicitRelativePath_IsResolved () =
        withTempDir (fun root ->
            let config = { SiteConfigDefaults.create () with ContentDir = "/posts" }
            Assert.Equal(Path.Combine(root, "posts"), SitePaths.resolveContentDir root config))

    [<Fact>]
    let NormalizeOutputRel_Backslashes_BecomeForwardSlashes () =
        Assert.Equal("posts/hello/index.html", SitePaths.normalizeOutputRel "posts\\hello\\index.html")

    [<Fact>]
    let AssertWithinOutput_ValidRelativePath_ReturnsCombinedPath () =
        let actual = SitePaths.assertWithinOutput "/site/_site" "posts/hello.html"
        Assert.Equal(Path.GetFullPath("/site/_site/posts/hello.html"), actual)

    [<Fact>]
    let AssertWithinOutput_PathTraversal_Throws () =
        Assert.Throws<ArgumentException>(fun () ->
            SitePaths.assertWithinOutput "/site/_site" "../secret.html" |> ignore) |> ignore

    [<Fact>]
    let IsSafeToClean_OutputInsideRoot_IsTrue () =
        Assert.True(SitePaths.isSafeToClean "/site" "/site/_site")

    [<Fact>]
    let IsSafeToClean_OutputOutsideRoot_IsFalse () =
        Assert.False(SitePaths.isSafeToClean "/site" "/other/site")
