namespace Zest.Compiler.Tests.Build

open System
open System.Collections.Generic
open Xunit
open Zest.Compiler.Build
open Zest.Compiler.Model
open Zest.Tests.TestSupport

module LocaleLoaderTests =

    let private locales () =
        let en: IDictionary<string, string> = dict [ "greet", "Hello {name}"; "menu.home", "Home" ]
        let zh: IDictionary<string, string> = dict [ "menu.home", "首页" ]
        dict [ "en", en; "zh", zh ]

    [<Fact>]
    let FormatText_KnownPlaceholders_AreReplaced () =
        let args = dict [ "name", "Ada" ]
        Assert.Equal("Hello Ada", LocaleLoader.formatText "Hello {name}" args)

    [<Fact>]
    let FormatText_UnknownPlaceholders_AreLeftUntouched () =
        let args = dict [ "other", "Ada" ]
        Assert.Equal("Hello {name}", LocaleLoader.formatText "Hello {name}" args)

    [<Fact>]
    let FormatText_EmptyArgs_ReturnsOriginal () =
        Assert.Equal("Hello {name}", LocaleLoader.formatText "Hello {name}" (dict []))

    [<Fact>]
    let Translate_RequestedLanguage_Wins () =
        Assert.Equal("首页", LocaleLoader.translate (locales ()) "en" "menu.home" (Some "zh"))

    [<Fact>]
    let Translate_MissingKey_FallsBackToDefaultLanguage () =
        Assert.Equal("Hello {name}", LocaleLoader.translate (locales ()) "en" "greet" (Some "zh"))

    [<Fact>]
    let Translate_MissingKeyEverywhere_ReturnsKey () =
        Assert.Equal("missing.key", LocaleLoader.translate (locales ()) "en" "missing.key" None)

    [<Fact>]
    let TranslateWithArgs_InterpolatesResolvedValue () =
        let args = dict [ "name", "Ada" ]
        Assert.Equal("Hello Ada", LocaleLoader.translateWithArgs (locales ()) "en" "greet" (Some "zh") args)

    [<Fact>]
    let AvailableLocales_ReturnsSortedKeys () =
        assertListEqual [ "en"; "zh" ] (LocaleLoader.availableLocales (locales ()))

    [<Fact>]
    let LoadLocales_MissingDirectory_ReturnsEmpty () =
        withTempDir (fun root -> Assert.Empty(LocaleLoader.loadLocales root))

    [<Fact>]
    let LoadLocales_TomlAndJsonFiles_AreLoaded () =
        withTempDir (fun root ->
            let dir = System.IO.Path.Combine(root, "_locales")
            System.IO.Directory.CreateDirectory dir |> ignore
            writeFile (System.IO.Path.Combine(dir, "en.toml")) "[menu]\nhome = \"Home\"\n"
            writeFile (System.IO.Path.Combine(dir, "zh.json")) "{\"menu\":{\"home\":\"首页\"}}"
            let loaded = LocaleLoader.loadLocales root
            Assert.Equal(2, loaded.Count)
            Assert.Equal("Home", loaded.["en"].["menu.home"])
            Assert.Equal("首页", loaded.["zh"].["menu.home"]))
