namespace Zest.Cli.IntegrationTests

open System
open System.IO
open Xunit
open Zest.Cli.IntegrationTests.CliProcess

module CliIntegrationTests =

    /// The site tagline the starter declares in its _config.toml.
    let private siteTagline (projectDir: string) : string =
        File.ReadAllLines(Path.Combine(projectDir, "_config.toml"))
        |> Array.pick (fun line ->
            let entry = line.Trim()
            if entry.StartsWith "description" && entry.Contains "=" then
                Some(entry.Substring(entry.IndexOf '"').Trim '"')
            else None)

    [<Fact>]
    let Version_NoArgs_ReturnsZero () =
        withTempSite (fun dir ->
            let result = run dir [ "--version" ]
            Assert.Equal(0, result.ExitCode)
            Assert.Contains("Zest", result.Output + result.Error))

    [<Fact>]
    let Help_NoArgs_ListsCommands () =
        withTempSite (fun dir ->
            let result = run dir []
            Assert.Equal(0, result.ExitCode)
            let output = result.Output + result.Error
            Assert.Contains("build", output)
            Assert.Contains("zess", output)
            Assert.Contains("init", output))

    [<Fact>]
    let UnknownCommand_ReturnsNonZero () =
        withTempSite (fun dir ->
            let result = run dir [ "definitely-not-a-command" ]
            Assert.Equal(1, result.ExitCode))

    [<Fact>]
    let InitEmpty_CreatesConventionalLayout () =
        withTempSite (fun dir ->
            let target = Path.Combine(dir, "site")
            let result = run dir [ "init"; target; "--empty" ]
            Assert.Equal(0, result.ExitCode)
            for folder in [ "content"; "_layouts"; "_includes"; "assets" ] do
                Assert.True(Directory.Exists(Path.Combine(target, folder)), $"Missing {folder}")
            Assert.True(File.Exists(Path.Combine(target, "content", "index.md")))
            Assert.True(File.Exists(Path.Combine(target, "_layouts", "default.zeta"))))

    [<Fact>]
    let InitStarter_CreatesConfigAndContent () =
        withTempSite (fun dir ->
            let target = Path.Combine(dir, "starter")
            let result = run dir [ "init"; target; "--quiet" ]
            Assert.Equal(0, result.ExitCode)
            Assert.True(File.Exists(Path.Combine(target, "_config.toml")))
            Assert.True(File.Exists(Path.Combine(target, "content", "index.zest.fsx")))
            Assert.True(File.Exists(Path.Combine(target, "assets", "css", "style.zess"))))

    [<Fact>]
    let Zess_CompilesStylesheetToFile () =
        withTempSite (fun dir ->
            let source = Path.Combine(dir, "main.zess")
            let target = Path.Combine(dir, "dist", "main.css")
            writeFile source "$primary: #3b82f6;\r\n.a { color: $primary; }"
            let result = run dir [ "zess"; source; "-o"; target ]
            Assert.Equal(0, result.ExitCode)
            Assert.True(File.Exists target)
            Assert.Contains("#3b82f6", File.ReadAllText target))

    [<Fact>]
    let Zess_WithMap_WritesAdjacentSourceMap () =
        withTempSite (fun dir ->
            let source = Path.Combine(dir, "main.zess")
            let target = Path.Combine(dir, "main.css")
            writeFile source ".a { color: red; }"
            let result = run dir [ "zess"; source; "-o"; target; "--map" ]
            Assert.Equal(0, result.ExitCode)
            Assert.True(File.Exists(target + ".map"))
            Assert.Contains("\"mappings\"", File.ReadAllText(target + ".map")))

    [<Fact>]
    let Zess_MissingInput_ReturnsNonZero () =
        withTempSite (fun dir ->
            let result = run dir [ "zess"; Path.Combine(dir, "missing.zess") ]
            Assert.Equal(1, result.ExitCode))

    [<Fact>]
    let Zess_UnknownOption_ReturnsNonZero () =
        withTempSite (fun dir ->
            let source = Path.Combine(dir, "main.zess")
            writeFile source ".a { color: red; }"
            let result = run dir [ "zess"; source; "--nope" ]
            Assert.Equal(1, result.ExitCode))

    [<Fact>]
    let BuildHelp_ReturnsZero () =
        withTempSite (fun dir ->
            let result = run dir [ "build"; "--help" ]
            Assert.Equal(0, result.ExitCode))

    [<Fact>]
    let Build_MissingProjectPath_ReturnsNonZero () =
        withTempSite (fun dir ->
            let result = run dir [ "build"; Path.Combine(dir, "missing") ]
            Assert.Equal(1, result.ExitCode))

    [<Fact>]
    let Build_MinimalMarkdownSite_ProducesIndexHtml () =
        withTempSite (fun dir ->
            let initResult = run dir [ "init"; dir; "--empty"; "--quiet" ]
            Assert.Equal(0, initResult.ExitCode)
            let buildResult = run dir [ "build"; dir; "--no-incremental" ]
            Assert.Equal(0, buildResult.ExitCode)
            let output = Path.Combine(dir, "_site", "index.html")
            Assert.True(File.Exists output)
            let html = File.ReadAllText output
            Assert.Contains("Hello, Zest", html)
            Assert.Contains("<html", html))

    [<Fact>]
    let BuildStarter_HomePage_PrintsSiteTaglineOnce () =
        withTempSite (fun dir ->
            let initResult = run dir [ "init"; dir; "--quiet" ]
            Assert.Equal(0, initResult.ExitCode)
            let buildResult = run dir [ "build"; dir; "--no-incremental" ]
            Assert.Equal(0, buildResult.ExitCode)
            // The head carries the tagline twice (description and og:description);
            // only the body is counted, where the listing prints it once as its lead.
            let html = File.ReadAllText(Path.Combine(dir, "_site", "index.html"))
            let body = html.Substring(html.IndexOf "<body")
            let occurrences = body.Split([| siteTagline dir |], StringSplitOptions.None).Length - 1
            Assert.Equal(1, occurrences))

    [<Fact>]
    let Clean_RemovesBuiltOutput () =
        withTempSite (fun dir ->
            let initResult = run dir [ "init"; dir; "--empty"; "--quiet" ]
            Assert.Equal(0, initResult.ExitCode)
            let buildResult = run dir [ "build"; dir; "--no-incremental" ]
            Assert.Equal(0, buildResult.ExitCode)
            Assert.True(Directory.Exists(Path.Combine(dir, "_site")))
            let cleanResult = run dir [ "clean"; dir; "--quiet" ]
            Assert.Equal(0, cleanResult.ExitCode)
            Assert.False(Directory.Exists(Path.Combine(dir, "_site"))))
