namespace Zest.Zess.Tests

open System
open System.IO
open Xunit
open Zest.Zess
open Zest.Tests.TestSupport

module CompilerTests =

    let private file (dir: string) (relative: string) (text: string) =
        writeFile (Path.Combine(dir, relative)) text

    let private builder (dir: string) =
        ZessBuilder(ZessBuildOptions.Create(dir))

    [<Fact>]
    let Bundle_ComposesOrderedLayersAndSkipsPartials () =
        withTempDir (fun dir ->
            file dir "reset.css" ".reset { color: red; }\n"
            file dir "parts/b.zess" ".b { color: green; }\n"
            file dir "parts/a.zess" ".a { color: blue; }\n"
            file dir "parts/_skip.zess" ".skip { color: pink; }\n"
            file dir "main.zess" """
@bundle "./reset.css" into layer(base);
@bundle "./parts/*.zess" except "**/_*.zess" into layer(components);
.main { color: black; }
"""
            let result = (builder dir).BuildFile(Path.Combine(dir, "main.zess"))
            Assert.True(result.Success, String.Join("\n", result.Diagnostics))
            let css = result.Outputs.[0].Css
            Assert.StartsWith("@layer base, components;", css)
            Assert.Contains(".reset", css)
            Assert.Contains(".a", css)
            Assert.Contains(".b", css)
            Assert.DoesNotContain(".skip", css)
            Assert.True(css.IndexOf(".reset", StringComparison.Ordinal) < css.IndexOf(".a", StringComparison.Ordinal))
            Assert.True(css.IndexOf(".a", StringComparison.Ordinal) < css.IndexOf(".b", StringComparison.Ordinal))
            Assert.True(css.IndexOf(".b", StringComparison.Ordinal) < css.IndexOf(".main", StringComparison.Ordinal))
            Assert.Equal<string list>([ "base"; "components" ], result.Outputs.[0].Layers))

    [<Fact>]
    let Use_ImportsDefinitionsWithoutEmittingModuleCss () =
        withTempDir (fun dir ->
            file dir "tokens.zess" """
$primary: #123456 !default;
.tokens-only { display: none; }
"""
            file dir "mix.zess" """
@mixin space($v) {
  padding: $v;
}
.mixin-only { display: flex; }
"""
            file dir "main.zess" """
@use "./tokens.zess" as t with ($primary: #ff0000);
@use "./mix.zess" as m;
.card {
  color: $t.primary;
  @include m.space(8px);
}
"""
            let result = (builder dir).BuildFile(Path.Combine(dir, "main.zess"))
            Assert.True(result.Success, String.Join("\n", result.Diagnostics))
            let css = result.Outputs.[0].Css
            Assert.Contains("color: #ff0000", css)
            Assert.Contains("padding: 8px", css)
            Assert.DoesNotContain(".tokens-only", css)
            Assert.DoesNotContain(".mixin-only", css))

    [<Fact>]
    let Bundle_DuplicateInclusionIsAnError () =
        withTempDir (fun dir ->
            file dir "part.zess" ".part { color: red; }"
            file dir "main.zess" """
@bundle "./part.zess";
@bundle "./part.zess";
"""
            let result = (builder dir).BuildFile(Path.Combine(dir, "main.zess"))
            Assert.False(result.Success)
            Assert.Contains(result.Diagnostics, fun d -> d.Code = "ZES1501")
            Assert.Empty(result.Outputs))

    [<Fact>]
    let Bundle_CycleReportsChain () =
        withTempDir (fun dir ->
            file dir "a.zess" "@bundle \"./b.zess\";\n.a { color: red; }"
            file dir "b.zess" "@bundle \"./a.zess\";\n.b { color: blue; }"
            let result = (builder dir).BuildFile(Path.Combine(dir, "a.zess"))
            Assert.False(result.Success)
            Assert.Contains(result.Diagnostics, fun d -> d.Code = "ZES1402" && d.Message.Contains("a.zess")))

    [<Fact>]
    let Build_ReusesFragmentsByContentEvenWhenMetadataLooksUnchanged () =
        withTempDir (fun dir ->
            file dir "shared.zess" ".shared { color: red; }"
            file dir "main.zess" "@bundle \"./shared.zess\";\n.main { color: black; }"
            let b = builder dir
            let first = b.BuildFile(Path.Combine(dir, "main.zess"))
            Assert.True(first.Success)
            Assert.True(first.Stats.FragmentsCompiled > 0)
            let second = b.BuildFile(Path.Combine(dir, "main.zess"))
            Assert.True(second.Success)
            Assert.Equal(0, second.Stats.FragmentsCompiled)
            Assert.Equal(0, second.Stats.FilesParsed)

            let path = Path.Combine(dir, "shared.zess")
            let originalWrite = File.GetLastWriteTimeUtc path
            writeFile path ".shared { color: tan; }"
            File.SetLastWriteTimeUtc(path, originalWrite)
            let third = b.BuildFile(Path.Combine(dir, "main.zess"))
            Assert.True(third.Success)
            Assert.Contains("color: tan", third.Outputs.[0].Css)
            Assert.True(third.Stats.FragmentsCompiled > 0))

    [<Fact>]
    let PersistentCache_ReusesAcrossSessions () =
        withTempDir (fun dir ->
            let cache = Path.Combine(dir, ".cache")
            file dir "part.zess" ".part { color: red; }"
            file dir "main.zess" "@bundle \"./part.zess\";\n.main { color: black; }"
            let options = { ZessBuildOptions.Create(dir) with CacheDirectory = Some cache }
            let first = (ZessBuilder options).BuildFile(Path.Combine(dir, "main.zess"))
            Assert.True(first.Success, String.Join("\n", first.Diagnostics))
            let second = (ZessBuilder options).BuildFile(Path.Combine(dir, "main.zess"))
            Assert.True(second.Success)
            Assert.Equal(0, second.Stats.FragmentsCompiled)
            Assert.True(second.Stats.DiskCacheHits > 0))

    [<Fact>]
    let Entry_MultipleRootsShareCompiledFragments () =
        withTempDir (fun dir ->
            file dir "shared.zess" ".shared { color: red; }"
            file dir "a.zess" "@bundle \"./shared.zess\";\n.a { color: black; }"
            file dir "b.zess" "@bundle \"./shared.zess\";\n.b { color: white; }"
            let result = (builder dir).Build([ Path.Combine(dir, "a.zess"); Path.Combine(dir, "b.zess") ])
            Assert.True(result.Success, String.Join("\n", result.Diagnostics))
            Assert.Equal(2, result.Outputs.Length)
            Assert.Equal(3, result.Stats.FragmentsCompiled)
            )

    [<Fact>]
    let RootRelativeAssets_AreRewrittenAndCopiedAtomically () =
        withTempDir (fun dir ->
            file dir "img/logo.png" "not-a-real-png"
            file dir "parts/card.zess" ".card { background: url(\"./../img/logo.png\"); }"
            file dir "main.zess" "@bundle \"./parts/card.zess\";"
            let outDir = Path.Combine(dir, "dist")
            let options = { ZessBuildOptions.Create(dir) with AssetMode = RootRelative }
            let result = (ZessBuilder options).BuildTo([ Path.Combine(dir, "main.zess") ], outDir)
            Assert.True(result.Success, String.Join("\n", result.Diagnostics))
            Assert.Contains("url(\"/img/logo.png\")", result.Outputs.[0].Css)
            Assert.True(File.Exists(Path.Combine(outDir, "img", "logo.png")))
            Assert.True(result.Stats.WrittenBytes > 0L))
