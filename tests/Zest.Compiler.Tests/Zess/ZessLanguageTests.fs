namespace Zest.Compiler.Tests.Zess

open System
open System.Collections.Generic
open Xunit
open Zest.Compiler.Zess
open Zest.Tests.TestSupport
open Zest.Tests.CompilerSupport

module ZessLanguageTests =

    // ── End-to-end compilation (ported from the original console runner) ──

    [<Fact>]
    let ProcessText_VariablesAndColorFunctions_AreResolved () =
        Assert.Contains("color: #3b82f6;", cssOf "$primary: #3b82f6\r\n.a { color: $primary; }")

    [<Fact>]
    let ProcessText_MixinWithParameters_ExpandsBody () =
        let css = cssOf "@mixin c($p) {\r\n  padding: $p;\r\n}\r\n.a {\r\n  @include c(16px);\r\n}"
        Assert.Contains("padding: 16px;", css)

    [<Fact>]
    let ProcessText_CalcExpression_EvaluatesArithmetic () =
        Assert.Contains("calc(25px)", cssOf "$w: 100px;\r\n.a { width: calc($w / 4); }")

    [<Fact>]
    let ProcessText_EachMapExpansion_GeneratesAllSelectors () =
        let css = cssOf "$palette: (primary: #3b82f6, accent: #ef4444);\r\n@each $k, $v in $palette {\r\n  .text-#{$k} { color: $v; }\r\n}"
        Assert.Contains(".text-primary", css)
        Assert.Contains("#3b82f6", css)
        Assert.Contains(".text-accent", css)

    [<Fact>]
    let ProcessText_ElseIfFalseCondition_UsesFinalElse () =
        let css = cssOf "@if 1 > 2 {\r\n  .a { color: red }\r\n} @else if 1 > 2 {\r\n  .b { color: green }\r\n} @else {\r\n  .c { color: blue }\r\n}"
        Assert.DoesNotContain(".b", css)
        Assert.Contains(".c", css)

    [<Fact>]
    let ProcessText_ElseIfTrueCondition_UsesMatchingBranch () =
        let css = cssOf "@if 1 > 2 {\r\n  .a { color: red }\r\n} @else if 3 > 2 {\r\n  .b { color: green }\r\n} @else {\r\n  .c { color: blue }\r\n}"
        Assert.Contains(".b", css)
        Assert.DoesNotContain(".c", css)

    [<Fact>]
    let ProcessText_ApplyCompositionClass_ExpandsUtilities () =
        Assert.Contains("align-items: center;", cssOf ".x {\r\n  @apply flex-center;\r\n}")

    [<Fact>]
    let ProcessText_AmpersandInMiddleOfSelector_PreservesParent () =
        Assert.Contains(".active .card", cssOf ".card {\r\n  .active & { color: red }\r\n}")

    [<Fact>]
    let ProcessText_NestedSupports_KeepsParentSelector () =
        let css = cssOf ".card {\r\n  @supports (display: grid) {\r\n    display: grid;\r\n  }\r\n}"
        Assert.Contains(".card {\n  display: grid;", css)

    [<Fact>]
    let ProcessText_CrlfInput_EmitsLfOnly () =
        // Output is compared byte for byte by deploy tooling, so the writer
        // emits LF on every host even when the source arrives with CRLF.
        let css = cssOf ".card {\r\n  color: red;\r\n}"
        Assert.Contains(".card {\n  color: red;\n}", css)
        Assert.DoesNotContain("\r", css)

    [<Fact>]
    let ProcessText_BuiltinAll_StaysWithin2020FieldBaseline () =
        let css = cssOf "@use \"zest:all\";\r\n.probe { color: red; }"
        let forbidden =
            [ "aspect-ratio:"; "backdrop-filter:"; "margin-inline:"; "padding-inline:"
              "margin-block:"; "padding-block:"; "inset:"; "color-mix("; "oklch("; "@container"; "@layer" ]
        for field in forbidden do
            Assert.DoesNotContain(field, css)

    [<Fact>]
    let ProcessText_BuiltinUtilities_GapUsesSiblingMargins () =
        let css = cssOf "@use \"zest:utilities\";\r\n.probe { color: red; }"
        Assert.Contains(".gap-1 > * + *", css)
        Assert.Contains("margin-left: 0.25rem;", css)

    [<Fact>]
    let ProcessText_HueComplementFunction_RotatesHue () =
        Assert.Contains("#00ffff", cssOf ".a { color: hue-complement(#ff0000); }")

    [<Fact>]
    let ProcessTextWithMap_ProducesBase64SourceMap () =
        resetCaches ()
        let css, map = Zess.processTextWithMap "sample.zess" ".a { color: red; }"
        Assert.Contains("sourceMappingURL=data:application/json;base64,", css)
        Assert.Contains("\"mappings\"", map)
        Assert.Contains("\"sources\":[\"sample.zess\"]", map)

    [<Fact>]
    let ParseErrors_AreNotCachedBetweenCalls () =
        Parser.clearCache ()
        CoreParser.clearErrors ()
        let bad = ".a {\r\n  color: red;\r\n  ???\r\n}"
        Parser.parse bad |> ignore
        let first = CoreParser.getErrors().Length
        Parser.parse bad |> ignore
        Assert.True(first > 0)
        Assert.True(CoreParser.getErrors().Length > 0)

    [<Fact>]
    let ErrorBag_IsIsolatedAfterClear () =
        CoreParser.clearErrors ()
        Assert.Empty(CoreParser.getErrors ())

    [<Fact>]
    let ProcessText_EmptyAndComments_ProduceEmptyCss () =
        Assert.Equal("", cssOf "")
        Assert.Equal("", cssOf "/* only a comment */")

    [<Fact>]
    let ProcessText_InvalidColorFunction_DoesNotThrow () =
        let css = cssOf ".a { color: lighten(nope, 10%); }"
        Assert.Contains(".a", css)

    // ── Expression resolution ──

    [<Fact>]
    let MathEvaluator_EvalOutsideCalc_LeavesValueUntouched () =
        Assert.Equal("16px/1.65", MathEvaluator.eval "16px/1.65" (dict []))

    [<Fact>]
    let MathEvaluator_EvalSimpleDivision_PreservesUnit () =
        Assert.Equal("calc(25px)", MathEvaluator.eval "calc(100px / 4)" (dict []))

    [<Fact>]
    let MathEvaluator_EvalWithVariables_ResolvesVariables () =
        let vars = dict [ "w", "100px" ]
        Assert.Equal("calc(25px)", MathEvaluator.eval "calc($w / 4)" vars)

    [<Fact>]
    let MathEvaluator_IncompatibleUnits_FallsBackToOriginal () =
        Assert.Equal("calc(100% - 2rem)", MathEvaluator.eval "calc(100% - 2rem)" (dict []))

    [<Fact>]
    let MathEvaluator_DivisionByZero_FallsBackToOriginal () =
        Assert.Equal("calc(1px / 0)", MathEvaluator.eval "calc(1px / 0)" (dict []))

    [<Fact>]
    let MathEvaluator_MalformedNumber_FallsBackToOriginal () =
        Assert.Equal("calc(.)", MathEvaluator.eval "calc(.)" (dict []))

    [<Fact>]
    let BuiltinFunctions_PercentageAndStringFunctions () =
        let vars = dict []
        Assert.Equal("50%", BuiltinFunctions.resolve "percentage(0.5)" vars)
        Assert.Equal("HELLO", BuiltinFunctions.resolve "to-upper(hello)" vars)
        Assert.Equal("5", BuiltinFunctions.resolve "str-length(hello)" vars)

    [<Fact>]
    let BuiltinFunctions_ListNth_SupportsNegativeIndex () =
        Assert.Equal("b", BuiltinFunctions.resolve "list-nth(a b c, -2)" (dict []))

    [<Fact>]
    let BuiltinFunctions_Abs_PreservesUnit () =
        Assert.Equal("12px", BuiltinFunctions.resolve "abs(-12px)" (dict []))

    [<Fact>]
    let Evaluator_ResolveBareVars_KnownVariableIsExpanded () =
        let vars = dict [ "primary", "#fff" ]
        Assert.Equal("color: #fff", Evaluator.resolveBareVars "color: primary" vars)

    [<Fact>]
    let Evaluator_ResolveBareVars_CssKeywordsAreNotVariables () =
        let vars = dict [ "auto", "WRONG" ]
        Assert.Equal("auto", Evaluator.resolveBareVars "auto" vars)

    [<Fact>]
    let Evaluator_ValueShorthand_ExpandsUnitPrefixes () =
        Assert.Equal("2rem", Evaluator.ValueShorthand.resolveToken "2r")
        Assert.Equal("5%", Evaluator.ValueShorthand.resolveToken "5p")

    [<Fact>]
    let Evaluator_NormalizePropertyValue_IsDeterministic () =
        Assert.Equal(Evaluator.normalizePropertyValue "color" "red", Evaluator.normalizePropertyValue "color" "red")

    // ── Parser / writer primitives ──

    [<Fact>]
    let CoreParser_StripComments_RemovesBlockAndLineComments () =
        let text = "/* block */\na { color: red; } // trailing"
        let stripped = CoreParser.stripComments text
        Assert.DoesNotContain("block", stripped)
        Assert.DoesNotContain("trailing", stripped)

    [<Fact>]
    let CoreParser_ParseMapValue_ParsesPairs () =
        match CoreParser.parseMapValue "(primary: red, accent: blue)" with
        | Some pairs ->
            Assert.True(pairs |> List.contains ("primary", "red"))
            Assert.True(pairs |> List.contains ("accent", "blue"))
        | None -> Assert.Fail "Expected a map"

    [<Fact>]
    let CoreParser_ExtractVars_ReadsDollarDeclarations () =
        let vars = CoreParser.extractVars [ "$primary: #fff"; "a { color: red; }" ]
        Assert.Equal("#fff", vars.["primary"])

    [<Fact>]
    let CoreParser_ResolveVars_SubstitutesDollarSyntax () =
        let vars = dict [ "size", "12px" ]
        Assert.Equal("12px", CoreParser.resolveVars "$size" vars)

    [<Fact>]
    let CoreParser_ParseDecl_ReadsImportantFlag () =
        let decl = CoreParser.parseDecl "color: red !important;" 7 (dict [])
        Assert.True(decl.IsSome)
        Assert.Equal("color", decl.Value.Property)
        Assert.Equal("red", decl.Value.Value)
        Assert.True(decl.Value.Important)
        Assert.Equal(7, decl.Value.Pos.Line)

    [<Fact>]
    let CoreParser_GetIndent_CountsLeadingSpaces () =
        Assert.Equal(4, CoreParser.getIndent "    color: red;")

    [<Fact>]
    let CoreParser_DetectMode_HandlesEmptyInput () =
        CoreParser.detectMode [||] |> ignore

    [<Fact>]
    let Parser_ParseSource_ReturnsNodesAndVariables () =
        let nodes, vars = Parser.parseSource "$x: 1px;\r\n.a { width: $x; }"
        Assert.True(nodes.Length > 0)
        Assert.Equal("1px", vars.["x"])

    [<Fact>]
    let CssWriter_Compile_WritesDeclarations () =
        let nodes = Parser.parse ".a { color: red; }"
        let css = CssWriter.compile nodes (dict [])
        Assert.Contains(".a", css)
        Assert.Contains("color: red;", css)

    [<Fact>]
    let CssWriter_CompileWithMap_IncludesSourceName () =
        let nodes = Parser.parse ".a { color: red; }"
        let css, map = CssWriter.compileWithMap "sample.zess" nodes (dict [])
        Assert.Contains(".a", css)
        Assert.Contains("sample.zess", map)

    [<Fact>]
    let BuiltinStyles_ExposeUtilityCss () =
        Assert.Contains(".gap-1", BuiltinStyles.builtinUtilities)
        Assert.False(String.IsNullOrWhiteSpace BuiltinStyles.cssReset)

    [<Fact>]
    let UseResolver_BuiltinModules_AreResolved () =
        Assert.True((UseResolver.resolveUse "zest:utilities").IsSome)
        Assert.True((UseResolver.resolveUse "zest:all").IsSome)

    [<Fact>]
    let UseResolver_UnknownModule_ReturnsNone () =
        Assert.True((UseResolver.resolveUse "zest:does-not-exist").IsNone)

    [<Fact>]
    let ProcessFile_CompilesFromDisk_AndReusesCache () =
        withTempDir (fun dir ->
            resetCaches ()
            let source = System.IO.Path.Combine(dir, "main.zess")
            writeFile source ".a { color: red; }"
            Assert.Contains("color: red;", Zess.processFile source)
            Assert.Contains("color: red;", Zess.processFile source))

    [<Fact>]
    let ProcessFileTo_WritesCompiledCssToTarget () =
        withTempDir (fun dir ->
            resetCaches ()
            let source = System.IO.Path.Combine(dir, "main.zess")
            let target = System.IO.Path.Combine(dir, "out", "main.css")
            writeFile source ".a { color: blue; }"
            Zess.processFileTo source target |> ignore
            Assert.Contains("color: blue;", System.IO.File.ReadAllText target))

    [<Fact>]
    let BundleService_MissingAssetsDirectory_ReturnsZero () =
        withTempDir (fun dir ->
            Assert.Equal(0, BundleService.processZessFiles (System.IO.Path.Combine(dir, "missing")) dir))

    [<Fact>]
    let BundleService_CompilesEveryZessFile () =
        withTempDir (fun dir ->
            resetCaches ()
            let assets = System.IO.Path.Combine(dir, "assets")
            let output = System.IO.Path.Combine(dir, "_site")
            writeFile (System.IO.Path.Combine(assets, "one.zess")) ".a { color: red; }"
            writeFile (System.IO.Path.Combine(assets, "nested", "two.zess")) ".b { color: blue; }"
            writeFile (System.IO.Path.Combine(assets, "ignored.css")) ".c { color: green; }"
            Assert.Equal(2, BundleService.processZessFiles assets output)
            Assert.True(System.IO.File.Exists(System.IO.Path.Combine(output, "assets", "one.css")))
            Assert.True(System.IO.File.Exists(System.IO.Path.Combine(output, "assets", "nested", "two.css"))))

    [<Theory>]
    [<InlineData("@media (min-width: 768px) { .a { color: red; } }", "@media")>]
    [<InlineData("@keyframes fade { from { opacity: 0 } to { opacity: 1 } }", "@keyframes")>]
    [<InlineData("@font-face { font-family: X; src: url(x.woff2); }", "@font-face")>]
    [<InlineData("@supports (display: grid) { .a { display: grid; } }", "@supports")>]
    [<InlineData(".a:hover { color: red; }", ".a:hover")>]
    [<InlineData(".a { color: red !important; }", "!important")>]
    let ProcessText_AtRulesAndSelectors_AreEmitted (source: string) (expected: string) =
        Assert.Contains(expected, cssOf source)

    [<Fact>]
    let ProcessText_ForLoop_GeneratesEveryIteration () =
        let css = cssOf "@for $i from 1 through 3 {\r\n  .col-#{$i} { width: 1px; }\r\n}"
        Assert.Contains(".col-1", css)
        Assert.Contains(".col-3", css)

    [<Fact>]
    let ProcessText_ExportDeclaresCssCustomProperty () =
        let css = cssOf "$x: 4px;\r\n@export $x;\r\n.a { margin: $x; }"
        Assert.Contains("--x", css)

    [<Fact>]
    let ProcessText_Extend_ReusesSelector () =
        let css = cssOf ".base { color: red; }\r\n.a { @extend .base; }"
        Assert.Contains(".base", css)

    [<Fact>]
    let ProcessText_NestedAndPseudoSelectors_AreFlattened () =
        let css = cssOf ".card {\r\n  &:hover { color: red; }\r\n  .title { font-weight: bold; }\r\n}"
        Assert.Contains(".card:hover", css)
        Assert.Contains(".card .title", css)

    [<Fact>]
    let ProcessText_EmptyRule_DoesNotThrow () =
        Assert.DoesNotContain("undefined", cssOf ".empty { }")
