namespace Zest.Compiler.Tests.Primitives

open Xunit
open Zest.Compiler.Primitives

module SlugFormatterTests =

    [<Fact>]
    let Slugify_AsciiText_LowercasesAndReplacesSpaces () =
        Assert.Equal("hello-world", SlugFormatter.slugify "Hello World")

    [<Fact>]
    let Slugify_UnderscoresAndPunctuation_AreNormalized () =
        Assert.Equal("a-b-c", SlugFormatter.slugify "A__B!! C")

    [<Fact>]
    let Slugify_RepeatedHyphens_CollapseToOne () =
        Assert.Equal("a-b", SlugFormatter.slugify "a---b")

    [<Fact>]
    let Slugify_LeadingAndTrailingHyphens_AreTrimmed () =
        Assert.Equal("abc", SlugFormatter.slugify "--abc--")

    [<Fact>]
    let Slugify_NullAndEmpty_ReturnEmpty () =
        Assert.Equal("", SlugFormatter.slugify null)
        Assert.Equal("", SlugFormatter.slugify "")

    [<Fact>]
    let Slugify_OnlyPunctuation_ReturnsEmpty () =
        Assert.Equal("", SlugFormatter.slugify "!!! ???")

    [<Fact>]
    let Slugify_CjkText_UsesWordCharacters () =
        // \w matches Unicode word characters, so Hanzi survive.
        Assert.Equal("你好", SlugFormatter.slugify "你好")

    [<Fact>]
    let Slugify_AlreadySlugified_IsIdempotent () =
        for input in [ "Hello World"; "a---b"; "_Leading & trailing_"; "C++ FAQ" ] do
            let once = SlugFormatter.slugify input
            Assert.Equal(once, SlugFormatter.slugify once)

    [<Theory>]
    [<InlineData("  Spaces  ", "spaces")>]
    [<InlineData("Tabs\tAnd\nNewlines", "tabsandnewlines")>]
    [<InlineData("C++ FAQ", "c-faq")>]
    [<InlineData("Mixed.Case_Word", "mixedcase-word")>]
    [<InlineData("123", "123")>]
    let Slugify_VariedInputs_ProduceExpectedSlug (input: string) (expected: string) =
        Assert.Equal(expected, SlugFormatter.slugify input)
