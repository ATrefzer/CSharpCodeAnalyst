# What's New

# Unreleased

## Import
- **Choose the build configuration:** The C# solution import always used Debug. If you had only built Release, WPF projects could fail with *The tag '...' does not exist in XML namespace*. You can now choose the configuration in the settings. `CSharpCodeAnalyst.Cli` has the new argument `-configuration`.

# Version v1.0.154

## Code Explorer
- **Dagre layouts removed:** Use *Layered ↓* and *Layered →* instead (formerly named *ELK, nested*). They offer the same two directions, handle nested elements better and also work for larger graphs, where Dagre often failed.
- **Better use of the window:** All layouts now spread the graph to the shape of the window instead of drawing a narrow column. Fewer edges run through other elements.
- **The selected element stays in place:** When following relationships or expanding elements, the element you started from could jump to another position.
- **Even zoom with the mouse wheel:** One notch now zooms by the same amount with every mouse and touchpad, and zooming out stops while the graph is still visible. Before, some mice shrank the graph to a dot within a few notches.

## AI Advisor
- **Works with current Claude models again:** Claude models that think before they answer, such as Claude Sonnet 5.6, failed with *Unexpected Anthropic response format*.
- **Longer answers:** The length limit is about four times higher, and an answer may take up to 10 minutes. If it is still cut off, a note at the end says so.
- **Clearer error messages:** The application now tells you when the model declined the request or reached the length limit before it started to answer.

## Fixes
- **Start from another folder:** The application crashed at startup when it was started from a folder other than its own, for example from a terminal. It now always reads and saves `appsettings.json` next to `CSharpCodeAnalyst.exe`.

# Version v1.0.153

## DSM
- **Search:** Ctrl+F finds elements in the matrix. Matches are marked in both headers, collapsed elements show how many matches they contain, and Enter goes from match to match.
- **New implementation of the matrix:** The DSM tab no longer uses a modified copy of the DsmSuite viewer. Colours, sorting and controls stay the same. Large matrices open and expand faster.
- **Scroll bars keep their size:** They used to shrink together with the matrix when zooming out.
- **Always a complete first row and column:** Scrolling now moves by whole rows and columns, so nothing is cut off at the top or on the left.
- **Names stay visible:** The name and the arrow of an expanded element no longer scroll out of view.
- **Zooming:** The headers never take more than half of the view. Far zoomed out, the matrix is drawn faster and more clearly.
- **Tooltips follow the mouse** from cell to cell.
- **Touchpads** scroll and zoom smoothly instead of in large steps.
- **Focus on this cell:** New name for *Show relation matrix* in the context menu of a cell. It still narrows the matrix to the consumer and the provider of that cell.

> Files in the native DsmSuite format `.dsm` can no longer be opened. `.dsi` files can still be opened and exported.

## Code Explorer
- **Search box always visible:** It no longer has to be opened with the magnifier. Ctrl+F goes to the search box, Esc clears it, and the number of matches is shown.
- **Search by name:** The search compares the name of an element and no longer its full path, like the tree and the DSM. Searching for a namespace no longer marks everything inside it. Use the Advanced Search to search by path.

## Fixes
- **Crash with very large projects:** The DSM, the cycle search and the system metrics could end the application when several thousand elements depend on each other in a row.
- **DSI files:** Constructors no longer appear below an element without a name.

# Version v1.0.152

## C# Parser

### New C# language features
- **Extension blocks (C# 14):** Two `extension(...)` blocks in the same class may contain members with the same name. The second one used to get lost, and its callers pointed to the first. Both are now separate elements. The receiver type and the constraints of the block are recorded as dependencies of its members.
- **Unions (C# 15):** A `union` is shown as a struct with dependencies on its case types. It used to be missing from the graph. Projects targeting `net11.0` need the .NET 11 SDK; the application itself still runs on .NET 10.

### Additional dependencies
- **Declared types:** `out Foo x`, `out var x`, variables declared in `for` and `fixed`, and typed deconstruction such as `(Foo a, int b) = ...`.
- **Type names in `case` labels:** `case Foo:`, and qualified names such as `Outer.Inner` in `case` labels and `switch` expressions.
- **Collection initializers:** `new Bag { 1, 2 }` calls `Bag.Add`, and `new Bag { ["a"] = 1 }` calls the indexer. An `Add` method used only this way no longer looks like dead code.
- **Attributes on enum members:** The attribute and the types and constants in its arguments are dependencies of the enum.

### Fixes
- `new Owner { Items = { 1 } }` reads the property `Items`. It was recorded as a write.

> A graph imported with this version can contain more dependencies than before. Architectural rules may report violations that were not visible until now.

## Dead Code
- **Public properties never get the confidence High:** Serializers and XAML bindings read them by reflection, which the analysis cannot see. This used to apply only to classes with `INotifyPropertyChanged`, so the properties of ordinary DTOs were rated High.
- **Properties show their contracts:** A property that overrides or implements something now has the same notes as a method. An overridden framework property such as `Exception.Message` was rated High; it is now Low, with the note `Implements external contract`.
- **Attributes of a property count for its getter and setter:** An unused setter below `[JsonPropertyName]` is now rated Low.
- **Overrides of framework members through your own base class:** With `abstract class CommandBase : ICommand`, the `Execute` methods of the derived commands are now recognized as called by the framework.
- **Inherited members that implement an interface:** In `class Derived : Base, IRun`, a call to `IRun.Run` now keeps `Base.Run` alive.

> The last point needs a new import. A project file saved with an older version does not contain the information.

## Call Tracing
- **Follow incoming calls through inherited members:** In `class Derived : Base, IRun`, a call to `IRun.Run` runs `Base.Run`. Since version 1.0.151 "Follow incoming calls (Heuristic)" stopped at `Base.Run` and did not show the callers behind the interface. It finds them again, and shows the classes that connect `Base` and `IRun`. The same applies to "Find abstractions", "Find specializations" and the MCP tools `find_incoming_calls` and `find_inheritance`. The false dependency from `Base` to `IRun` does not come back.

> This needs a new import as well.

## Project Files
- **Format version:** Project files now contain a version number of their format. If a file does not fit the application, loading it shows a clear message. Project files saved before this version can still be loaded.

## Import
- **One file type for C# code:** The import dialog now shows `.sln`, `.slnx` and `.csproj` files together. A single `.cs` file can be selected through the second entry of the file type list.

## Tree View
- **Exclude terms in the search:** A leading `-` now excludes a term in the Tree View as well, for example `search -tests`. Such a search used to find nothing. The exclusion checks the element's own name. To exclude everything below a namespace, use the Advanced Search, which checks the full name.

## Documentation
- `README.md` and [Supported projects and solutions](supported-projects.md) now explain why the solution should be built once before the import, and which .NET SDK is required.

# Version v1.0.151

## C# Parser
- **No false dependencies from base classes to unrelated interfaces:** In `class Derived : Base, IContract`, an inherited member of `Base` can implement a member of `IContract`. The graph then showed a dependency from `Base` to `IContract`, although `Base` does not know the interface. This could even produce cycles between assemblies. The dependency is no longer created.

## Cycle Search
- Events that implement or override another event no longer count as part of a cycle. This was already the case for methods and properties.

## Documentation
- Rewrote the description of the dead code analysis (`Documentation/Design/dead-code-algorithm.md`) as a step-by-step tutorial.

# Version v1.0.148

## Code Explorer

### Typed Incoming / Outgoing Submenus & Missing Edges
- **Dynamic Incoming / Outgoing submenus:** Reorganized the node context menu into clear blocks with dynamic **Incoming** and **Outgoing** submenus showing *All direct (`N`)*, *All deep*, the relationship types actually present on the node (e.g. `Calls (k)`, `Creates (k)`, `Uses (k)`, `Handles (k)`), and semantic searches (*Find Incoming Calls*, *Follow Incoming Calls*, *Find Specializations*, *Find Abstractions*). Also enabled inheritance, specialization, and abstraction commands for `record` types.
- **Unified edge-based counting (*Missing Edges*):** Renamed **Missing Neighbors** to **Missing Edges** (ribbon toggle KeyTip `ME`, legend, and project settings) and unified badge counts and context-menu counts onto a single edge-based definition `(source, target, type)` on the node itself:
  - Badge counts now match *All direct (`N`)* and the sum of the per-type entries in the context menu.
  - External code and `Handles` edges are counted consistently; display-only hide filters no longer affect counts.
  - Direct operations (*All direct*, per-type filters, *Explore Neighbors*, and the `↓` / `↑` keyboard shortcuts) act strictly on the selected node itself, while semantic and deep searches keep property-accessor expansion.
- **Less noise when hide filters are active:** Removed the obsolete hide-filter toast notification and its setting (active filters are shown in the status bar).

### Mermaid Class Diagram Export
- **Copy Mermaid class diagram:** Added a Mermaid export alongside PlantUML in the **Code Explorer → Export** menu. Copies raw Mermaid `classDiagram` syntax to the clipboard with hierarchical nested `namespace` blocks (requires **Mermaid >= 11.15.0**), collision-free identifiers with display labels, Mermaid tilde generics (`~T~`), inline stereotypes (`<<interface>>`, `<<struct>>`, `<<enumeration>>`, `<<record>>`, `<<delegate>>`), and the same UML arrow semantics as PlantUML (`--|>`, `..|>`, `-->`, `..>`).

## Documentation
- Rewrote the DSM tutorial (`Documentation/dsm-tutorial.md`) and restructured `README.md`.

# Version v1.0.147

## Repository Cleanup

### New repository layout
The repository root used to hold 16 project folders, 4 test fixtures and stray files side by side. It is now grouped by role:

- **`src/`** — all shipping projects plus the `DartExtractor` package.
- **`tests/`** — the NUnit suite (`Tests/`), the `ApprovalTestTool`, and the parser-input fixtures under `tests/Fixtures/` (`TestSuite`, `TestSuiteDart`, `TestSuiteGenerated`, `TestSuiteClangd`).
- **`ThirdParty/`** — the vendored DsmSuite and the license lists in `ThirdParty/Notices/`. The release package still ships them as `ThirdPartyNotices/` next to the executable.
- **`CSharpCodeAnalyst.slnx`** replaces the `.sln`, with solution folders App, Core, Features, Importers, Tools, Tests and ThirdParty.
- Local build and publish output now goes to the git-ignored `artifacts/` folder.
- Removed the stale `rules.txt` from the root. It still referenced the long-gone `CSharpCodeAnalyst.Contracts` assembly; the rules used by CI are in `architecture.rules.txt`.

Nothing changes for users of the application or the CLI. For contributors with open branches: git follows most renames on rebase, but edits to `.csproj` files and to the old `.sln` have to be carried over by hand.

### CI pipeline sample (`samples/ci-pipeline`)
- **Python is no longer needed:** The composite action used to run a legacy text-scraping script on every call, so the runner silently needed Python. That script, its companion merge script and their JSON schema are removed, together with the action's **`parse-results`** input. Remove that input if your workflow sets it. To process findings further, read the SARIF report.
- **Fixed the action snippet in the README:** It now references the action as `ATrefzer/CSharpCodeAnalyst/samples/ci-pipeline/action@main`, because the previous `./` path only worked inside this repository. It also adds the `checkout` and `setup-dotnet` steps it was missing.
- Fixed a dead documentation link in the example rules.

### Resource designer files
- Regenerated the `Strings.Designer.cs` files from their unchanged `.resx` files. They had drifted because they were edited by hand: the application's file was missing 108 getters, and TreeMap's `Strings` class is now `internal` to match its generator setting. `CLAUDE.md` now states that these files are generated, not hand-maintained.

# Version v1.0.146

### Contextual Ribbon & Workspace Navigation

- **Contextual ribbon tabs:** Moved view-specific commands into dedicated contextual ribbon tabs (**Code Explorer**, **Architectural Rules**, and **DSM**) that appear and activate automatically when their working-area tab is selected, while keeping **Home** active at startup for loading and importing projects.
- **Always-visible analysis quick-launch bar:** Added a compact launcher (**Cycles**, **Analyzers**, **Rules**, **DSM**, **Feature Map**) on the right side of the ribbon tab strip so any analysis view can be opened in one click without switching back to **Home**.
- **Cleaner tool views:** Removed the inline toolbar from **Architectural Rules** (moving the syntax-help icon into the editor header) and the floating top-left overlay from **DSM** (keeping *Full matrix*, *Compact headers*, *Open DSM/DSI*, and *Export DSI* reachable at every zoom level without obscuring the matrix).
- **Code Explorer ribbon refinements:** Moved **AI Advisor** (into its own **AI** group) and **Legend** into the **Code Explorer** contextual tab, moved **Export DSI** to the **DSM** tab, and hid the unused **Flat Graph** toggle.

## Architectural Rules

- **Exact line numbers & jump-to-line on warnings:** Rule warnings (such as typos in a merged `RESTRICT` group) now carry the exact line number of the offending rule, with clickable `L…` jump buttons in the warnings banner and `Line <n>:` prefixes in CLI output. Grouped `RESTRICT` violation cards also list all participating lines in their tooltip.
- **Smarter \*Remove unused rules\* cleanup:** `RESTRICT` rules with an unmatched target are now removed when another kept `RESTRICT` rule already covers the same (or a broader) source set, while solitary or group-bridging `RESTRICT` rules remain protected to preserve enforcement.

## C++ / Qt `clangd` Importer

- **Fixes against real `clangd-indexer` output:** Improved owner resolution for unscoped/anonymous enums, anonymous structs/unions, local classes, and partial template specializations; resolved `using`/`typedef` type aliases transitively; excluded Qt `moc`-generated files (`moc_*.cpp`, `*.moc`) inside the source root; and prevented `::` inside parameter lists from splitting scopes.
- **Factory `Creates` & method-group references:** Factory methods now emit `Creates` edges on their class (restricting the self-construction exception to delegating/base constructor calls), and non-call function references (`&Class::Method`, function pointers, and Qt `connect`/`disconnect` slots) are classified as `Uses` with `IsMethodGroup` for cleaner incoming-call exploration.
- **Recorded Qt 6 fixture & scanner cleanup:** Added a recorded `clangd-indexer` fixture (`TestSuiteClangd` / `ClangdFixtureApprovalTests`) and split the source scanner cleanly into C++ and Qt modules.

Automated build **v1.0.146**

- Build number: 146
- Commit: [`09f8453`](https://github.com/ATrefzer/CSharpCodeAnalyst/commit/09f84535eee9507902a6f2c4771b134b9456fcea)

# Version v1.0.145

Ran checking branch commits for release notes summary

## Feature Map
A new view that sits right between the **Code Explorer** (great for details, quickly crowded at scale) and the **DSM** (great bird's-eye overview, hard to trace paths). Pick any class—or right-click one in the tree and select **Explore in Feature Map**—to see how a feature spans your solution, either **Outgoing** (*what it uses*) or **Incoming** (*what depends on it*).

- **Whole-solution map:** See every assembly and class at once, lit up by hop distance. Widely used helpers (like loggers) are folded away by default so they don't flood the view.
- **Step-by-step flow views:** Explore reached dependencies grouped by assembly/namespace or drill down one column at a time, with **Flow** mode following calls across interfaces to their implementations.
- **Shortest path & edge inspection:** Hover or click any type to trace its shortest path from the start, and click any edge to inspect the underlying member-level relationships in the Info panel.
- **Bridge to Code Explorer:** Send the shortest path, your traced trail, or the reached types directly to the Code Explorer canvas for member-level analysis.

## Other Improvements
- Removed the redundant **Statistics** tab.
- Fixed an MSBuild target-framework conflict when running the desktop app from JetBrains Rider (`NETSDK1005` on `CSharpCodeAnalyst.Cli`).

# Version v1.0.144 

## Architectural Rules & Cross-Platform CLI (`CSharpCodeAnalyst.Cli`)

- **Dedicated Architectural Rules workspace tab:** Replaced the modal/floating rules dialog with a split workspace tab (editor with line-number gutter on the left, live results on the right) featuring inline parse errors with jump-to-line, expandable violation cards, filtering, direct code preview from violations, and a confirmation prompt before overwriting rules via *Generate Rules*.

- **New cross-platform CLI runner (`CSharpCodeAnalyst.Cli`):** Extracted the UI-free rule engine (`CSharpCodeAnalyst.ArchitecturalRules`) and built a dedicated console application (`OutputType=Exe`, `net10.0`) that runs on **Windows, Linux, and macOS** without any `WinExe` / `Start-Process` workarounds.

- **Cleaner CLI & CI experience:** Separated `stdout` (readable report only, ready for `>` or `tee`) from `stderr` (progress, diagnostics, and errors), made `-validate` optional, kept `-sarif:<file>` for single-pass SARIF 2.1.0 generation, and added `-quiet`, `-exclude-projects`, and `-include-external`.

- **Linux CI support:** Automatically enables `EnableWindowsTargeting=true` for MSBuild on non-Windows hosts, allowing GitHub Actions architecture checks and SARIF uploads to run directly on `ubuntu-latest`.



## Graph Exploration & Mental Map Preservation

- **Stable incremental layout:** Exploring the graph now patches Cytoscape incrementally instead of tearing down and rebuilding it — preserving selection and existing node positions, anchoring the viewport around the focused element, smoothly animating updates, running `fcose` incrementally, and skipping re-layout on delete/collapse.

- **Shortcuts & fixes:** Added keyboard shortcuts `L` (re-layout) and `F` (fit to screen), and fixed an undo/auto-fit issue.

- **Optional Missing-Neighbor Badges:** Added an opt-in **Missing Neighbors** ribbon toggle that displays incoming/outgoing hidden neighbor counts directly on canvas nodes (including missing edges between nodes already on the canvas), backed by a fast reverse-adjacency index and automatically hidden during PNG/SVG export.

- **Direct drag-and-drop into the graph:** Elements can now be dragged directly from the Tree View or Advanced Search onto the WebView2 graph canvas (removing the third-party `gong-wpf-dragdrop` dependency).

- **Incoming call exploration:** Deferred lambda and delegate `Uses` edges are now included as terminal endpoints.



## Code Preview, Search, Tree View & Workspace UI

- **Floating pinnable Code Preview window:** Inspect source code snippets directly inside the app (including from Architectural Rules violations), with multi-location navigation and a pin mode that follows graph selection.

- **Virtualized Tree View & multi-select:** Reworked the code structure tree with virtualization, cancellable async search, compact match counts, and multi-select support.

- **Advanced Search improvements:** Added extensible code graph queries, async filtering, unified search placeholders, and multi-item drag-and-drop.

- **Workspace & ribbon overhaul:** Reorganized ribbon tabs, moved the Info panel into a dedicated right-hand inspector pane, and added a global status bar.



## AI Advisor

- **GitHub Copilot CLI provider:** Added support for using a locally installed and signed-in GitHub Copilot CLI as an alternative to configuring an HTTP API endpoint and API key (used by default when no API key is stored).



## C++ / Multi-Language & Linux Tooling (`CSharpCodeAnalyst.Linux`)

- **New `CSharpCodeAnalyst.Linux` CLI:** Self-contained single-file Linux binary (no .NET installation required) for importing codebases on Linux via `-doxygen` (C++, Python, Java) or `-clangd` (C++ YAML) into compact plain-text graph files that can be opened on Windows.

- **C++ `clangd` YAML importer with Qt signal/slot support:** Added semantic C++ import from `clangd-indexer --format=yaml` (both in the desktop app and on Linux), including Qt5/Qt6 signal/slot detection and grouping of C++ free functions into a synthetic `_free` container.



## Git History, Packaging & Stability

- **Git history provider:** Improved performance, progress reporting, and artifact commit-date handling.

- **Unified release packages:**

&#x20; - `CSharpCodeAnalyst-win-x64.zip` — Windows desktop application **plus** `CSharpCodeAnalyst.Cli.exe` sharing the same Roslyn/`CodeGraph` assemblies.

&#x20; - `CSharpCodeAnalyst.Cli.zip` — Standalone cross-platform architectural rules CLI (Windows, Linux, macOS; requires .NET 10 SDK).

&#x20; - `CSharpCodeAnalyst.Linux-x64.zip` — Self-contained Linux single-file tool for Doxygen and clangd imports.

- **MSBuild package alignment:** Pinned `Microsoft.Build*` packages to `18.7.1` for `net10.0` (matching Roslyn `5.12.0`), eliminating `NU1701` restore warnings and false `MSBuildWorkspace` parser failure notices.

-  Added Security.md



Automated build **v1.0.144**

- Build number: 144
- Commit: 08d63e25ed0a324d3b4466ae0021edcd923e1ecc

