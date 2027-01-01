namespace Zest.Compiler.Tests.Build

open System.IO
open Xunit
open Zest.Compiler.Build
open Zest.Tests.TestSupport

module LayoutLayersTests =

    [<Fact>]
    let Layouts_ProjectLowerPriorityExtension_StillOwnsLogicalName () =
        withTempDir (fun root ->
            let project = Path.Combine(root, "project")
            let theme = Path.Combine(root, "theme")
            Directory.CreateDirectory(project) |> ignore
            Directory.CreateDirectory(theme) |> ignore
            writeFile (Path.Combine(project, "post.zeta")) "project"
            writeFile (Path.Combine(theme, "post.html")) "theme"

            let layouts = LayoutChain.loadLayoutsFromDirs [ project; theme ]

            let (path, text) = layouts.["post"]
            Assert.Equal("project", text)
            Assert.StartsWith(project, path))

    [<Fact>]
    let Layouts_ProjectUsesThemeAsFallbackPerName () =
        withTempDir (fun root ->
            let project = Path.Combine(root, "project")
            let theme = Path.Combine(root, "theme")
            Directory.CreateDirectory(project) |> ignore
            Directory.CreateDirectory(theme) |> ignore
            writeFile (Path.Combine(project, "post.zeta")) "project"
            writeFile (Path.Combine(theme, "base.html")) "theme"

            let layouts = LayoutChain.loadLayoutsFromDirs [ project; theme ]

            Assert.Equal("project", snd layouts.["post"])
            Assert.Equal("theme", snd layouts.["base"]))

    [<Fact>]
    let Includes_ProjectAndThemeCanBeMixed () =
        withTempDir (fun root ->
            let project = Path.Combine(root, "project")
            let theme = Path.Combine(root, "theme")
            Directory.CreateDirectory(project) |> ignore
            Directory.CreateDirectory(theme) |> ignore
            writeFile (Path.Combine(project, "head.zeta")) "project"
            writeFile (Path.Combine(theme, "head.zeta")) "theme"
            writeFile (Path.Combine(theme, "footer.zeta")) "theme footer"

            let includes = LayoutChain.loadIncludesFromDirs [ project; theme ]

            Assert.Equal("project", includes.["head.zeta"])
            Assert.Equal("theme footer", includes.["footer.zeta"]))
