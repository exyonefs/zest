namespace Zest.Markup.Tests

open System
open System.IO
open Xunit
open Zest.Markup
open Zest.Tests.TestSupport

module DslTests =

    [<Fact>]
    let HtmlEncode_EscapesHtmlMetacharacters () =
        Assert.Equal("&lt;b&gt;&amp;&quot;", Dsl.htmlEncode "<b>&\"")

    [<Fact>]
    let TextAndRaw_OnlyTextIsEncoded () =
        Assert.Equal("&lt;b&gt;", Dsl.text "<b>")
        Assert.Equal("<b>", Dsl.raw "<b>")

    [<Fact>]
    let Attr_EncodesValue () =
        Assert.Equal("title=\"a&amp;b\"", Dsl.attr "title" "a&b")

    [<Fact>]
    let Elem_JoinsAttributesAndChildren () =
        let html = Dsl.elem "div" [ Dsl.attr "id" "main" ] [ Dsl.text "hi" ]
        Assert.Equal("<div id=\"main\">hi</div>", html)

    [<Fact>]
    let VoidElem_VoidTagsHaveNoClosingTag () =
        Assert.Equal("<br />", Dsl.voidElem "br" [])
        Assert.Equal("<img src=\"a.png\" alt=\"a\" />", Dsl.img "a.png" "a")

    [<Fact>]
    let VoidElem_NonVoidTag_FallsBackToExplicitClose () =
        Assert.Equal("<script></script>", Dsl.voidElem "script" [])

    [<Fact>]
    let ClassShortcuts_CAndClass_AreByteIdentical () =
        Assert.Equal(Dsl.divClass "card" [], Dsl.divC "card" [])
        Assert.Equal(Dsl.aClass "link" "https://x" [], Dsl.aC "link" "https://x" [])

    [<Fact>]
    let DslSugar_ConditionalsAndDefaults () =
        Assert.Equal("yes", DslSugar.cond true "yes" "no")
        Assert.Equal("fallback", DslSugar.defaultTo "fallback" "")
        Assert.Equal("b", DslSugar.coalesceStr [ ""; null; "b" ])
        Assert.Equal("x", DslSugar.whenTrue true "x")
        Assert.Equal("", DslSugar.whenTrue false "x")

    [<Fact>]
    let DslSugar_SwitchAndMatchCond_UseFirstMatch () =
        Assert.Equal("two", DslSugar.switchValue "B" [ "a", "one"; "b", "two" ] "other")
        Assert.Equal("other", DslSugar.switchValue "z" [ "a", "one" ] "other")
        Assert.Equal("first", DslSugar.matchCond [ false, "no"; true, "first" ] "fallback")

    [<Fact>]
    let DslSugar_LoopsAndJoins () =
        Assert.Equal("1\n2\n3", DslSugar.yieldBlock [ "1"; "2"; "3" ])
        Assert.Equal("123", DslSugar.yieldInline [ "1"; "2"; "3" ])
        Assert.Equal("aaa", DslSugar.repeatStr 3 "a")
        Assert.Equal("a, b", DslSugar.joinComma [ "a"; "b" ])
