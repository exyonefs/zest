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

    [<Fact>]
    let MinifyCss_PreservesStringsUrlsCalcAndCustomProperties () =
        let css = """a { width: calc(100% - 2 * 1rem); content: "a ; b }"; background: url("data:image/svg+xml;utf8,<svg></svg>"); --x: 1  2; }"""
        let result = Formatting.minifyCss css
        Assert.Contains("calc(100% - 2 * 1rem)", result)
        Assert.Contains("\"a ; b }\"", result)
        Assert.Contains("url(\"data:image/svg+xml;utf8,<svg></svg>\")", result)
        Assert.Contains("--x: 1 2", result)
        Assert.Equal(result, Formatting.minifyCss result)

    [<Fact>]
    let MinifyJs_PreservesLiteralsRegexAndAsiNewlines () =
        let js = "function f() {\n  return\n  1\n}\nconst re = /https?:\\/\\//;\nconst t = `x ${1 + 2}`;\nconst a = 1\nconst b = 2"
        let result = Formatting.minifyJs js
        Assert.Contains("return\n1", result)
        Assert.Contains("/https?:\\/\\//", result)
        Assert.Contains("`x ${1 + 2}`", result)
        Assert.Contains("const a=1\nconst b=2", result)
        Assert.Equal(result, Formatting.minifyJs result)

    [<Fact>]
    let MinifyJs_DoesNotMergeAdjacentPlusOrSliceOperators () =
        let result = Formatting.minifyJs "let x = a + +b; let y = a - -b; let z = a / /re/.test(s);"
        Assert.Contains("+ +b", result)
        Assert.Contains("- -b", result)
        Assert.Contains("/ /re/", result)

    [<Fact>]
    let MinifyHtml_RemainsIdempotent () =
        let html = "<div class=\"card\" data-empty=\"\">  <p>Hello   world</p><input disabled=\"disabled\"></div>"
        let once = Formatting.minifyDefault html
        Assert.Equal(once, Formatting.minifyDefault once)
        Assert.DoesNotContain("disabled=\"disabled\"", once)
