module Zest.Tests.ZessSupport

open Zest.Zess

/// Reset every global Zess cache before a test that compiles source.
let resetCaches () =
    Zess.clearCaches ()
    Parser.clearCache ()
    CssWriter.CompileCache.clearCache ()
    CoreParser.clearErrors ()

/// Compile source with a clean global state.
let cssOf (source: string) =
    resetCaches ()
    Zess.processText source
