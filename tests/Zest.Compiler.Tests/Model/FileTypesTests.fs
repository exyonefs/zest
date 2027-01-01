namespace Zest.Compiler.Tests.Model

open System
open System.IO
open Xunit
open Zest.Compiler.Model
open Zest.Tests.TestSupport

module FileTypesTests =

    [<Theory>]
    [<InlineData("page.zest.fsx", true)>]
    [<InlineData("PAGE.ZEST.FSX", true)>]
    [<InlineData("post.md", false)>]
    let IsZestPage_MatchesWholeSuffix (path: string) (expected: bool) =
        Assert.Equal(expected, FileTypes.isZestPage path)

    [<Theory>]
    [<InlineData("helper.fsx", true)>]
    [<InlineData("page.zest.fsx", false)>]
    [<InlineData("readme.md", false)>]
    let IsPlainFSharpScript_ExcludesZestPages (path: string) (expected: bool) =
        Assert.Equal(expected, FileTypes.isPlainFSharpScript path)

    [<Theory>]
    [<InlineData("layout.zeta", true)>]
    [<InlineData("template.njk", true)>]
    [<InlineData("index.html", true)>]
    [<InlineData("style.zess", false)>]
    let IsZetaFamily_RecognisesTemplateExtensions (path: string) (expected: bool) =
        Assert.Equal(expected, FileTypes.isZetaFamily path)

    [<Theory>]
    [<InlineData("post.markdown", true)>]
    [<InlineData("post.djot", true)>]
    [<InlineData("post.dj", true)>]
    [<InlineData("POST.DJ", true)>]
    [<InlineData("site.css", false)>]
    [<InlineData("script.fsx", false)>]
    let IsContent_OnlyAcceptsContentExtensions (path: string) (expected: bool) =
        Assert.Equal(expected, FileTypes.isContent path)

    [<Theory>]
    [<InlineData("post.djot", true)>]
    [<InlineData("post.dj", true)>]
    [<InlineData("post.md", false)>]
    [<InlineData("post.djx", false)>]
    let IsDjot_AcceptsBothSuffixes (path: string) (expected: bool) =
        Assert.Equal(expected, FileTypes.isDjot path)

    [<Theory>]
    [<InlineData("main.zess", true)>]
    [<InlineData("photo.WEBP", true)>]
    [<InlineData("page.md", false)>]
    let IsAsset_RecognisesAssetExtensions (path: string) (expected: bool) =
        Assert.Equal(expected, FileTypes.isAsset path)

    [<Theory>]
    [<InlineData("_mixins.zess", true)>]
    [<InlineData("assets/_variables.zess", true)>]
    [<InlineData("main.zess", false)>]
    let IsZessPartial_UnderscorePrefixedFile (path: string) (expected: bool) =
        Assert.Equal(expected, FileTypes.isZessPartial path)

    [<Theory>]
    [<InlineData("_config.toml", true)>]
    [<InlineData("content/_config.toml", true)>]
    [<InlineData("_prebuild.fsx", true)>]
    [<InlineData("_finalize.fsx", true)>]
    [<InlineData("_postbuild.fsx", true)>]
    [<InlineData("config.toml", false)>]
    [<InlineData("_other.fsx", false)>]
    let IsReservedFile_RecognisesSpecialNames (path: string) (expected: bool) =
        Assert.Equal(expected, FileTypes.isReservedFile path)

    [<Fact>]
    let ReservedFileNames_HasFourEntries () =
        Assert.Equal(4, FileTypes.ReservedFileNames.Count)

    [<Fact>]
    let NullPaths_DoNotThrow () =
        Assert.False(FileTypes.isZestPage null)
        Assert.False(FileTypes.isPlainFSharpScript null)
        Assert.False(FileTypes.isZessPartial null)
        Assert.False(FileTypes.isReservedFile null)
        Assert.False(FileTypes.isDjot null)
