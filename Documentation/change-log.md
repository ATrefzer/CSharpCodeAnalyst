## What's New

# Version v1.0.1xx

Ran checking branch commits for release notes summary

### Feature Map
A new view that sits right between the **Code Explorer** (great for details, quickly crowded at scale) and the **DSM** (great bird's-eye overview, hard to trace paths). Pick any class—or right-click one in the tree and select **Explore in Feature Map**—to see how a feature spans your solution, either **Outgoing** (*what it uses*) or **Incoming** (*what depends on it*).

- **Whole-solution map:** See every assembly and class at once, lit up by hop distance. Widely used helpers (like loggers) are folded away by default so they don't flood the view.
- **Step-by-step flow views:** Explore reached dependencies grouped by assembly/namespace or drill down one column at a time, with **Flow** mode following calls across interfaces to their implementations.
- **Shortest path & edge inspection:** Hover or click any type to trace its shortest path from the start, and click any edge to inspect the underlying member-level relationships in the Info panel.
- **Bridge to Code Explorer:** Send the shortest path, your traced trail, or the reached types directly to the Code Explorer canvas for member-level analysis.

### Other Improvements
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

