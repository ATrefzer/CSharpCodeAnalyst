# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Platform & Runtime

- Desktop app (`CSharpCodeAnalyst.csproj`) is a Windows-only WPF application (`net10.0-windows`, `OutputType=WinExe`).
- Core libraries (`CodeGraph`, `CodeParser`, `ArchitecturalRules`, `Common`, `Importers.Doxygen`, `Importers.Clangd`, `Mcp`) and both console tools (`CSharpCodeAnalyst.Cli`, `CSharpCodeAnalyst.Linux`) target plain **`net10.0`** and run on Windows, Linux, and macOS.
- Requires **.NET 10 SDK** (build and MSBuild for `MSBuildWorkspace`) and on Windows the **.NET 10 Desktop Runtime** for the WPF application. Building the solution on Linux works with `-p:EnableWindowsTargeting=true` (used by `.github/workflows/architecture-check.yml`).
- Line endings: the repo is full of Windows-native WPF assets; do not reformat or convert CRLFs.

## Common commands

Run from the repository root.

```bash
# Restore and build the whole solution
dotnet restore
dotnet build

# Release build with explicit version (matches CI)
dotnet build --no-restore -c Release -p:Version=0.9.0 -p:FileVersion=0.9.0 -p:AssemblyVersion=0.9.0

# Run all tests
dotnet test --configuration Release

# Run a single NUnit fixture or test (filter by fully-qualified name)
dotnet test tests/Tests/Tests.csproj --filter "FullyQualifiedName~CyclesApprovalTests"
dotnet test tests/Tests/Tests.csproj --filter "FullyQualifiedName=CodeParserTests.ApprovalTests.CyclesApprovalTests.MethodName"

# Publish the Windows desktop release + bundled CLI runner into one folder (no duplicate DLLs)
dotnet publish .\src\CSharpCodeAnalyst\CSharpCodeAnalyst.csproj -c Release -r win-x64 -o artifacts\publish `
  --self-contained false -p:PublishSingleFile=false -p:SatelliteResourceLanguages=en
dotnet publish .\src\CSharpCodeAnalyst.Cli\CSharpCodeAnalyst.Cli.csproj -c Release -r win-x64 -o artifacts\publish `
  --self-contained false -p:PublishSingleFile=false -p:SatelliteResourceLanguages=en

# Publish standalone cross-platform CSharpCodeAnalyst.Cli (framework-dependent, no RID)
dotnet publish .\src\CSharpCodeAnalyst.Cli\CSharpCodeAnalyst.Cli.csproj -c Release -o artifacts\publish-cli `
  -p:SatelliteResourceLanguages=en

# Publish CSharpCodeAnalyst.Linux (doxygen/clangd import on Linux) as one self-contained, trimmed file
dotnet publish .\src\CSharpCodeAnalyst.Linux\CSharpCodeAnalyst.Linux.csproj -c Release -r linux-x64 -o artifacts\publish-linux
```

Command-line (headless) validation is handled by the dedicated console runner `CSharpCodeAnalyst.Cli` (`OutputType=Exe`, cross-platform — report on `stdout`, progress/errors on `stderr`, `-validate` optional):

```
CSharpCodeAnalyst.Cli.exe -sln:<path.sln> -rules:<path.txt> [-sarif:<file>] [-source-root:<dir>] [-quiet]
# Or cross-platform (Linux / macOS / Windows) with the standalone package:
dotnet CSharpCodeAnalyst.Cli.dll -sln:<path.sln> -rules:<path.txt> ...
```

Exit codes: `0` = clean, `1` = violations, `2` = validation failed. See `Documentation/command-line-arguments.md`.

Debug shortcut on the desktop app: passing `-load:<project.json>` to `CSharpCodeAnalyst.exe` auto-loads a saved project after the UI starts (see `App.LoadProjectFileFromCommandLineAsync`).

## Solution layout

Top level: `src/` holds every shipping project (one folder per project, named like the project) plus `DartExtractor/`; `tests/` holds `Tests/`, `ApprovalTestTool/` and the parser-input fixtures under `Fixtures/`; `ThirdParty/` holds the vendored `DsmSuite/` and the license lists in `Notices/`; then `Documentation/`, `samples/` and `.github/`. Local build and publish output goes to `artifacts/` (git-ignored). The solution is `CSharpCodeAnalyst.slnx`; its solution folders (App, Core, Features, Importers, Tools, Tests, ThirdParty) only group the view, the projects themselves sit flat in `src/`.

The projects wired together in `CSharpCodeAnalyst.slnx` (the load-bearing ones; folder names below are relative to `src/` unless they start with `tests/` or `ThirdParty/`):

- **`CodeGraph/`** — pure, UI-free domain model. Contains the `CodeElement` / `Relationship` / `CodeGraph` graph types (`Graph/`), graph algorithms (`Algorithms/Cycles`, `Algorithms/Metrics`, `Algorithms/Partitioning`, `Algorithms/DeadCode`, `Algorithms/FeatureMap`), exporters (`Export/` — DGML, DSI, PlantUML, JSON), and `Exploration/CodeGraphExplorer` (traversal queries used from the UI context menus). No WPF dependencies — reference this project from tests and tools.
- **`CodeParser/`** — Roslyn front-end that turns an `.sln` or `.csproj` into a `CodeGraph`. Entry point: `Parser.ParseAsync(path)`. Works in **two passes**: `HierarchyAnalyzer` finds code elements and parent/child links, then `RelationshipAnalyzer.AnalyzeRelationships` walks method and lambda bodies to build relationships (parallel by default; pass `maxDegreeOfParallelism: 1` for a single-threaded debug run). `Initializer.InitializeMsBuildLocator()` **must** be called once before any parse (both `App.StartUi` and the test fixture `Init` do this).
- **`CSharpCodeAnalyst.ArchitecturalRules/`** — UI-free architectural rules engine, plain `net10.0`, referencing only `CodeGraph`. Contains `RuleParser`, `RuleEngine`, `Rules/`, `PatternMatcher`, `BaselineGenerator`, `RuleCleaner`, `AssemblyRuleGenerator`, `ViolationsFormatter`, and `Sarif/` (SARIF 2.1.0 formatter). Shared by the desktop app (`Features/ArchitecturalRules/`) and `CSharpCodeAnalyst.Cli`.
- **`CSharpCodeAnalyst.Cli/`** — cross-platform console runner (`net10.0`, `OutputType=Exe`) for headless `-validate` (Windows, Linux, macOS). References `CodeGraph`, `CodeParser`, and `ArchitecturalRules` with zero extra NuGet packages (reads optional `appsettings.json` directly via `System.Text.Json`). Because Roslyn's `MSBuildWorkspace` and `Microsoft.Build.Locator` require real DLLs on disk and an installed .NET SDK, it is published framework-dependent (never single-file): bundled right beside `CSharpCodeAnalyst.exe` in `CSharpCodeAnalyst-win-x64.zip` (sharing all Roslyn/`CodeGraph` DLLs, adding ~240 KB; locally copied by `CopyCliHostFilesToOutput` in `CSharpCodeAnalyst.csproj`), and also shipped as a standalone portable `CSharpCodeAnalyst.Cli.zip`.
- **`CSharpCodeAnalyst/`** — WPF front-end. Organized by feature under `Features/` (`ArchitecturalRules`, `CycleGroups`, `FeatureMap`, `Graph`, `WebGraph`, `Tree`, `AdvancedSearch`, `Analyzers`, `Ai`, `Import`, `Export`, `Metrics`, `Partitions`, `Refactoring`, `Gallery`, `Help`, `Info`, `DsmMatrix`, `CodePreview`, `Mcp`). Cross-cutting infrastructure lives in `Shared/` (messaging, notifications, data grid, search, filter, WPF helpers including `Shared/UI/LineNumberGutter.cs` and `Shared/UI/WebView2Setup.cs`). `Configuration/` holds `AppSettings` (from `appsettings.json`), `UserPreferences` (persisted to `userSettings.json`), and `AiCredentialStorage`. Persistence of saved projects is in `Persistence/` (JSON, with DTOs under `Dto/`).
- **`CSharpCodeAnalyst.Importers/`** — every import except the C# solution: doxygen (C++/Python/Java), clangd YAML (C++), Dart/Flutter, jdeps (Java, from bytecode) and the plain text format. UI-free apart from each importer's own configuration dialog; references only `CodeGraph` and `AnalyzerSdk`, never the Roslyn parser. See **Importers (how to add one)** below.
- **`CSharpCodeAnalyst.Importers.Doxygen/`** — the doxygen import without its dialog, plain `net10.0`: `DoxygenRunner` (writes the Doxyfile, starts doxygen) and `DoxygenXmlConverter`. Same namespace as the dialog and `IImporter` wrapper in `CSharpCodeAnalyst.Importers/Doxygen/`, which reference it. References only `CodeGraph` and `Common`. Nothing that needs a dialog or `AnalyzerSdk` goes in here — it exists so that `CSharpCodeAnalyst.Linux` can run the import.
- **`CSharpCodeAnalyst.Importers.Clangd/`** — the clangd YAML import without its dialog, plain `net10.0`, zero third-party packages: streaming two-pass `ClangdYamlReader` and `ClangdYamlConverter`. Same namespace as the dialog and `IImporter` wrapper in `CSharpCodeAnalyst.Importers/Clangd/`, shared with `CSharpCodeAnalyst.Linux`. References only `CodeGraph`.
- **`CSharpCodeAnalyst.Common/`** — UI-free things shared across projects, no references. `Processes/ProcessRunner` is how the importers start an external tool (doxygen, Dart): drains stdout and stderr concurrently, quotes arguments via `ArgumentList`, kills the child on cancellation — use it rather than writing another process helper. `History` still has its own runner in `History/System/` for git; folding it into `Common` is a separate step. `Contracts/` holds the types that connect two libraries without either referencing the other (`IHierarchicalData`, `WeightNormalizationStrategy` between `History` and `TreeMap`; formerly the separate `CSharpCodeAnalyst.Contracts` assembly). Domain types belong in `CodeGraph`.
- **`CSharpCodeAnalyst.Linux/`** — console tool for Linux, where the WPF application cannot run (`net10.0`; builds for any RID, but on Windows the app's own imports do the same): `-doxygen -source:<dir> -out:<file>` runs doxygen and `-clangd -yaml:<file> -out:<file>` converts `clangd-indexer --format=yaml` output, both writing the graph in the plain text format (which the application opens with Import > Plain text). It strips whitespace from the project name, because that format splits at whitespace. References only `CodeGraph`, `Importers.Doxygen` and `Importers.Clangd` — **never Roslyn/`CodeParser` or a WPF project**: that is what keeps it publishable as one self-contained, trimmed file (Roslyn's MSBuildWorkspace probes for files next to its DLLs and breaks in a single-file bundle). Publishing with a RID switches on self-contained/single-file/trimming in the `.csproj`; keep the publish free of trim warnings. See `Documentation/command-line-arguments.md`.
- **`CSharpCodeAnalyst.Mcp/`** — the optional MCP server: a loopback HTTP endpoint that lets an AI assistant query the loaded graph (`McpServerHost`), plus the tools it exposes (`Tools/`) and the snapshot contract the application fills (`Contracts/`). References only `CodeGraph`, no WPF, so the tools are unit-tested against a hand-built graph. See **MCP server** below and `Documentation/mcp.md`.
- **`tests/Tests/`** (project name `CodeParserTests`) — NUnit suite. `ApprovalTests/` parses the `tests/Fixtures/TestSuite/` C# solution once per fixture and asserts on the resulting graph; `UnitTests/` covers cycles, exploration, export, search, architectural rules, etc.
- **`tests/ApprovalTestTool/`** — standalone console app that clones external repos listed in `Repositories.txt`, parses each at a pinned commit, hashes the graph dump, and diffs against references. Used to catch parser regressions on real codebases; not part of the CI test run.

`ThirdParty/DsmSuite/` holds a vendored subset (7 of ~38 projects) of the GPL-licensed DsmSuite, which provides the matrix view on the DSM tab. It is foreign code with its own rules — see **Vendored DsmSuite** below before touching anything in there.

`src/DartExtractor/` is a standalone **Dart** package (not in the .NET solution) used by the Dart/Flutter import — see **Dart/Flutter import** below.

All four fixtures live under `tests/Fixtures/`. `TestSuite/` is a handcrafted C# solution used purely as parser input for the approval tests, and `TestSuiteDart/` is its Dart equivalent for the Dart import. Do not consume either from production code — they are intentionally full of odd language constructs. `TestSuiteGenerated/` is a third fixture solution, for the **source-generator** path only (`SourceGeneratorFixtureTests`): it uses `[GeneratedRegex]`, which ships with the SDK, so it needs no package reference and neither a restore nor a build — MSBuildWorkspace's design-time build runs the generator. `TestSuiteClangd/` is the C++/Qt fixture for the clangd import: it is only built and indexed inside Docker (`TestSuiteClangd/record.ps1`, needs Rancher Desktop or another Docker), which writes the filtered `clangd-indexer` output to `tests/Tests/TestData/clangd-fixture-index.yaml`; `ClangdFixtureApprovalTests` converts that recording and needs neither Docker, Qt nor clangd (see `TestSuiteClangd/README.md`). **After changing the fixture, re-record and update the expectations.** None of the four is part of `CSharpCodeAnalyst.slnx`.

## Architectural notes worth knowing before editing

### MSBuild runtime trap (`Directory.Build.props`)
Every project inherits `Microsoft.Build.Framework` and `Microsoft.NET.StringTools` `PackageReference`s with `ExcludeAssets="runtime"` (plus compile-time-only `Microsoft.Build` in `CodeParser`). This is load-bearing: `Microsoft.Build.Locator` loads MSBuild from the installed SDK at runtime, and copying the NuGet-provided MSBuild DLLs into `bin/` causes `RPC_E_CALL_REJECTED` and other loader failures. Keep all three `Microsoft.Build*` / `Microsoft.NET.StringTools` packages on a **`net10.0`-compatible version** matching Roslyn's transitive `Microsoft.Build.Framework` requirement (e.g. `18.7.1` for Roslyn `5.13.0` — newer `18.12+` builds target `net11.0`/`net472` only and trigger `NU1701` restore warnings that `MSBuildWorkspace` surfaces as parser failures). Also avoid per-project `<PackageReference Update="Microsoft.Build.Framework">` overrides; keep the version central in `Directory.Build.props`.

**To do when moving to .NET 12 (the next LTS):** the three MSBuild packages are held back only because of `net10.0`. As part of that move, raise `Microsoft.Build.Framework` and `Microsoft.NET.StringTools` (`Directory.Build.props`) and `Microsoft.Build` (`CSharpCodeAnalyst.CodeParser.csproj`) together to the version the new Roslyn requires, and remove the matching `ignore` block in `.github/dependabot.yml`. Until then do not merge a Dependabot PR that touches them: one that raises only some of the three builds without a warning and still mixes versions.

### Parser: two passes, then global-namespace fixup
`Parser.ParseSolutionInternal` runs `HierarchyAnalyzer` → `RelationshipAnalyzer` → `InsertGlobalNamespaceIfUsed`. The global-namespace insertion normalizes assemblies that contain types directly at the root (e.g. test assemblies with generated `Main`) so that cycle detection always has a shared ancestor above `Namespace` rather than at `Assembly`. Preserve this invariant if you touch the post-processing.

`Documentation/Roslyn/parser-architecture.md` is the overview of how the parser is built — the two-phase principle and its three exceptions, the `Key()` bridge between Roslyn symbols and code elements, the four roles in phase 2, the resolution cascade, and a table of where to make which kind of change. Read it before a structural change; `corrections-and-updates.md` below is the per-decision log, not the map.

**Document parser modelling decisions:** when you change how the parser maps C# to the graph — a new/changed relationship, a Roslyn quirk worked around, a deliberate "this looks like X but we model it as Y" choice — add or update a short chapter in `Documentation/Roslyn/corrections-and-updates.md` (English, in the existing style: the construct, why it is tricky, how we model it and the reasoning). This file is the running record of those non-obvious decisions; keep it in sync with parser changes.

For new or substantially revised entries, follow [Maintaining this log](Documentation/Roslyn/corrections-and-updates.md#maintaining-this-log): include a small C# example, the relevant Roslyn syntax tree or symbol/pipeline structure, the before/after graph decision, explicit coverage limits, and regression-test references. Verify tree shapes against the repository's Roslyn version; do not infer them from surface syntax. Older unrelated entries need not be reformatted.

### MVVM with a message bus
The UI is not built on a DI container. `App.StartUi` wires up singletons manually (one `MessageBus`, one `CodeGraphExplorer`, one `GraphViewer`, etc.) and injects them into view models. Cross-view-model communication goes through `Shared/Messages/MessageBus.cs` (`Publish`/`Subscribe` on strongly-typed message records in `Shared/Messages/`). When adding a new cross-feature interaction, prefer defining a new message type over introducing direct view-model references.

### Graph rendering
`Features/WebGraph/` replaces the former MSAGL renderer. The graph is displayed in an embedded Chromium browser (`Microsoft.Web.WebView2`) using **Cytoscape.js**. Assets (HTML, CSS, `cytoscape.min.js`, layout extensions) live in `Features/WebGraph/Web/` and are served offline via a WebView2 virtual-host mapping (`https://csharp-code-analyst.local/`). The `Web/` folder (incl. `lib/`) is copied to the output via a `Content Include="Features\WebGraph\Web\**\*"` glob, so new asset files are picked up automatically — no `.csproj` edit needed.

**Adding a third-party library (web `lib/` JS/CSS, NuGet package, or DLL) requires two licensing updates — do not skip these:** (1) add the library to the matching `ThirdParty/Notices/<LICENSE>-LICENSED-LIBRARIES.txt` (grouped by license type; the license text lives once per file, so usually you only append a list entry — create a new file only for a license type not yet present), and (2) add an acknowledgement entry to the **"Thank you"** section of `README.md` (name, license, project URL). Both `ThirdParty/Notices/**` (shipped as `ThirdPartyNotices/`) and the README ship with the app, so an omission is a real compliance gap. Always confirm the actual license from the package's own metadata rather than assuming.

**Data flow (C# → JS):** `WebGraphBuilder.Build` converts the current `CodeGraph` + `PresentationState` into a `{nodes, edges}` JSON payload. `WebGraphControl` calls `ExecuteScriptAsync("renderGraph(<json>)")` once JS signals readiness with a `{type:"ready"}` message.

**Compound nodes:** Every `CodeElement.Parent` link maps directly to a Cytoscape `parent` field, so namespaces, classes, and other containers render with their children nested inside — no extra hierarchy logic needed.

**Event routing (JS → C#):** Clicks, double-clicks, right-clicks, and selection changes are `postMessage`-ed to C# via `window.chrome.webview.postMessage(...)` and received in `CoreWebView2.WebMessageReceived`. Context menus are WPF `ContextMenu`s built by `WebContextMenuFactory` from the existing command objects (`ICodeElementContextCommand` / `IRelationshipContextCommand` / `IGlobalCommand`), opened with `PlacementMode.MousePoint` over the WebView2 control.

**Initialisation:** `WebGraphControl` (a `UserControl` wrapping `WebView2`) must be in the WPF visual tree to initialise, so the web tab is tab index 0 in `MainWindow` (eager-init on startup). The WebView2 user-data folder goes to `%LocalAppData%\CSharpCodeAnalyst\WebView2`.

The ~200-element soft limit (`AppSettings.WarningCodeElementLimit`) still applies; Cytoscape's canvas-based renderer handles it comfortably with `fcose` or `dagre` layouts.

### Feature Map
Interactive type-level exploration view combining a squarified **Treemap Spotlight**, **2D Subway Swimlanes**, and **Expanding Trace Columns**.

- **Engine in C#, thin renderer in JS:** All graph construction and traversal live UI-free in `CSharpCodeAnalyst.CodeGraph/Algorithms/FeatureMap/` (`FeatureMapModelBuilder`, `FeatureMapEngine`, `FeatureMapModel`). Type lifting reuses `TypeGraph.LiftDependencies()` and `CodeElementExtensions.ContainingTypeOrSelf()` while keeping the underlying fine-grained `Relationship` lists per `(source, target)` pair for weights, kind priorities, and edge inspection. `FeatureMapEngine` prebuilds two projections: static compile-time dependencies (`ShowFlow = false`) and Flow (`ShowFlow = true`), which inverts `Implements` edges targeting interfaces in place (`Interface ⇢ Impl`, `IsInvertedFlow = true`), similar to Code Explorer's Flow mode (`WebGraphBuilder.ShouldReverseInFlowMode`), which additionally reverses `Overrides` and `Handles`.
- **WPF host & WebView2:** `Features/FeatureMap/FeatureMapView.xaml.cs` and `Shared/Tabs/FeatureMapTabViewModel.cs` host the view inside a dynamic tab. WebView2 initialisation is shared with `WebGraphControl` via `Shared/UI/WebView2Setup.cs`. Offline vanilla ES modules (`app.js`, `treemap.js`, `subway.js`, `trace.js`, `utils.js` — no third-party JS dependencies) live in `Features/FeatureMap/Web/` and are served under `https://feature-map.csharp-code-analyst.local/`.
- **State ownership & lifecycle:** Exploration state (`direction`, `maxHops`, `showFlow`, `foldUtilities`, `mutedIds`, view modes) lives in the web page (`app.js`), which queries the C# engine via `postMessage` (`querySpotlight`, `requestTraceNeighbors`, `selectEdge`, `sendToExplorer`, `selectElement`, etc.). `MainViewModel` clears `DynamicTabs` whenever the graph is loaded or refactored, so an open `FeatureMapTabViewModel` always belongs to the current graph.
- **Web UI strings:** All visible web texts live in `CSharpCodeAnalyst/Resources/Strings.resx` under the `FeatureMapWeb_` prefix and are collected automatically by prefix in `FeatureMapView.LoadUiStrings()` (no hardcoded strings in `Web/*.js` or `index.html`).
- **Tests:** `tests/Tests/UnitTests/FeatureMap/` (`FeatureMapModelBuilderTests`, `FeatureMapEngineTests`).

### Analyzers (how to add one)
Analyzers are the boxes under the **Analyzers** ribbon button. Each implements `IAnalyzer` (`CSharpCodeAnalyst.AnalyzerSdk/Contracts/IAnalyzer.cs`): `Id` / `Name` / `Description`, an `Analyze(CodeGraph)` that does the work, plus `GetPersistentData` / `SetPersistentData` / `IsDirty` / `DataChanged` (return `null` / no-op / `false` for a stateless analyzer). Architectural Rules is no longer an `IAnalyzer` — it has its own ribbon button, `CSharpCodeAnalyst.ArchitecturalRules` assembly, and `Features/ArchitecturalRules/` workspace tab. Remaining analyzers live in `CSharpCodeAnalyst.Analyzers/<Feature>/` with the presentation VMs under `<Feature>/Presentation/`. The pure algorithm belongs one layer down in `CSharpCodeAnalyst.CodeGraph/Algorithms/Metrics/` (UI-free, unit-tested directly).

Data flow, end to end:
1. **Algorithm** in `CodeGraph/Algorithms/...` takes the `CodeGraph` and returns a plain result object. Type-level analyses lift relationships to the containing type, deduplicate, and exclude `IsExternal` nodes (see `TypeDependencyAnalysis` / `SystemMetricsAnalysis` as the reference); reuse `Type.IsDependency()` to decide which edges count.
2. **`Analyze`** runs the algorithm; on an empty result it calls `_userNotification.ShowSuccess(...NoData)` and returns, otherwise it builds a **table view model** and publishes `new ShowTabularDataRequest(Id, Name, vm)` on the message bus.
3. **Table VM** derives from `Table` (`AnalyzerSdk/DynamicDataGrid/Contracts/TabularData/`): `GetColumns()` returns `TableColumnDefinition`s (each binds a `PropertyName` on the row VM), `GetData()` returns the `TableRow`s. Optional: `CanFilter`/`Filter`, `GetCommands()` (context-menu / double-click actions), row-details template, and per-column `Rating` (an `IMetricRating` → colored cell background, see `ThresholdRating` and `RatingToBrushConverter`). **"Copy table as CSV" comes for free** — `DynamicDataGrid` appends it to every table's context menu and copies the rows currently on screen (after filtering and sorting) via `TableCsv`; no analyzer implements its own export.
4. **Row VM** derives from `TableRow` and exposes one property per column (plus a `SortMemberName`/`RatingValuePropertyName` numeric backer when the displayed column is a formatted string).
5. **Register** the analyzer in `CSharpCodeAnalyst/Features/Analyzers/AnalyzerManager.LoadAnalyzers` (add a `using <Feature> = ...` alias and an `_analyzers.Add`). **No XAML change** is needed: the ribbon `RibbonSplitButton` binds `ItemsSource` to `MainViewModel.Analyzers` (= `AnalyzerManager.All`) and runs `ExecuteAnalyzerCommand` with the analyzer `Id`; `MainViewModel` publishes the result into a `DynamicTab` that hosts a `DynamicDataGrid`.
6. **Strings** live in `CSharpCodeAnalyst.Analyzers/Resources/Strings.resx`; its `Strings.Designer.cs` is generated (see **Code style**). Convention: `Analyzer_<Id>_Label` / `_Tooltip` / `_NoData`, `Column_<Id>_<Col>`.

`SystemMetrics` is the smallest complete example to copy from (system-wide single values in a metric/value/description table).

### Architectural rules (how to add one)

Rules live in `CSharpCodeAnalyst.ArchitecturalRules/Rules/` under a two-level hierarchy. `DependencyRule` constrains relationships between code elements (`DENY` / `RESTRICT` / `ISOLATE` / `ALLOW`) and its violation is a set of relationships. `MetricRule` constrains a measured value; it splits into `SystemMetricRule` (one value for the whole graph, `Measure(SystemMetrics)`, violation carries that value) and `CodeElementMetricRule` (one value per element, `Measure(element, MetricStore)` returning `null` for "not applicable", violation carries the offending elements). Rules are immutable value objects parsed from one line of text — never give them a graph or a `MetricStore`; those belong to the run and are passed to `RuleEngine.Execute`.

A new **metric** rule costs exactly two things: a class deriving from the right base, and one entry in `RuleParser.MetricRuleFactories`. The parser has a single regex for the whole family (`KEYWORD = value`, or `KEYWORD: Pattern = value` for element rules), so it needs no change. The base class supplies the range check via `MinThreshold` / `MaxThreshold`, the floating-point tolerance in `IsViolated`, and the baseline rewrite via `CreateBaselineThreshold` / `CreateRuleText`. Implement `Keyword`, the bounds, `Measure`, `FormatValue` (the value *with* its unit) and `CreateDescription`. Thresholds are expressed in the rule's own unit (percent, lines) — convert from the metric's internal representation exactly once, inside `Measure`. When writing a threshold back (baseline), round **up**, otherwise the rule you just wrote is violated again.

Then wire up the edges: `RuleEngine.Execute` for the evaluation, `CSharpCodeAnalyst/Features/ArchitecturalRules/RuleViolationViewModel.cs` for the UI violation card and detail lines, `ViolationsFormatter` and `SarifFormatter` for CLI/SARIF output, `RuleCleaner` if the rule can be dead, `BaselineGenerator.RelaxSystemMetricRules` if it can be baselined, and strings in `CSharpCodeAnalyst.ArchitecturalRules/Resources/Strings.resx` (engine/formatter) or `CSharpCodeAnalyst/Resources/Strings.resx` (UI), with their generated `Strings.Designer.cs` (see **Code style**). Document the rule in `Documentation/architectural-rules.md`. `MaxCyclicityRule` and `MaxLinesRule` are the reference implementations of the two kinds.

### Importers (how to add one)
Every import except the C# solution lives in **`CSharpCodeAnalyst.Importers/`** (one assembly, one folder per source: `Doxygen/`, `Dart/`, `Jdeps/`, `PlainText/` — the same shape `CSharpCodeAnalyst.Analyzers` has). The doxygen runner/converter are the exception: they live in their own project `CSharpCodeAnalyst.Importers.Doxygen/` so `CSharpCodeAnalyst.Linux` can use them; `Importers/Doxygen/` keeps only the dialog and the `IImporter` wrapper. If another importer should become available on Linux, give its UI-free part its own `CSharpCodeAnalyst.Importers.<Source>` project the same way. External tools are started through `CSharpCodeAnalyst.Common.Processes.ProcessRunner`. How the doxygen converter works pass by pass, and why, is in `Documentation/Doxygen/doxygen-import-tutorial.md` — keep it in sync when the C++ mapping changes. An importer implements `Contracts/IImporter.cs`: `Id` / `Name` / `Description`, `IsAvailable(out reason)` for the external prerequisite, and `ImportAsync(IImportContext)` returning a `ParseResult` — or `null` when the user cancelled, which is not an error.

Unlike an analyzer, an importer needs user input, and every importer needs different input, so **it brings its own dialog**. A declarative parameter model was considered and rejected: it cannot express validation like the Dart importer's "is this project resolved?". `ImportAsync` is therefore called **on the UI thread** — wrap the CPU-bound part in `Task.Run` yourself, or the window freezes.

`IImportContext` supplies `IUserNotification`, `IProgress<string>`, a scratch `WorkingDirectory` (created and deleted by the host) and `AssetDirectory` — the directory of the *importer's own assembly*, not the executable. An importer that ships files (the Dart one ships the extractor) must use it, or it breaks as soon as importers are loaded from a plugin folder.

**Register** in `Features/Import/ImporterManager.cs`; the import `RibbonSplitButton` binds to `MainViewModel.ImportMenuEntries`, so **no XAML change** is needed. Strings live in `CSharpCodeAnalyst.Importers/Resources/Strings.resx`; its `Strings.Designer.cs` is generated (see **Code style**). `Features/Import/Importer.cs` stays in the app: it still owns the C# solution import (which takes its options from the settings rather than a dialog) and is the runner that supplies the context and handles busy state and errors.

`ParseResult` lives in `CSharpCodeAnalyst.CodeGraph/Contracts/` — every graph producer returns one, and the importers must not reference the Roslyn-based parser to do so.

### Dart/Flutter import
`src/DartExtractor/` is a **Dart** package (not part of the .NET solution) that analyses a Dart or Flutter project with the `analyzer` package and emits the graph as JSON. `CSharpCodeAnalyst.Importers/Dart/` finds the Dart SDK, deploys and resolves the tool once into `%LocalAppData%` (the install directory may be read-only and `dart pub get` writes into the package), runs it, and rebuilds the `CodeGraph` from the JSON. The JSON carries the literal `CodeElementType` / `RelationshipType` names, so **all modelling decisions live on the Dart side** and `DartGraphConverter` stays a pure rebuild — keep it that way, and bump `format` in both `graph_builder.dart` and `DartGraphConverter.SupportedFormat` when the contract changes incompatibly.

Dart has no namespaces, so the hierarchy is derived (assembly = package, namespace = path + library file). **Document mapping changes in `Documentation/Dart/dart-import.md`** — same rule as `Documentation/Roslyn/corrections-and-updates.md` for the C# parser.

`TestSuiteDart/` is the fixture package (the Dart counterpart of `TestSuite/`), dependency-free so it resolves offline. Its mapping is pinned in two halves: `DartFixtureApprovalTests` asserts against the recorded extractor output in `tests/Tests/TestData/dart-fixture-graph.json` and runs without a Dart SDK, while `DartFixtureRecordingTests` (`[Explicit]`) re-runs the extractor and compares. **After changing `DartExtractor`, run `RecordedGraphIsUpToDate`, then `ReRecordTheGraph`, then update the expectations.** `DartImportEndToEndTests` is a separate `[Explicit]` test against an arbitrary project via `CSCA_DART_TEST_PROJECT`.

### AI Advisor
`AiAdvisorService` builds the prompt and hands it to an `IAiClient`; `AiClientFactory` picks the implementation from `UserPreferences.AiProvider` (all in `Features/Ai/`). The service is stateless and is invoked from the cycle-group UI to summarize a cycle.

- `HttpAiClient` talks to any OpenAI-compatible endpoint (including Anthropic, Ollama). Credentials are stored via `Configuration/AiCredentialStorage`.
- `CopilotCliAiClient` runs the locally installed **GitHub Copilot CLI** as a process instead — no endpoint, no key, the CLI's own login. The prompt goes through **stdin** (command-line limit), the answer is read from `--output-format json` events (the text output loses the Markdown), tools are disabled, the working directory is an empty temp folder, and `GITHUB_TOKEN`/`GH_TOKEN` are removed from the child's environment because the CLI would prefer them over its login. The prompt is wrapped in a prefix/suffix because Copilot's own system prompt asks for short chat replies. Keep the flags in sync with the user's tested reference implementation (`utils/call_llm.py` on branch `feature/copilot-cli` of `ATrefzer/PocketFlow-Tutorial-Codebase-Knowledge`). Process start goes through `ProcessRunner` (`StandardInput`, `Encoding`, `RemovedEnvironmentVariables`).
- **Default provider:** `AiProvider` is nullable. Null (never chosen) resolves to the Copilot CLI — unless an API key is stored, which marks a user who configured an endpoint before the option existed (`UserPreferences.ResolveAiProvider`).

### MCP server

The server is opened from **Home → MCP → Start MCP server**; nothing listens until someone presses it. `Features/Mcp/McpServerService` owns the lifetime, `Features/Mcp/CodeGraphSnapshotProvider` supplies the data, and everything else lives in `CSharpCodeAnalyst.Mcp/`.

**No ASP.NET, and that is load-bearing.** The package is `ModelContextProtocol.Core`, the endpoint is a `System.Net.HttpListener`. The obvious host would be Kestrel via `ModelContextProtocol.AspNetCore`, but that package carries a `FrameworkReference` to `Microsoft.AspNetCore.App` which propagates through the `ProjectReference` into the **application's** `runtimeconfig.json` — and the .NET host refuses to start a process whose declared frameworks are not all installed. A missing ASP.NET runtime then costs the whole application, not just the MCP feature. Do not pull the ASP.NET package back in, not even transitively; check `runtimeconfig.json` after touching the package references.

**The tool descriptions are the entire interface.** A model never sees the code, only the `[Description]` attributes: the one on the method becomes the tool description, the ones on parameters become their JSON-schema descriptions. **`///` XML comments do not travel** — no documentation file is generated, and the SDK reads the attribute. A tool method without `[Description]` ships with an empty description; nothing fails to compile and no test goes red, it simply never gets chosen. Write the XML comments for developers and the attribute for the model, and keep `Documentation/mcp.md` in sync with both.

**Answers are prose for a model, not serialized objects** (`Tools/ToolText.cs` explains why). Two habits matter more than the formatting: say what to do next rather than only what is missing, and never let an absence read as a finding — an empty result that could be misread has to state what it does not prove. The heuristic warning in `find_incoming_calls` and the "this element is external" note are the reference examples. Truncation always says how many entries were dropped and how to reach them.

**Stateless, and answering from a copy.** Every request stands on its own; `CodeGraphSnapshotProvider` clones the graph on the UI thread and hands out that snapshot, so tool calls never touch the live graph. Element ids are only valid while the server runs.

**The accept loop must not run on the UI thread.** `StartAsync` is called from the button handler, so it hands the loop to the thread pool with `Task.Run` and every `await` in the host uses `ConfigureAwait(false)`. Without that, the first `await` captures the dispatcher and accepting connections, parsing request bodies and closing responses all move onto the thread that draws the application — Kestrel used to bring its own threads and hid this. `ServingARequest_NeverReturnsToTheCallersThread` pins it, because the symptom (a UI that stutters while an assistant is asking questions) is not one anybody would trace back here.

**Re-importing while the server is running just works — no reconnect needed.** `LoadCodeGraph` calls `CodeGraphSnapshotProvider.SetGraph` on every import, load and restore regardless of whether the server is up, and the next tool call picks up the new graph on its own; the socket, the tool list and the client connection are untouched. This is a different situation from the *tool list* changing (new tool, changed description), which genuinely does need `/mcp` → reconnect — see `Documentation/mcp.md`. Don't conflate the two when explaining this to a user.

`CodeGraphSnapshotProvider.SetGraph` and an in-flight capture can genuinely race: `Capture()` clones the graph on the UI thread, which takes real time for anything but a trivial graph, so a re-import can land while a previous capture is still copying. Both the capture's commit and the new `SetGraph`'s "mark stale" take the same lock, and whichever runs last wins — if that is the capture, it stamps `_isStale = false` over a snapshot of the graph as it was *before* the swap, and the server keeps answering from the old project until an unrelated later change fixes it by accident. The fix is a generation stamp compared at commit time: a `SetGraph` that happened mid-capture already moved the generation on, so the capture's commit is skipped instead of overwriting it. `CodeGraphSnapshotProviderTests.ALostUpdateBetweenSetGraphAndAnInFlightCapture_MustNotResurrectTheOldSnapshot` reproduces it against a real `Dispatcher` (roughly 80% of iterations hit it without the generation check) and pins the fix at zero.

**Adding a tool:** a public method on one of the `[McpServerToolType]` classes in `Tools/`, carrying `[McpServerTool(Name = "…")]` and `[Description]`. Set `Name` explicitly — otherwise the SDK derives it from the method name, and renaming the method would silently change the wire contract. Adding a method to an existing class needs no registration; adding a whole new tool **class** means adding it to the list in `McpServerHost.CreateOptions`.

**Tests** are in `tests/Tests/UnitTests/Mcp/`. The tool fixtures call the methods directly against a `TestCodeGraph` and pin the promises the descriptions make; `McpServerHostTests` covers transport, routing and serialization end to end over a real socket on an OS-assigned free port; `CodeGraphSnapshotProviderTests` covers the UI-thread/thread-pool boundary, including the lost-update race above.

### Approval tests
`tests/Tests/ApprovalTests/ApprovalTestBase` uses `[OneTimeSetUp]` and a static `Init` class to parse `TestSuite.sln` exactly once per test run (path is relative: `..\..\..\..\Fixtures\TestSuite\TestSuite.sln` from the test binary). Expected values are large `HashSet<string>` literals inline in each fixture; when the parser legitimately changes output, dump the actual set with `ApprovalTestBase.DumpRelationships` / `DumpCodeElements` and paste it back in. Do not mock the parser — these tests are the safety net for Roslyn-version upgrades.

### Refactoring simulation is destructive
`Features/Refactoring/` mutates the in-memory `CodeGraph` directly (move / delete elements, cut edges) and there is no undo. Any code path that offers these operations should save or warn first — see existing command handlers before adding new ones.

### Vendored DsmSuite (the DSM tab)
The matrix on the DSM tab is not ours: `ThirdParty/DsmSuite/` is a modified subset of [DsmSuite](https://github.com/ernstaii/dsmsuite.sourcecode), pinned to a commit recorded in `ThirdParty/DsmSuite/README.md`, GPL-3.0-or-later (originally MIT). Our side is `Features/DsmMatrix/`: `CodeGraphToDsmModelBuilder` fills a DsmSuite `IDsmModel` straight from the `TypeGraph` — explicit `parentId`, no DSI file, no name splitting — and `DsmMatrixView` hosts their `MatrixView`.

**The reader's guide and the upstream record are two different documents — keep them apart.** The reader's guide is not in this folder: it is **Appendix A of `Documentation/dsm-tutorial.md`**, which describes what you see and how to operate it (axes — row = provider, column = consumer; the depth-coloured blocks; the row indicator bar; the presence map when zoomed out; keyboard and wheel) for an audience that does not read code. `ThirdParty/DsmSuite/README.md` is the record against upstream: the change table, why each change was made, and the bug list. Read that appendix before changing anything about the view's semantics and keep it in sync — none of it is discoverable from the UI — but put the reasoning in `README.md`.

**Every change under `ThirdParty/DsmSuite/` costs two things, and neither is optional:** (1) a `Changed <YYYY-MM> for CSharpCodeAnalyst` comment at the site explaining *why*, and (2) a row in the change table in `ThirdParty/DsmSuite/README.md`. GPL §5(a) requires stating what was modified, and that table is the map for ever diffing against upstream again — an undocumented change silently becomes indistinguishable from upstream code. Same rule for the bug list in that README when you find (or fix) a defect in their code.

Two traps that are already documented there and worth knowing before you write code against their API:
- **`DsmApplication` binds `DsmQueries` to the model it is constructed with and never rebinds.** Populate the model *first*, then construct `DsmApplication`. Calling their `LoadModel` (i.e. the file-based import path) leaves every query running against the previous model. This is why `DsmMatrixView.Show` builds everything from scratch.
- **Their `MainViewModel` is the DataContext**, including its editing commands. Those mutate the DSM model only, never the `CodeGraph`, so they cannot corrupt a parse result — but they are live in the context menus.

Their resource dictionaries are merged in `App.xaml` at application scope because their controls resolve them via `StaticResource`. Everything in there is keyed; if you pull in more of their XAML, check for implicit (unkeyed) styles first — those would restyle the whole application.

## Code style

- `.editorconfig` is authoritative and ReSharper-tuned: braces required on all `if`/`foreach`/`while`, max line length 199, expression-bodied accessors preferred, `internal` first in modifier order. Analyzer severities default to `none` — do not add warning-as-error enforcement without discussion.
- Nullable reference types are enabled everywhere; honour the annotations rather than suppressing with `!`.
- Namespaces match folders, rooted under `CSharpCodeAnalyst.*` for every project (e.g. `CSharpCodeAnalyst.CodeGraph.Graph`, `CSharpCodeAnalyst.CodeParser.Parser`). `CodeGraph` is a class inside `CSharpCodeAnalyst.CodeGraph.Graph` — fully-qualify it (`CSharpCodeAnalyst.CodeGraph.Graph.CodeGraph`) in places where the namespace/type collision is ambiguous; existing code already does.
- `Resources/Strings.Designer.cs` files are **generated** from their `Strings.resx` by Visual Studio's custom tool (`ResXFileCodeGenerator` / `PublicResXFileCodeGenerator`, set per project in the `.csproj`) and committed — `dotnet build` and CI do not regenerate them, they compile the committed file. Edit the `.resx`, never the designer file. When the `.resx` is changed outside Visual Studio, the designer file has to be brought in line in the generator's own format (or regenerated via *Run Custom Tool*) and committed together with the `.resx`; a designer diff that Visual Studio produces on its own after a project reload is regeneration, not an edit, and belongs in the repo.
