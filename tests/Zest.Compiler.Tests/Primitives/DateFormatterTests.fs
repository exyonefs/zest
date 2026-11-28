namespace Zest.Compiler.Tests.Primitives

open System
open Xunit
open Zest.Compiler.Primitives

module DateFormatterTests =

    [<Fact>]
    let TryParse_IsoDate_ReturnsSome () =
        match DateFormatter.tryParse "2026-08-02" with
        | Some d -> Assert.Equal(2026, d.Year); Assert.Equal(8, d.Month); Assert.Equal(2, d.Day)
        | None -> Assert.Fail "Expected a parsed date"

    [<Theory>]
    [<InlineData("not a date")>]
    [<InlineData("")>]
    let TryParse_InvalidInput_ReturnsNone (text: string) =
        Assert.True(DateFormatter.tryParse text |> Option.isNone)

    [<Fact>]
    let TryParse_NullInput_DoesNotThrow () =
        // DateTime.TryParse(null) returns false; the parser must not throw.
        Assert.True(DateFormatter.tryParse null |> Option.isNone)

    [<Fact>]
    let Format_ValidDate_UsesInvariantCulture () =
        Assert.Equal("02/08/2026", DateFormatter.format "dd/MM/yyyy" "2026-08-02")

    [<Fact>]
    let Format_UnparseableInput_ReturnsInputUnchanged () =
        Assert.Equal("yesterday", DateFormatter.format "yyyy-MM-dd" "yesterday")

    [<Theory>]
    [<InlineData("2026-08-02", "2026-08-02")>]
    [<InlineData("2026-08-02T14:30:00", "2026-08-02")>]
    let ToIsoDate_ValidDate_ReturnsDatePart (input: string) (expected: string) =
        Assert.Equal(expected, DateFormatter.toIsoDate input)

    [<Fact>]
    let ToIsoDate_InvalidDate_ReturnsInput () =
        Assert.Equal("nope", DateFormatter.toIsoDate "nope")

    [<Fact>]
    let ToIso8601_UtcDate_ProducesUtcTimestamp () =
        Assert.Equal("2026-08-02T00:00:00Z", DateFormatter.toIso8601 "2026-08-02T00:00:00Z")

    [<Fact>]
    let ToRfc2822_ValidDate_EndsWithGmt () =
        let actual = DateFormatter.toRfc2822 "2026-08-02T12:00:00Z"
        Assert.EndsWith(" GMT", actual)
        Assert.Contains("Aug 2026", actual)

    [<Fact>]
    let ToRfc2822_InvalidDate_ReturnsInput () =
        Assert.Equal("invalid", DateFormatter.toRfc2822 "invalid")

    [<Fact>]
    let UrlEncode_SpecialCharacters_ArePercentEncoded () =
        Assert.Equal("a%20b%26c", DateFormatter.urlEncode "a b&c")

    [<Fact>]
    let UrlDecode_EncodedString_RoundTrips () =
        Assert.Equal("a b&c", DateFormatter.urlDecode (DateFormatter.urlEncode "a b&c"))

    [<Fact>]
    let UrlDecode_TrailingPercent_ReturnsInputUnchanged () =
        Assert.Equal("100%", DateFormatter.urlDecode "100%")
