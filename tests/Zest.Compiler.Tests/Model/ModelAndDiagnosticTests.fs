namespace Zest.Compiler.Tests.Model

open System
open System.IO
open Xunit
open Zest.Compiler.Model
open Zest.Tests.TestSupport

module ModelAndDiagnosticTests =

    [<Fact>]
    let ContentMetaEmpty_ZeroValues () =
        let meta = ContentMeta.empty
        Assert.True(meta.Layout.IsNone)
        Assert.Empty(meta.Tags)
        Assert.False(meta.Draft)
        Assert.Empty(meta.Extra)

    [<Fact>]
    let ContentPageEmpty_ZeroValues () =
        let page = ContentPage.empty
        Assert.Equal("", page.Url)
        Assert.Empty(page.ContentNodes)
        Assert.Empty(page.Data)
        Assert.True(page.Date.IsNone)

    [<Fact>]
    let BuildResultSuccess_TrueWhenNoErrors () =
        let result =
            { TotalPages = 1; ProcessedPages = 1; CachedPages = 0; AssetsCopied = 0
              DurationMs = 0L; OutputDir = "_site"; Errors = [] }
        Assert.True(result.Success)

    [<Fact>]
    let BuildResultSuccess_FalseWhenErrorsExist () =
        let result =
            { TotalPages = 1; ProcessedPages = 0; CachedPages = 0; AssetsCopied = 0
              DurationMs = 0L; OutputDir = "_site"; Errors = [ "boom" ] }
        Assert.False(result.Success)

    [<Fact>]
    let Diagnostics_Drain_ReturnsWarningsInOrder () =
        Diagnostics.clear ()
        Diagnostics.warn "first %d" 1
        Diagnostics.error "second %s" "x"
        let items = Diagnostics.drain ()
        Assert.Equal(2, items.Length)
        Assert.Equal(DiagnosticSeverity.Warning, items.[0].Severity)
        Assert.Equal("first 1", items.[0].Message)
        Assert.Equal(DiagnosticSeverity.Error, items.[1].Severity)
        Assert.Empty(Diagnostics.drain ())

    [<Fact>]
    let Diagnostics_Clear_DiscardsPendingItems () =
        Diagnostics.clear ()
        Diagnostics.warn "discard me"
        Diagnostics.clear ()
        Assert.Empty(Diagnostics.drain ())
