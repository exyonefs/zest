namespace Zest.Cli.Tests

open System
open System.IO
open Xunit
open Zest.Cli
open Zest.Cli.Config
open Zest.Tests.TestSupport

module CliOptionsTests =

    [<Fact>]
    let BuildCommandOptions_WithCommon_PreservesUnspecifiedFlags () =
        let original = BuildCommandOptions(ProjectPath = "site", Watch = true)
        let changed = original.WithCommon(Nullable true, Nullable(), Nullable())
        Assert.True(changed.Verbose)
        Assert.False(changed.Quiet)
        Assert.True(changed.Watch)
        Assert.Equal("site", changed.ProjectPath)
        Assert.False(original.Verbose)

    [<Fact>]
    let ServeCommandOptions_Defaults_AreUsable () =
        let opts = ServeCommandOptions()
        Assert.Equal("localhost", opts.Host)
        Assert.False(opts.PortOverride.HasValue)
        Assert.False(opts.OpenBrowser)

    [<Fact>]
    let PreviewCommandOptions_Defaults_AreUsable () =
        let opts = PreviewCommandOptions()
        Assert.Equal(8080, opts.Port)
        Assert.Equal("localhost", opts.Host)
        Assert.False(opts.LiveReload)

    [<Fact>]
    let InitCommandOptions_Defaults_AreUsable () =
        let opts = InitCommandOptions()
        Assert.Equal(".", opts.TargetDirectory)
        Assert.False(opts.Empty)

    [<Fact>]
    let WithCommon_CovariantReturnType_KeepsCommandSpecificFields () =
        let opts = PreviewCommandOptions(Port = 1234, SPA = true)
        let changed = opts.WithCommon(Nullable(), Nullable(), Nullable true)
        Assert.True(changed.ShowHelp)
        Assert.Equal(1234, changed.Port)
        Assert.True(changed.SPA)
