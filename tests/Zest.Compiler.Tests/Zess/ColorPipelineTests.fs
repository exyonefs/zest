namespace Zest.Compiler.Tests.Zess

open Xunit
open Zest.Compiler.Zess
open Zest.Tests.TestSupport

module ColorPipelineTests =

    [<Fact>]
    let Lighten_IncreaseBrightness_ClampsAtWhite () =
        Assert.Equal("#191919", ColorPipeline.lighten "#000000" 10)
        Assert.Equal("#ffffff", ColorPipeline.lighten "#ffffff" 50)

    [<Fact>]
    let Darken_DecreaseBrightness_ClampsAtBlack () =
        Assert.Equal("#e6e6e6", ColorPipeline.darken "#ffffff" 10)
        Assert.Equal("#000000", ColorPipeline.darken "#000000" 50)

    [<Fact>]
    let Alpha_ValidHex_ProducesRgbaString () =
        Assert.Equal("rgba(255,0,0,0.50)", ColorPipeline.alpha "#ff0000" 0.5)

    [<Fact>]
    let Mix_TwoColors_UsesPercentageWeight () =
        Assert.Equal("#7f007f", ColorPipeline.mix "#ff0000" "#0000ff" 50)

    [<Fact>]
    let Mix_ZeroAndHundred_ReturnAnEndColor () =
        Assert.Equal("#ff0000", ColorPipeline.mix "#ff0000" "#0000ff" 100)
        Assert.Equal("#0000ff", ColorPipeline.mix "#ff0000" "#0000ff" 0)

    [<Fact>]
    let Complement_PerChannelInversion () =
        Assert.Equal("#00ffff", ColorPipeline.complement "#ff0000")
        Assert.Equal(ColorPipeline.complement "#ff0000", ColorPipeline.invert "#ff0000")

    [<Fact>]
    let Grayscale_UsesPerceivedLuminance () =
        Assert.Equal("#4c4c4c", ColorPipeline.grayscale "#ff0000")

    [<Fact>]
    let HueComplement_RotatesHueBy180Degrees () =
        Assert.Equal("#00ffff", ColorPipeline.hueComplement "#ff0000")
        Assert.Equal("#ff0000", ColorPipeline.hueComplement "#00ffff")

    [<Fact>]
    let Desaturate_ZeroPercent_ReturnsOriginal () =
        Assert.Equal("#ff0000", ColorPipeline.desaturate "#ff0000" 0)

    [<Fact>]
    let Saturate_Color_ChangesChannels () =
        assertNotEqual "#ff0000" (ColorPipeline.saturate "#808080" 100)

    [<Fact>]
    let TintAndShade_BlendWithWhiteAndBlack () =
        Assert.Equal("#ff7f7f", ColorPipeline.tint "#ff0000" 50)
        Assert.Equal("#7f0000", ColorPipeline.shade "#ff0000" 50)

    [<Fact>]
    let Transparentize_AlphaIsInverted () =
        Assert.Equal("rgba(255,0,0,0.30)", ColorPipeline.transparentize "#ff0000" 0.7)

    [<Fact>]
    let RgbAndRgba_FormatComponents () =
        Assert.Equal("rgb(1,2,3)", ColorPipeline.rgb 1 2 3)
        Assert.Equal("rgba(1,2,3,0.25)", ColorPipeline.rgba 1 2 3 0.25)

    [<Fact>]
    let HslAndHsla_FormatComponents () =
        Assert.Equal("hsl(120,50%,40%)", ColorPipeline.hsl 120.0 50.0 40.0)
        Assert.Equal("hsla(120,50%,40%,0.50)", ColorPipeline.hsla 120.0 50.0 40.0 0.5)

    [<Fact>]
    let ScaleColorByAmount_ZeroLeavesColorUnchanged () =
        Assert.Equal("#123456", ColorPipeline.scaleColorByAmount "#123456" 0)
        Assert.Equal(ColorPipeline.lighten "#123456" 10, ColorPipeline.scaleColorByAmount "#123456" 10)
        Assert.Equal(ColorPipeline.darken "#123456" 10, ColorPipeline.scaleColorByAmount "#123456" -10)

    [<Fact>]
    let ContrastColor_BrightBackground_GetsBlackText () =
        Assert.Equal("#000000", ColorPipeline.contrastColor "#ffffff")
        Assert.Equal("#000000", ColorPipeline.contrastColor "#ffff00")

    [<Fact>]
    let ContrastColor_DarkBackground_GetsWhiteText () =
        Assert.Equal("#ffffff", ColorPipeline.contrastColor "#000000")
        Assert.Equal("#ffffff", ColorPipeline.contrastColor "#123456")

    [<Theory>]
    [<InlineData("not-a-color")>]
    [<InlineData("#xyz")>]
    [<InlineData("#12345")>]
    let InvalidColor_FunctionsReturnInputUnchanged (input: string) =
        Assert.Equal(input, ColorPipeline.lighten input 10)
        Assert.Equal(input, ColorPipeline.darken input 10)
        Assert.Equal(input, ColorPipeline.alpha input 0.5)
        Assert.Equal(input, ColorPipeline.complement input)
        Assert.Equal(input, ColorPipeline.grayscale input)
        Assert.Equal(input, ColorPipeline.contrastColor input)

    [<Fact>]
    let ShortHex_IsExpanded () =
        Assert.Equal("#ffffff", ColorPipeline.lighten "#fff" 100)

    [<Fact>]
    let Resolve_MultipleFunctionCalls_AreReplaced () =
        Assert.Equal("#00ffff / #000000", ColorPipeline.resolve "complement(#ff0000) / contrast-color(#ffffff)")

    [<Fact>]
    let Resolve_NoFunctions_ReturnsInputUnchanged () =
        Assert.Equal("1px solid red", ColorPipeline.resolve "1px solid red")
