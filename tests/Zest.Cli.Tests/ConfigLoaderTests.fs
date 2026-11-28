namespace Zest.Cli.Tests

open System
open System.IO
open Xunit
open Zest.Cli
open Zest.Cli.Config
open Zest.Tests.TestSupport

module ConfigLoaderTests =

    [<Fact>]
    let Load_NoConfigFile_ReturnsDefaults () =
        withTempDir (fun root ->
            ConfigLoader.ClearCache ()
            let config = ConfigLoader.Load root
            Assert.Equal("_site", config.OutputDir)
            Assert.Equal("My Zest Site", config.Title))

    [<Fact>]
    let Load_ValidConfig_ParsesSiteAndBuildTables () =
        withTempDir (fun root ->
            ConfigLoader.ClearCache ()
            writeFile (Path.Combine(root, "_config.toml"))
                "[site]\ntitle = \"My Blog\"\nurl = \"https://example.com/\"\n\n[build]\noutput = \"public\"\n\n[pagination]\nper_page = 5\n"
            let config = ConfigLoader.Load root
            Assert.Equal("My Blog", config.Title)
            Assert.Equal("https://example.com", config.BaseUrl)
            Assert.Equal("public", config.OutputDir)
            Assert.Equal(5, config.PaginationPerPage))

    [<Fact>]
    let Load_MalformedToml_ThrowsConfigException () =
        withTempDir (fun root ->
            ConfigLoader.ClearCache ()
            writeFile (Path.Combine(root, "_config.toml")) "[site\nthis is not toml"
            Assert.Throws<ConfigException>(fun () -> ConfigLoader.Load root |> ignore) |> ignore)

    [<Fact>]
    let Load_OutputOutsideProject_ThrowsConfigException () =
        withTempDir (fun root ->
            ConfigLoader.ClearCache ()
            writeFile (Path.Combine(root, "_config.toml")) "[build]\noutput = \"../outside\"\n"
            Assert.Throws<ConfigException>(fun () -> ConfigLoader.Load root |> ignore) |> ignore)

    [<Fact>]
    let Load_InvalidLogLevel_IsReportedByValidation () =
        withTempDir (fun root ->
            ConfigLoader.ClearCache ()
            writeFile (Path.Combine(root, "_config.toml")) "[site]\nlog_level = \"loud\"\n"
            let config = ConfigLoader.Load root
            Assert.Contains(Zest.Compiler.Model.SiteConfigValidation.validate config, fun m -> m.Contains("log_level")))

    [<Fact>]
    let Load_CacheIsClearedBetweenProjects () =
        ConfigLoader.ClearCache ()
        withTempDir (fun first ->
            withTempDir (fun second ->
                writeFile (Path.Combine(first, "_config.toml")) "[site]\ntitle = \"First\"\n"
                writeFile (Path.Combine(second, "_config.toml")) "[site]\ntitle = \"Second\"\n"
                Assert.Equal("First", (ConfigLoader.Load first).Title)
                Assert.Equal("Second", (ConfigLoader.Load second).Title)))
        ConfigLoader.ClearCache ()
