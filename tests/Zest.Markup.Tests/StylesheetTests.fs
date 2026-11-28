namespace Zest.Markup.Tests

open System
open System.IO
open Xunit
open Zest.Markup
open Zest.Tests.TestSupport

module StylesheetTests =

    [<Fact>]
    let CompileStylesheet_EmitsDeclarations () =
        let rule = Stylesheet.Selectors.body [ Stylesheet.color "#000"; Stylesheet.padding "4px" ]
        let css = Stylesheet.compileStylesheet [ rule ]
        Assert.Contains("body {", css)
        Assert.Contains("color: #000;", css)
        Assert.Contains("padding: 4px;", css)

    [<Fact>]
    let CompileStylesheet_EmitsLfOnly () =
        // Generated CSS is compared byte for byte (deploy diffs, asset hashes),
        // so the writer must not inherit the host's newline.
        let rule = Stylesheet.Selectors.body [ Stylesheet.color "red" ]
        let css = Stylesheet.compileStylesheet [ rule ]
        Assert.Contains("body {\n  color: red;\n}", css)
        Assert.DoesNotContain("\r", css)

    [<Fact>]
    let CompileStylesheetMinified_ProducesSingleLine () =
        let rule = Stylesheet.Selectors.body [ Stylesheet.color "red" ]
        let css = Stylesheet.compileStylesheetMinified [ rule ]
        Assert.Equal("body{color:red}", css)

    [<Fact>]
    let CompileWithDiagnostics_ReportsEmptyRules () =
        let result = Stylesheet.compileStylesheetWithDiagnostics [ { Selector = "a"; Declarations = [] } ]
        Assert.Equal("", result.Css)
        Assert.Single(result.Warnings)

    [<Fact>]
    let ValidateValue_EmptyValue_IsReported () =
        Assert.True((Stylesheet.validateValue "color" "   ").IsSome)
        Assert.True((Stylesheet.validateValue "color" "#fff").IsNone)

    [<Fact>]
    let Validator_BracketChecking () =
        Assert.True(Validator.checkBrackets "a { color: red; }")
        Assert.False(Validator.checkBrackets "a { color: red;")

    [<Fact>]
    let Validator_LevelIsConfigurable () =
        let original = Validator.getLevel ()
        try
            Validator.setLevel CssValidationLevel.Off
            Assert.Equal(CssValidationLevel.Off, Validator.getLevel ())
        finally Validator.setLevel original

    [<Fact>]
    let Scoper_ApplyScope_RewritesSelectors () =
        let css, attr = Scoper.applyScopeWithAttr "data-x" "a { color: red; }"
        Assert.Contains("data-x", attr)
        Assert.Contains("data-x", css)
