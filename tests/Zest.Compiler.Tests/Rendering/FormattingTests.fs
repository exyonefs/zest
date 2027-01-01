namespace Zest.Compiler.Tests.Rendering

open System
open System.Collections.Generic
open Xunit
open Zest.Compiler.Model
open Zest.Compiler.Rendering
open Zest.Pipeline
open Zest.Tests.TestSupport

module FormattingTests =

    [<Fact>]
    let MinifyDefault_RemovesRedundantWhitespace () =
        let html = Formatting.minifyDefault "<div>   <p>  hello  </p>   </div>"
        Assert.DoesNotContain("   ", html)
        Assert.Contains("<p>", html)

    [<Fact>]
    let MinifyDefault_RemovesComments () =
        let html = Formatting.minifyDefault "<div><!-- note --><p>x</p></div>"
        Assert.DoesNotContain("note", html)

    [<Fact>]
    let MinifySafe_PreservesComments () =
        let html = Formatting.minifySafe "<div><!-- note --><p>x</p></div>"
        Assert.Contains("note", html)

    [<Fact>]
    let MinifyDefault_PreservesPreContent () =
        let html = Formatting.minifyDefault "<pre>  a   b  </pre>"
        Assert.Contains("a   b", html)

    [<Fact>]
    let FormatWithIndent_ProducesIndentedLines () =
        let html = Formatting.formatWithIndent 2 "<div><p>x</p></div>"
        Assert.Contains("\n", html)

    [<Fact>]
    let MinifyCss_ReducesWhitespace () =
        let css = Formatting.minifyCss "a { color: red; }"
        Assert.Contains("color:red", css)

    [<Fact>]
    let MinifyJs_ReducesWhitespace () =
        let js = Formatting.minifyJs "function f () {  return 1; }"
        Assert.Contains("function f()", js)

    [<Fact>]
    let MinifyAsset_EmptyInput_ReturnsEmpty () =
        Assert.Equal("", Formatting.minifyAsset "")
