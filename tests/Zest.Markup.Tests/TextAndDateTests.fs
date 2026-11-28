namespace Zest.Markup.Tests

open System
open System.IO
open Xunit
open Zest.Markup
open Zest.Tests.TestSupport

module TextAndDateTests =

    [<Fact>]
    let TextSlugify_TransliteratesGermanAndAccents () =
        Assert.Equal("ae-oe-ue-ss", Text.slugify "Ä Ö Ü ß")
        Assert.Equal("cafe", Text.slugify "Café")

    [<Fact>]
    let TextTruncate_AppendsEllipsis () =
        Assert.Equal("hello…", Text.truncate 5 "hello world")
        Assert.Equal("hi", Text.truncate 5 "hi")

    [<Fact>]
    let TextStripHtmlAndWordCount_IgnoreMarkup () =
        Assert.Equal("hello world", Text.stripHtml "<p>hello <b>world</b></p>")
        Assert.Equal(2, Text.wordCount "hello world")

    [<Fact>]
    let TextTitleCaseAndDefaultValue () =
        Assert.Equal("Hello World", Text.titleCase "hELLO wORLD")
        Assert.Equal("fallback", Text.defaultValue "fallback" null)
        Assert.Equal("value", Text.coalesce [ ""; "value" ])

    [<Fact>]
    let Dates_FormattingAndArithmetic () =
        Assert.Equal("2026-08-02", Dates.formatDate "2026-08-02T12:00:00")
        Assert.Equal("2026-08-03", Dates.dateAddDays "2026-08-02" 1)
        Assert.Equal(1, Dates.dateDiff "2026-08-02" "2026-08-03")
        Assert.Equal("invalid", Dates.formatDate "invalid")

    [<Fact>]
    let Dates_UrlEncodingRoundTrip () =
        Assert.Equal("a%2Fb", Dates.urlEncode "a/b")
        Assert.Equal("a/b", Dates.urlDecode "a%2Fb")
