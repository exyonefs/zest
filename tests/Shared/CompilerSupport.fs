module Zest.Tests.CompilerSupport

open System.Collections.Generic
open Zest.Compiler.Execution
open Zest.Compiler.Model
open Zest.Compiler.Rendering
open Zest.Compiler.Zess
open Zest.Compiler.Zeta

/// Bring every global cache back to a known state before a test that exercises
/// the Zess pipeline, page store or diagnostics.
let resetCaches () =
    Zess.clearCaches ()
    Parser.clearCache ()
    CssWriter.CompileCache.clearCache ()
    CoreParser.clearErrors ()
    Diagnostics.clear ()
    PageStore.setAllPages []
    PageStore.setDraftPages []
    PageStore.setIncludes (dict [])
    PageStore.setGlobalData (dict [] :> IDictionary<string, obj>)
    EngineHost.clearCaches ()
    EngineHost.clearSearchDirs ()
    FsiRunner.clearCache ()

/// Compile Zess source from a string with a clean global state.
let cssOf (source: string) =
    resetCaches ()
    Zess.processText source
