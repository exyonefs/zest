namespace Zest.Compiler.Tests.Model

open System
open System.IO
open Xunit
open Zest.Compiler.Model
open Zest.Tests.TestSupport

module SlugTests =

    [<Theory>]
    [<InlineData("Hello World", "hello-world")>]
    [<InlineData("  Multiple   Spaces  ", "multiple-spaces")>]
    [<InlineData("C# Tips", "c-tips")>]
    [<InlineData("a_b-c", "ab-c")>]
    let OfTerm_AsciiTerm_UsesFoldedForm (term: string) (expected: string) =
        Assert.Equal(expected, Slug.ofTerm term)

    [<Fact>]
    let OfTerm_CjkTerm_ProducesDeterministicHashedFallback () =
        let first = Slug.ofTerm "你好"
        let second = Slug.ofTerm "你好"
        Assert.StartsWith("term-", first)
        Assert.Equal(8, first.Length - "term-".Length)
        Assert.Equal(first, second)

    [<Fact>]
    let OfTerm_DistinctCjkTerms_DoNotCollide () =
        assertNotEqual (Slug.ofTerm "你好") (Slug.ofTerm "世界")

    [<Fact>]
    let OfTerm_NullOrWhitespace_UsesEmptyHash () =
        Assert.Equal(Slug.ofTerm "", Slug.ofTerm null)
        Assert.Equal(Slug.ofTerm "", Slug.ofTerm "   ")

    [<Fact>]
    let OfTermWithFallback_NonAsciiTerm_ReturnsFallbackVerbatim () =
        Assert.Equal("custom", Slug.ofTermWithFallback "custom" "你好")

    [<Fact>]
    let OfTermWithFallback_AsciiTerm_IgnoresFallback () =
        Assert.Equal("hello", Slug.ofTermWithFallback "custom" "Hello")

    [<Theory>]
    [<InlineData("abc", true)>]
    [<InlineData("a-b_C", true)>]
    [<InlineData("", false)>]
    [<InlineData("has space", false)>]
    [<InlineData("../escape", false)>]
    [<InlineData("Ünicode", false)>]
    let IsSafe_OnlyAllowsUrlSafeCharacters (slug: string) (expected: bool) =
        Assert.Equal(expected, Slug.isSafe slug)
