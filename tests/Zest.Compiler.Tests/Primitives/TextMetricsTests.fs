namespace Zest.Compiler.Tests.Primitives

open Xunit
open Zest.Compiler.Primitives

module TextMetricsTests =

    [<Fact>]
    let StripProse_NullAndEmpty_ReturnEmpty () =
        Assert.Equal("", TextMetrics.stripProse null)
        Assert.Equal("", TextMetrics.stripProse "")

    [<Fact>]
    let StripProse_HtmlTags_AreRemoved () =
        Assert.Equal("hello  world", TextMetrics.stripProse "<p>hello <b>world</b></p>")

    [<Theory>]
    [<InlineData("<pre>let x = 1 + 2</pre><p>prose</p>", "prose")>]
    [<InlineData("<code class=\"x\">ignored()</code><p>kept</p>", "kept")>]
    [<InlineData("<pre>UPPER</pre>text", "text")>]
    let StripProse_CodeBlocks_AreExcluded (input: string) (expected: string) =
        Assert.Equal(expected, TextMetrics.stripProse input)

    [<Fact>]
    let CountWords_NullAndMarkupOnly_ReturnZero () =
        Assert.Equal(0, TextMetrics.countWords null)
        Assert.Equal(0, TextMetrics.countWords "<div><span></span></div>")

    [<Fact>]
    let CountWords_MixedCjkAndEnglish_CountsBoth () =
        // 2 Hanzi + 2 Latin words
        Assert.Equal(4, TextMetrics.countWords "<p>你好 hello world</p>")

    [<Fact>]
    let CountWords_CodeIsNotCounted () =
        Assert.Equal(1, TextMetrics.countWords "<p>one</p><pre>two three four</pre><code>five</code>")

    [<Fact>]
    let CountWords_LatinRuns_AreSplitOnPunctuation () =
        Assert.Equal(3, TextMetrics.countWords "one, two; three")

    [<Fact>]
    let ReadingMinutes_EmptyInput_ReturnsAtLeastOne () =
        Assert.Equal(1, TextMetrics.readingMinutes null)
        Assert.Equal(1, TextMetrics.readingMinutes "")

    [<Fact>]
    let ReadingMinutes_ShortProse_ReturnsOne () =
        Assert.Equal(1, TextMetrics.readingMinutes "<p>a few words</p>")

    [<Fact>]
    let ReadingMinutes_LongEnglishText_ScalesBy220WordsPerMinute () =
        let words = Array.replicate 441 "word" |> String.concat " "
        Assert.Equal(3, TextMetrics.readingMinutes words)

    [<Fact>]
    let ReadingMinutes_LongCjkText_ScalesBy350CharactersPerMinute () =
        let text = String.replicate 701 "你"
        Assert.Equal(3, TextMetrics.readingMinutes text)

    [<Fact>]
    let ReadingMinutes_CodeOnlyText_ReturnsOne () =
        Assert.Equal(1, TextMetrics.readingMinutes "<pre>word word word word</pre>")
