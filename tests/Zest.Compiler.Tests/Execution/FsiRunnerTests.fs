namespace Zest.Compiler.Tests.Execution

open System
open System.Collections.Generic
open Xunit
open Zest.Compiler.Execution
open Zest.Compiler.Model
open Zest.Tests.TestSupport

module FsiRunnerTests =

    [<Theory>]
    [<InlineData("page.zest.fsx", "let x = 1", true)>]
    [<InlineData("helper.fsx", "let x = 1", false)>]
    [<InlineData("post.md", "# Header", false)>]
    [<InlineData("post.markdown", "# Header", false)>]
    let IsPageScript_ExtensionRules (filePath: string) (text: string) (expected: bool) =
        Assert.Equal(expected, FsiRunner.isPageScript filePath text)

    [<Theory>]
    [<InlineData("layout.zeta", "let render content = content", true)>]
    [<InlineData("layout.zeta", "page { div [] }", true)>]
    [<InlineData("layout.zeta", "<h1>Static</h1>", false)>]
    [<InlineData("layout.zeta", "// let x = 1\n<h1>Static</h1>", false)>]
    let IsPageScript_TemplateKeywordRules (filePath: string) (text: string) (expected: bool) =
        Assert.Equal(expected, FsiRunner.isPageScript filePath text)

    [<Fact>]
    let IsPageScript_NoExtension_ReturnsFalse () =
        Assert.False(FsiRunner.isPageScript "LICENSE" "let x = 1")
