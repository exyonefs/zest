namespace Zest.Compiler.Tests.Build

open System
open System.Collections.Generic
open Xunit
open Zest.Compiler.Build
open Zest.Compiler.Model
open Zest.Tests.TestSupport

module ArchiveSupportTests =

    [<Fact>]
    let StripFrontMatter_RemovesDirectiveLines () =
        let text = "<!-- @title Archive -->\n<!-- @layout default -->\n<h1>Posts</h1>"
        Assert.Equal("<h1>Posts</h1>", ArchiveSupport.stripFrontMatter text)

    [<Fact>]
    let StripFrontMatter_KeepsRegularComments () =
        let text = "<!-- regular comment -->\n<h1>Posts</h1>"
        Assert.Contains("regular comment", ArchiveSupport.stripFrontMatter text)
