namespace Zest.Compiler.Tests.Build

open System
open System.Collections.Generic
open Xunit
open Zest.Compiler.Build
open Zest.Compiler.Model
open Zest.Tests.TestSupport

module FrontMatterParserTests =

    [<Fact>]
    let ParseToml_ReadsTitleTagsAndBody () =
        let text = "+++\r\ntitle = \"Hello\"\r\ntags = [\"fsharp\", \"ssg\"]\r\ndraft = true\r\n+++\r\nBody text"
        let meta, body = FrontMatterParser.parseToml text
        Assert.Equal(Some "Hello", meta.Title)
        assertListEqual [ "fsharp"; "ssg" ] meta.Tags
        Assert.True(meta.Draft)
        Assert.Equal("Body text", body)

    [<Fact>]
    let ParseToml_ReadsSlugOverride () =
        let text = "+++\ntitle = \"Hello\"\nslug = \"guides/install\"\n+++\nBody"
        let meta, _ = FrontMatterParser.parseToml text
        Assert.Equal(Some "guides/install", meta.Slug)

    [<Fact>]
    let ParseToml_CategoryIsNotDuplicatedInExtra () =
        let text = "+++\ncategory = \"news\"\n+++\nBody"
        let meta, _ = FrontMatterParser.parseToml text
        assertListEqual [ "news" ] meta.Categories
        Assert.False(meta.Extra.ContainsKey "category")

    [<Fact>]
    let ParseToml_InvalidHeader_DegradesToPlainContent () =
        let text = "+++ no closing delimiter\nbody"
        let _, body = FrontMatterParser.parseToml text
        Assert.Equal(text, body)

    [<Fact>]
    let ParseFsxComments_ReadsDirectives () =
        let text = "// @title Hello\n// @tags fsharp, ssg\n// @weight 3\nlet x = 1"
        let meta = FrontMatterParser.parseFsxComments text
        Assert.Equal(Some "Hello", meta.Title)
        assertListEqual [ "fsharp"; "ssg" ] meta.Tags
        Assert.Equal(Some 3, meta.Weight)

    [<Fact>]
    let ParseHtmlComments_ReadsDirectivesAndStripsThem () =
        let text = "<!-- @title Hello -->\n<!-- @layout post -->\n<p>Body</p>"
        let meta, body = FrontMatterParser.parseHtmlComments text
        Assert.Equal(Some "Hello", meta.Title)
        Assert.Equal(Some "post", meta.Layout)
        Assert.DoesNotContain("@title", body)
        Assert.Contains("<p>Body</p>", body)

    [<Fact>]
    let Parse_UnsupportedExtension_LeavesTextUnchanged () =
        let meta, body = FrontMatterParser.parse ".txt" "plain body"
        Assert.Equal(ContentMeta.empty, meta)
        Assert.Equal("plain body", body)

    [<Fact>]
    let ApplyDefault_OnlyFillsUnsetFields () =
        let meta = { ContentMeta.empty with Title = Some "Set" }
        let withDefault = FrontMatterParser.applyDefault meta "title" "Default"
        let withLayout = FrontMatterParser.applyDefault withDefault "layout" "post"
        Assert.Equal(Some "Set", withDefault.Title)
        Assert.Equal(Some "post", withLayout.Layout)

    [<Fact>]
    let Parse_EmptyInput_ReturnsEmptyMeta () =
        let meta, body = FrontMatterParser.parse ".md" ""
        Assert.Equal(ContentMeta.empty, meta)
        Assert.Equal("", body)
