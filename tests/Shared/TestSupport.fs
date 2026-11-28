module Zest.Tests.TestSupport

open System
open System.IO
open Xunit

// The compiler keeps process-wide caches and error sinks. xUnit would otherwise
// run test classes in parallel and let one test see another test's state, so
// every test assembly that links this file disables parallelisation.
[<assembly: CollectionBehavior(DisableTestParallelization = true)>]
do ()

/// xUnit overload resolution is ambiguous for F# lists; compare structurally.
let assertListEqual<'T when 'T: equality> (expected: 'T list) (actual: 'T list) =
    Assert.True((expected = actual), sprintf "Expected %A but got %A" expected actual)

let assertNotEqual (expected: 'T) (actual: 'T) = Assert.True(expected <> actual)

let contains (needle: string) (text: string) =
    text.Contains(needle, StringComparison.Ordinal)

let notContains (needle: string) (text: string) = not (contains needle text)

/// Create an isolated directory and always remove it, even when the test fails.
let withTempDir (action: string -> unit) =
    let dir = Path.Combine(Path.GetTempPath(), "zest-tests-" + Guid.NewGuid().ToString("N"))
    Directory.CreateDirectory dir |> ignore
    try action dir
    finally
        if Directory.Exists dir then Directory.Delete(dir, true)

let writeFile (path: string) (content: string) =
    let parent = Path.GetDirectoryName path
    if not (String.IsNullOrEmpty parent) then Directory.CreateDirectory parent |> ignore
    File.WriteAllText(path, content)
