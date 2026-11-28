namespace Zest.Markup.Tests

open System
open System.IO
open Xunit
open Zest.Markup
open Zest.Tests.TestSupport

module SequencesTests =

    [<Fact>]
    let RangeAndRepeat_ProduceStrings () =
        assertListEqual [ "1"; "2"; "3" ] (Sequences.range 1 3)
        Assert.Equal("abab", Sequences.repeat 2 "ab")

    [<Fact>]
    let UrlJoin_NormalisesSlashes () =
        Assert.Equal("https://x.com/a", Sequences.urlJoin "https://x.com/" "/a")

    [<Fact>]
    let IsAbsoluteUrl_DetectsScheme () =
        Assert.True(Sequences.isAbsoluteUrl "https://x.com/a")
        Assert.False(Sequences.isAbsoluteUrl "/relative/a")

    [<Fact>]
    let Conversions_UseFallbackOnFailure () =
        Assert.Equal(7, Sequences.toInt 7 "nope")
        Assert.Equal(3, Sequences.toInt 3 "3")
        Assert.True(Sequences.toBool false "true")
        Assert.True((Sequences.asOption "").IsNone)
        Assert.Equal(Some "x", Sequences.asOption "x")

    [<Fact>]
    let KvAndTernary_ArePure () =
        Assert.Equal(Some(box 1), Sequences.kvGet "a" [ Sequences.kv "a" (box 1) ])
        Assert.Equal("y", Sequences.ternary true "y" "n")
        Assert.Equal("x", Sequences.applyWhen true (fun s -> s + "x") "")
