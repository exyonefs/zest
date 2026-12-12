module Zest.Djot.Tests.ReferenceSuite

open System
open System.IO
open System.Text
open Xunit
open Zest.Djot

// ============================================================
// Reference corpus
// ============================================================
// Every `.test` file is the fixture format used by djot.lua: a fenced block
// holds the input, a line containing `.` separates it from the expected
// output, and the closing fence ends the case. Fence options select the
// engine: `m` = event JSON, `a` = pretty AST, `p` = source positions.
//
// `filters.test` is excluded: its cases run user-supplied Lua filters, which
// are not part of the markup engine.

type private Case =
    { File: string
      Line: int
      Options: string
      Input: string
      Expected: string
      HasFilters: bool }

let private loadCases (directory: string) (file: string) : Case list =
    let path = Path.Combine(directory, "reference", file)
    let lines = File.ReadAllLines path
    let cases = ResizeArray<Case>()

    let mutable i = 0
    while i < lines.Length do
        // Skip prose until the next opening fence.
        while i < lines.Length && not (lines.[i].StartsWith("```", StringComparison.Ordinal)) do
            i <- i + 1
        if i < lines.Length then
            let fenceLine = lines.[i]
            let ticks = fenceLine.Length - fenceLine.TrimStart('`').Length
            let options = fenceLine.Substring(ticks).Trim()
            let startLine = i + 1
            i <- i + 1

            let input = StringBuilder()
            while i < lines.Length && lines.[i] <> "." && lines.[i] <> "!" do
                input.Append(lines.[i]).Append('\n') |> ignore
                i <- i + 1

            let mutable hasFilters = false
            let mutable readingFilters = i < lines.Length && lines.[i] = "!"
            while readingFilters do
                readingFilters <- false
                if i < lines.Length && lines.[i] = "!" then
                    hasFilters <- true
                    i <- i + 1
                    while i < lines.Length && lines.[i] <> "." && lines.[i] <> "!" do
                        i <- i + 1
                    if i < lines.Length && lines.[i] = "!" then readingFilters <- true

            // Skip the `.` separator.
            if i < lines.Length then i <- i + 1

            let expected = StringBuilder()
            let closing = String('`', ticks)
            while i < lines.Length && not (lines.[i].StartsWith(closing, StringComparison.Ordinal)) do
                expected.Append(lines.[i]).Append('\n') |> ignore
                i <- i + 1
            // Skip the closing fence.
            if i < lines.Length then i <- i + 1

            cases.Add
                { File = file
                  Line = startLine
                  Options = options
                  Input = input.ToString()
                  Expected = expected.ToString()
                  HasFilters = hasFilters }

    List.ofSeq cases

let private render (case: Case) : string =
    let sourcePos = case.Options.Contains "p"
    if case.Options.Contains "m" then
        Djot.parseAndRenderEvents case.Input
    elif case.Options.Contains "a" then
        let doc =
            if sourcePos then Djot.parseWithSourcePos ignore case.Input
            else Djot.parse case.Input
        Djot.renderAstPretty doc
    else
        let doc =
            if sourcePos then Djot.parseWithSourcePos ignore case.Input
            else Djot.parse case.Input
        Djot.renderHtml doc

let private runFile (file: string) =
    let directory = AppContext.BaseDirectory
    let cases = loadCases directory file |> List.filter (fun c -> not c.HasFilters)
    let failures = ResizeArray<string>()
    for case in cases do
        let actual =
            try render case
            with ex -> sprintf "EXCEPTION: %s\n%s" ex.Message ex.StackTrace
        if actual <> case.Expected then
            failures.Add(
                sprintf "--- %s line %d (options '%s') ---\nINPUT:\n%s\nEXPECTED:\n%s\nACTUAL:\n%s\n"
                    case.File case.Line case.Options case.Input case.Expected actual)
    if failures.Count > 0 then
        Assert.Fail(sprintf "%d of %d cases failed in %s\n\n%s"
                        failures.Count cases.Length file (String.concat "\n" failures))

let private files =
    [ "attributes.test"; "blockquote.test"; "code_blocks.test"; "definition_lists.test"
      "symbol.test"; "emphasis.test"; "escapes.test"; "fenced_divs.test"
      "footnotes.test"; "headings.test"; "insert_delete_mark.test"; "links_and_images.test"
      "lists.test"; "math.test"; "para.test"; "raw.test"; "regression.test"
      "smart.test"; "spans.test"; "sourcepos.test"; "super_subscript.test"
      "tables.test"; "task_lists.test"; "thematic_breaks.test"; "verbatim.test" ]

[<Theory>]
[<InlineData("attributes.test")>]
[<InlineData("blockquote.test")>]
[<InlineData("code_blocks.test")>]
[<InlineData("definition_lists.test")>]
[<InlineData("symbol.test")>]
[<InlineData("emphasis.test")>]
[<InlineData("escapes.test")>]
[<InlineData("fenced_divs.test")>]
[<InlineData("footnotes.test")>]
[<InlineData("headings.test")>]
[<InlineData("insert_delete_mark.test")>]
[<InlineData("links_and_images.test")>]
[<InlineData("lists.test")>]
[<InlineData("math.test")>]
[<InlineData("para.test")>]
[<InlineData("raw.test")>]
[<InlineData("regression.test")>]
[<InlineData("smart.test")>]
[<InlineData("spans.test")>]
[<InlineData("sourcepos.test")>]
[<InlineData("super_subscript.test")>]
[<InlineData("tables.test")>]
[<InlineData("task_lists.test")>]
[<InlineData("thematic_breaks.test")>]
[<InlineData("verbatim.test")>]
let ReferenceFixtures_MatchOriginalImplementation (file: string) = runFile file

[<Fact>]
let ReferenceFixtures_AreAllPresent () =
    for file in files do
        Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, "reference", file)), file)

[<Fact>]
let ReferenceFixtures_CoverTheWholeCorpus () =
    // filters.test is excluded (it executes user-supplied Lua filters), which
    // leaves 252 markup cases. A lower count means the reader silently lost
    // cases; a higher count means the fixtures changed and the expectation
    // below needs updating.
    let total =
        files
        |> List.sumBy (fun file ->
            loadCases AppContext.BaseDirectory file
            |> List.filter (fun c -> not c.HasFilters)
            |> List.length)
    Assert.Equal(252, total)
