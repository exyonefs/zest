module Zest.Zess.Tests.BundleTests

open System.IO
open Xunit
open Zest.Zess
open Zest.Tests.TestSupport
open Zest.Tests.ZessSupport

[<Fact>]
let Bundle_MissingSourceDirectory_ReturnsZero () =
    withTempDir (fun dir ->
        Assert.Equal(0, Bundle.compileDirectory (Path.Combine(dir, "missing")) dir))

[<Fact>]
let Bundle_CompilesEveryStylesheet_AndSkipsPartials () =
    withTempDir (fun dir ->
        resetCaches ()
        let source = Path.Combine(dir, "styles")
        let output = Path.Combine(dir, "_site")
        writeFile (Path.Combine(source, "one.zess")) ".a { color: red; }"
        writeFile (Path.Combine(source, "nested", "two.zess")) ".b { color: blue; }"
        writeFile (Path.Combine(source, "_partial.zess")) ".p { color: green; }"
        Assert.Equal(2, Bundle.compileDirectory source output)
        Assert.True(File.Exists(Path.Combine(output, "one.css")))
        Assert.True(File.Exists(Path.Combine(output, "nested", "two.css")))
        Assert.False(File.Exists(Path.Combine(output, "_partial.css"))))
