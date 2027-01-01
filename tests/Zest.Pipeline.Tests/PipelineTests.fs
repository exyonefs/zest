namespace Zest.Pipeline.Tests

open System
open System.IO
open Xunit
open Zest.Pipeline
open Zest.Tests.TestSupport

module PipelineTests =

    [<Fact>]
    let WriteFile_InsideRoot_WritesUtf8Text () =
        withTempDir (fun root ->
            Files.writeFile root "nested/out.txt" "hello"
            Assert.Equal("hello", File.ReadAllText(Path.Combine(root, "nested", "out.txt"))))

    [<Fact>]
    let WriteFile_OutsideRoot_IsRefused () =
        withTempDir (fun root ->
            let outside = Path.Combine(root, "..", "escaped-pipeline-test.txt")
            if File.Exists outside then File.Delete outside
            Assert.Throws<Exception>(fun () -> Files.writeFile (Path.Combine(root, "output")) "../escaped-pipeline-test.txt" "no")
            |> ignore
            Assert.False(File.Exists outside))

    [<Fact>]
    let RewriteFiles_TouchesOnlySelectedExtension () =
        withTempDir (fun root ->
            writeFile (Path.Combine(root, "page.html")) "before"
            writeFile (Path.Combine(root, "style.css")) "css"
            Files.rewriteFiles root ".html" (fun _ -> "after")
            Assert.Equal("after", File.ReadAllText(Path.Combine(root, "page.html")))
            Assert.Equal("css", File.ReadAllText(Path.Combine(root, "style.css"))))

    [<Fact>]
    let LoadJson_ReturnsNestedValues () =
        withTempDir (fun root ->
            writeFile (Path.Combine(root, "data.json")) """{"name":"zest","items":[1,2]}"""
            let data = Data.loadJson root "data.json" :?> System.Collections.Generic.IDictionary<string, obj>
            Assert.Equal("zest", data.["name"].ToString()))

    [<Fact>]
    let MarkdownAndFormatting_AreUsableWithoutSiteContext () =
        Assert.Contains("<h2", Markdown.toHtml "## Heading")
        Assert.Equal("a {color:red}", Formatting.minifyCss "a { color: red; }")

    [<Fact>]
    let Run_StagesPassStateInOrder () =
        let pipeline =
            Pipeline.Empty
                .Then("add-one", fun state -> Ok(state + 1))
                .ThenTransform("double", fun state -> state * 2)
        Assert.Equal(Ok 4, pipeline.Run 1)
        Assert.Equal<string list>([ "add-one"; "double" ], pipeline.StageNames)

    [<Fact>]
    let Run_FailureStopsAndReportsPosition () =
        let mutable reached = false
        let pipeline =
            Pipeline.Empty
                .Then("first", fun state -> Ok state)
                .Then("second", fun _ -> Error "broken")
                .Then("third", fun state -> reached <- true; Ok state)
        match pipeline.Run 0 with
        | Ok _ -> Assert.Fail("expected the pipeline to fail")
        | Error failure ->
            Assert.Equal<string list>([ "first" ], failure.CompletedStages)
            Assert.Equal("second", failure.FailedStage)
            Assert.Equal("broken", failure.Message)
            Assert.False(reached)

    [<Fact>]
    let Run_Exception_IsCapturedAsStageFailure () =
        let pipeline =
            Pipeline.Empty
                .Then("throws", fun (_: int) -> failwith "boom")
        match pipeline.Run 0 with
        | Ok _ -> Assert.Fail("expected the pipeline to fail")
        | Error failure ->
            Assert.Equal("throws", failure.FailedStage)
            Assert.Equal("boom", failure.Message)
