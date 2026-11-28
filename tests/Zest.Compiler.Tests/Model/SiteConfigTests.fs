namespace Zest.Compiler.Tests.Model

open System
open System.IO
open Xunit
open Zest.Compiler.Model
open Zest.Tests.TestSupport

module SiteConfigTests =

    [<Fact>]
    let Create_ProvidesUsableDefaults () =
        let config = SiteConfigDefaults.create ()
        Assert.Equal("_site", config.OutputDir)
        Assert.Equal("/:slug/", config.PermalinkFormat)
        Assert.True(config.EnableIncrementalBuild)
        Assert.True(config.FinalizeOnError)
        Assert.Equal(10, config.PaginationPerPage)

    [<Fact>]
    let Create_DefaultConfig_IsValid () =
        Assert.Empty(SiteConfigValidation.validate (SiteConfigDefaults.create ()))

    [<Theory>]
    [<InlineData("debug", "Debug")>]
    [<InlineData(" INFO ", "Info")>]
    [<InlineData("WARN", "Warn")>]
    [<InlineData("error", "Error")>]
    [<InlineData("off", "Off")>]
    let TryParse_LogLevel_IsCaseInsensitive (input: string) (expected: string) =
        Assert.Equal(expected, (LogLevel.tryParse input).Value.Name)

    [<Theory>]
    [<InlineData("verbose")>]
    [<InlineData("")>]
    [<InlineData("warn!")>]
    let TryParse_UnknownLogLevel_ReturnsNone (input: string) =
        Assert.True((LogLevel.tryParse input).IsNone)

    [<Fact>]
    let TryParse_NullLogLevel_ReturnsNone () =
        Assert.True((LogLevel.tryParse null).IsNone)

    [<Fact>]
    let WithDevServerPort_ReturnsCopy () =
        let original = SiteConfigDefaults.create ()
        let changed = original.WithDevServerPort 3000
        Assert.Equal(3000, changed.DevServerPort)
        Assert.Equal(8080, original.DevServerPort)

    [<Fact>]
    let WithIncrementalBuild_ReturnsCopy () =
        let original = SiteConfigDefaults.create ()
        let changed = original.WithIncrementalBuild false
        Assert.False(changed.EnableIncrementalBuild)
        Assert.True(original.EnableIncrementalBuild)

    [<Fact>]
    let Validate_InvalidLogLevel_ReportsKey () =
        let config = { SiteConfigDefaults.create () with LogLevel = "loud" }
        Assert.Contains(SiteConfigValidation.validate config, fun message -> message.Contains("log_level"))

    [<Fact>]
    let Validate_OutOfRangePorts_AreReported () =
        let config = { SiteConfigDefaults.create () with DevServerPort = 0; LiveReloadPort = 70000 }
        let errors = SiteConfigValidation.validate config
        Assert.Contains(errors, fun m -> m.Contains("dev_server_port"))
        Assert.Contains(errors, fun m -> m.Contains("live_reload_port"))

    [<Fact>]
    let Validate_InvalidPagination_IsReported () =
        let config = { SiteConfigDefaults.create () with PaginationPerPage = 0 }
        Assert.Contains(SiteConfigValidation.validate config, fun m -> m.Contains("per_page"))

    [<Fact>]
    let Validate_EmptyOutputAndPermalink_AreReported () =
        let config = { SiteConfigDefaults.create () with OutputDir = ""; PermalinkFormat = "  " }
        let errors = SiteConfigValidation.validate config
        Assert.Contains(errors, fun m -> m.Contains("output"))
        Assert.Contains(errors, fun m -> m.Contains("permalink_format"))

    [<Fact>]
    let Validate_EmptyTaxonomyAndDefaultPath_AreReported () =
        let config =
            { SiteConfigDefaults.create () with
                Taxonomies = [ { Name = ""; Plural = "" } ]
                PageDefaults = [ { Path = ""; Values = Map.empty } ] }
        let errors = SiteConfigValidation.validate config
        Assert.Contains(errors, fun m -> m.Contains("[[taxonomies]] name"))
        Assert.Contains(errors, fun m -> m.Contains("[[defaults]] path"))

    [<Fact>]
    let Normalize_NonPositivePagination_ClampsToOne () =
        let config = { SiteConfigDefaults.create () with PaginationPerPage = -5 }
        Assert.Equal(1, (SiteConfigValidation.normalize config).PaginationPerPage)
