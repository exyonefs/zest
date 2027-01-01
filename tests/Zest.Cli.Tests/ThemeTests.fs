namespace Zest.Cli.Tests

open System
open System.IO
open System.IO.Compression
open Xunit
open Zest.Cli.Config
open Zest.Cli.Theme
open Zest.Tests.TestSupport

module ThemeTests =

    let private manifest = "format = 1\n[theme]\nname = \"demo\"\nversion = \"1.0.0\"\n"

    let private install root manifest =
        let theme = Path.Combine(root, "_themes", "demo")
        Directory.CreateDirectory(theme) |> ignore
        writeFile (Path.Combine(theme, "theme.toml")) manifest
        theme

    [<Fact>]
    let Read_ThemeWithOnlyData_IsAccepted () =
        withTempDir (fun root ->
            let theme = install root manifest
            let package = ThemePackage.Read theme
            Assert.Equal("demo", package.Name)
            Assert.Equal("1.0.0", package.Version))

    [<Fact>]
    let Read_ThemeWithHook_IsRejected () =
        withTempDir (fun root ->
            let theme = install root manifest
            writeFile (Path.Combine(theme, "_finalize.fsx")) "writeFile \"x\" \"y\""
            Assert.Throws<ThemeException>(fun () -> ThemePackage.Read theme |> ignore) |> ignore)

    [<Fact>]
    let Read_ThemeTryingToChangeOutput_IsRejected () =
        withTempDir (fun root ->
            let theme = install root (manifest + "[defaults.site]\noutput = \"elsewhere\"\n")
            let ex = Assert.Throws<ThemeException>(fun () -> ThemePackage.Read theme |> ignore)
            Assert.Contains("not allowed", ex.Message))

    [<Fact>]
    let Config_ThemeDefaultsAreOverriddenByProject () =
        withTempDir (fun root ->
            let themeManifest =
                manifest
                + "[defaults.site]\ntitle = \"Theme\"\ndescription = \"Theme description\"\n"
                + "[[defaults.taxonomies]]\nname = \"tag\"\nplural = \"tags\"\n"
                + "[defaults.params]\naccent = \"blue\"\n"
            install root themeManifest |> ignore
            writeFile (Path.Combine(root, "_config.toml"))
                "theme = \"demo\"\ntaxonomies = []\n[site]\ndescription = \"Project\"\n[params]\naccent = \"red\"\n"
            ConfigLoader.ClearCache ()
            let config = ConfigLoader.Load root
            Assert.Equal("Theme", config.Title)
            Assert.Equal("Project", config.Description)
            Assert.Equal("red", config.Params.["accent"].ToString())
            Assert.Empty(config.Taxonomies))

    [<Fact>]
    let Install_ValidDirectory_IsCopiedAndListed () =
        withTempDir (fun root ->
            let source = Path.Combine(root, "source")
            Directory.CreateDirectory(source) |> ignore
            writeFile (Path.Combine(source, "theme.toml")) manifest
            let installed = ThemeInstaller.Add(root, source, false)
            Assert.True(File.Exists(Path.Combine(installed, "theme.toml")))
            Assert.Contains(ThemeInstaller.List root, fun package -> package.Name = "demo"))

    [<Fact>]
    let Install_ZipWithOneWrapperDirectory_IsAccepted () =
        withTempDir (fun root ->
            let archivePath = Path.Combine(root, "theme.zip")
            use archive = ZipFile.Open(archivePath, ZipArchiveMode.Create)
            let entry = archive.CreateEntry("paper/theme.toml")
            use writer = new StreamWriter(entry.Open())
            writer.Write manifest
            writer.Dispose()
            archive.Dispose()
            let installed = ThemeInstaller.Add(root, archivePath, false)
            Assert.True(File.Exists(Path.Combine(installed, "theme.toml"))))

    [<Fact>]
    let Install_ZipWithParentTraversal_IsRejected () =
        withTempDir (fun root ->
            let archivePath = Path.Combine(root, "unsafe.zip")
            use archive = ZipFile.Open(archivePath, ZipArchiveMode.Create)
            let entry = archive.CreateEntry("../theme.toml")
            use writer = new StreamWriter(entry.Open())
            writer.Write manifest
            writer.Dispose()
            archive.Dispose()
            Assert.Throws<ThemeException>(fun () -> ThemeInstaller.Add(root, archivePath, false) |> ignore) |> ignore)
