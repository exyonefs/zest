namespace Zest.Compiler.Tests.Rendering

open System
open System.Collections.Generic
open Xunit
open Zest.Compiler.Model
open Zest.Compiler.Rendering
open Zest.Tests.TestSupport

module EscapeTests =

    [<Theory>]
    [<InlineData("valid", true)>]
    [<InlineData("x-on:click", true)>]
    [<InlineData("data-id", true)>]
    [<InlineData("bad name", false)>]
    [<InlineData("a=b", false)>]
    [<InlineData("a\"b", false)>]
    [<InlineData("", false)>]
    let IsValidAttrName_RejectsTokenBreakingCharacters (name: string) (expected: bool) =
        Assert.Equal(expected, Escape.isValidAttrName name)

    [<Fact>]
    let EscapeText_HtmlMetacharacters_AreEncoded () =
        let escaped = Escape.escapeText "<a & \"b\">"
        Assert.DoesNotContain("<a", escaped)
        Assert.Contains("&lt;", escaped)
        Assert.Contains("&amp;", escaped)
        Assert.Contains("&quot;", escaped)

    [<Fact>]
    let EscapeAttrValue_Quotes_AreEncoded () =
        Assert.Equal("&quot;x&quot;", Escape.escapeAttrValue "\"x\"")

    [<Fact>]
    let EscapeComment_ClosingSequence_IsNeutralised () =
        let escaped = Escape.escapeComment "a --> b"
        Assert.Contains("- -&gt;", escaped)
        Assert.DoesNotContain("-->", escaped)

    [<Fact>]
    let EscapeRawTagClose_ScriptAndStyle_AreNeutralised () =
        Assert.Contains("<\\/style>", Escape.escapeRawTagClose "style" "x</style>y")
        Assert.Contains("<\\/script>", Escape.escapeRawTagClose "script" "x</script>y")

    [<Fact>]
    let JsSafe_LineSeparatorsAndClosingTag_AreEscaped () =
        let safe = Escape.jsSafe "</script>\u2028\u2029"
        Assert.DoesNotContain("</script>", safe)
        Assert.Contains("\\u2028", safe)
        Assert.Contains("\\u2029", safe)

    [<Fact>]
    let EscapeFunctions_NullInput_DoesNotThrow () =
        Assert.Equal("", Escape.escapeComment null)
        Assert.Equal(null, Escape.jsSafe null)
