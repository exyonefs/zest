namespace Zest.Compiler.Tests.Build

open System
open Xunit
open Zest.Compiler.Build

module PageCacheInputTests =

    [<Fact>]
    let FSharpPage_WithoutDeclaration_IsNeverCacheable () =
        let result = PagePipeline.fsharpCacheKeyText "page.zest.fsx" "// @title Page\nrender []"
        Assert.True(result.IsNone)

    [<Fact>]
    let MarkdownPage_IsDeclarativeAndCacheable () =
        let result = PagePipeline.fsharpCacheKeyText "page.md" "# Title"
        Assert.Equal(Some "# Title", result)

    [<Fact>]
    let FSharpPage_DeclaredEnvironment_ChangesTheKey () =
        let name = "ZEST_TEST_DECLARED_CACHE_INPUT"
        let source = "// @cache\n// @env " + name + "\nrender []"
        Environment.SetEnvironmentVariable(name, "first")
        let first = PagePipeline.fsharpCacheKeyText "page.zest.fsx" source
        Environment.SetEnvironmentVariable(name, "second")
        let second = PagePipeline.fsharpCacheKeyText "page.zest.fsx" source
        Environment.SetEnvironmentVariable(name, null)
        Assert.NotEqual(first, second)

    [<Fact>]
    let FSharpPage_DeclarationMustBeInHeader () =
        let result = PagePipeline.fsharpCacheKeyText "page.zest.fsx" "let x = 1\n// @cache\nrender []"
        Assert.True(result.IsNone)
