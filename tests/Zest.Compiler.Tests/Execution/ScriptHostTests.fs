namespace Zest.Compiler.Tests.Execution

open System
open System.Collections.Generic
open Xunit
open Zest.Compiler.Execution
open Zest.Compiler.Model
open Zest.Tests.TestSupport

module ScriptHostTests =

    [<Fact>]
    let FsharpLiteral_SimpleString_IsQuoted () =
        Assert.Equal("\"hello\"", ScriptHost.fsharpLiteral "hello")

    [<Fact>]
    let FsharpLiteral_Null_IsEmptyString () =
        Assert.Equal("\"\"", ScriptHost.fsharpLiteral null)

    [<Fact>]
    let FsharpLiteral_EscapesControlCharacters () =
        Assert.Equal("\"a\\\"b\\\\c\\n\\r\\t\"", ScriptHost.fsharpLiteral "a\"b\\c\n\r\t")

    [<Fact>]
    let FsharpLiteral_ResultWriterSource_ContainsLiteralPath () =
        let source = ScriptHost.resultWriterSource "C:\\tmp\\result.json"
        Assert.Contains("C:\\\\tmp\\\\result.json", source)

    [<Fact>]
    let CompletionSource_UsesExpectedMarker () =
        Assert.Equal("__writeCompleted ()", ScriptHost.completionCall)
        Assert.Contains("__writeCompleted", ScriptHost.completionWriterSource "done.txt")
