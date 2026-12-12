module Zest.Djot.Tests.AdapterTests

open Xunit
open Zest.Djot.Adapter

[<Fact>]
let ``extension selects the format`` () =
    Assert.Equal(Some Djot, MarkupAdapter.formatOfExtension ".djot")
    Assert.Equal(Some MarkupFormat.Markdown, MarkupAdapter.formatOfExtension ".md")
    Assert.Equal(None, MarkupAdapter.formatOfExtension ".txt")

[<Fact>]
let ``djot renderer is available`` () =
    match MarkupAdapter.tryCreate Djot with
    | Some renderer ->
        Assert.Equal(".djot", renderer.Format.Extension)
        Assert.Equal("<p>x</p>\n", renderer.RenderToHtml "x")
    | None -> Assert.Fail "expected a DJot renderer"

[<Fact>]
let ``markdown has no built-in renderer`` () =
    Assert.True(MarkupAdapter.tryCreate MarkupFormat.Markdown |> Option.isNone)
