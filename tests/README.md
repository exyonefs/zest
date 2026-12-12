# Test suite

## Layout

Unit tests are split into one project per production assembly, so a failure names
the component that owns it. Inside each project the folders mirror `src/` and each
test file targets a single production module.

| Project | Location | Covers |
| --- | --- | --- |
| `Zest.Compiler.Tests` | `tests/Zest.Compiler.Tests` | `Zest.Compiler`: Primitives, Model, Zess, Rendering, Build and Execution. |
| `Zest.Markup.Tests` | `tests/Zest.Markup.Tests` | `Zest.Markup`: DSL, text/date helpers, sequences, stylesheets, SEO/feeds and collection queries. |
| `Zest.Cli.Tests` | `tests/Zest.Cli.Tests` | `Zest.Cli`: command option records and `_config.toml` loading/validation. |
| `Zest.Cli.IntegrationTests` | `tests_external/Zest.Cli.IntegrationTests` | Black-box tests that launch the real `zest` CLI in a separate process against isolated temporary sites (`init`, `zess`, `build`, `clean`, help/version/error paths). |

`tests/Shared` holds helpers linked into every unit-test project so they stay in
sync without a fourth project:

- `TestSupport.fs` — assembly-wide parallelisation switch, structural list
  assertions, isolated temp directories and file writing. It has no product
  dependency, so `Zest.Markup.Tests` and `Zest.Cli.Tests` can link it too.
- `CompilerSupport.fs` — `resetCaches` and `cssOf`, for tests that touch the
  compiler's process-wide caches and error sinks.

Mapping examples:

| Test | Production module |
| --- | --- |
| `Model/SitePathsTests.fs` | `src/Zest.Compiler/Model/SitePaths.fs` |
| `Rendering/EscapeTests.fs` | `src/Zest.Compiler/Rendering/Escape.fs` |
| `Build/LocaleLoaderTests.fs` | `src/Zest.Compiler/Build/LocaleLoader.fs` |
| `ContentHelpersTests.fs` | `src/Zest.Markup/Primitives/Values.fs` (`djot` / `zess`) |
| `ConfigLoaderTests.fs` | `src/Zest.Cli/Config/ConfigLoader.cs` |

Test names follow `[Subject]_[Condition]_[Expectation]`. xUnit parallelisation is
disabled in every assembly because the compiler uses global caches and error
sinks; `resetCaches ()` returns them to a known state.

## Running

```powershell
dotnet test tests/Zest.Compiler.Tests/Zest.Compiler.Tests.fsproj
dotnet test tests/Zest.Markup.Tests/Zest.Markup.Tests.fsproj
dotnet test tests/Zest.Cli.Tests/Zest.Cli.Tests.fsproj
dotnet test tests_external/Zest.Cli.IntegrationTests/Zest.Cli.IntegrationTests.fsproj

# or everything at once, from the repository root:
dotnet test zest.sln
```

CI runs the four projects in `Release` and uploads TRX logs plus the Cobertura
coverage report as the `test-results` artifact.

## Coverage gate

The target is **at least 80% line coverage** on the core deterministic modules.
`coverage-scope.txt` lists the 21 source files in scope: primitives, models, the
Zess parser/compiler/writer, HTML escaping/writing, pagination, front-matter and
locale helpers, and the markup text primitives.

Coverage is collected from `Zest.Compiler.Tests` (the `coverlet.collector`
reference lives there); the other projects report TRX results only.

FSI subprocess orchestration, file/process I/O, HTTP serving, file watching and
incremental-cache internals are deliberately excluded from the line-coverage
gate; those paths are covered by the CLI integration tests and by explicit
edge-case unit tests (for example `PermalinkRouter` traversal rejection and
`ConfigLoader` output-directory escape).

Run the gate locally:

```powershell
dotnet test tests/Zest.Compiler.Tests/Zest.Compiler.Tests.fsproj `
  -p:DebugType=portable -p:DebugSymbols=true `
  --settings tests/coverage.runsettings --collect:"XPlat Code Coverage"
pwsh -NoProfile -File tests/check-coverage.ps1
```

`DebugType=portable` overrides the solution-wide `DebugType=none` so coverlet
can map hits to source lines. The script prints the covered/total line counts,
the percentage and the five weakest scoped files, then exits non-zero when the
gate fails.
