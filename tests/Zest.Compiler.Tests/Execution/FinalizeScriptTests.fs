namespace Zest.Compiler.Tests.Execution

open System.IO
open Xunit
open Zest.Compiler.Execution
open Zest.Compiler.Model
open Zest.Tests.TestSupport

module FinalizeScriptTests =

    [<Fact>]
    let HasRunnableScript_PrimaryOrAlias_IsTrue () =
        withTempDir (fun root ->
            Assert.False(FinalizeScript.hasRunnableScript root)
            writeFile (Path.Combine(root, FileTypes.FinalizeScriptFileName)) "()"
            Assert.True(FinalizeScript.hasRunnableScript root)
            File.Delete(Path.Combine(root, FileTypes.FinalizeScriptFileName))
            writeFile (Path.Combine(root, FileTypes.PostbuildScriptFileName)) "()"
            Assert.True(FinalizeScript.hasRunnableScript root))

    [<Fact>]
    let HasRunnableScript_BothSpellings_IsFalse () =
        withTempDir (fun root ->
            writeFile (Path.Combine(root, FileTypes.FinalizeScriptFileName)) "()"
            writeFile (Path.Combine(root, FileTypes.PostbuildScriptFileName)) "()"
            Assert.False(FinalizeScript.hasRunnableScript root))

    [<Fact>]
    let Run_BothSpellings_SkipsTheStage () =
        withTempDir (fun root ->
            let output = Path.Combine(root, "_site")
            Directory.CreateDirectory(output) |> ignore
            let marker = Path.Combine(output, "marker.txt")
            let source = "writeFile \"marker.txt\" \"ran\""
            writeFile (Path.Combine(root, FileTypes.FinalizeScriptFileName)) source
            writeFile (Path.Combine(root, FileTypes.PostbuildScriptFileName)) source
            let result =
                FinalizeScript.run root output (SiteConfigDefaults.create()) []
                    { DurationMs = 0; PageCount = 0; AssetCount = 0
                      OutputBytes = 0L; StartedAt = System.DateTimeOffset.UtcNow }
            Assert.False(result.HasErrors)
            Assert.False(File.Exists marker))
