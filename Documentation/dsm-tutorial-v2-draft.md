# Reading DSMs

[TOC]

![](Images/full.png)

## Why Use a Matrix When You Already Have a Graph?

A node-and-edge graph is intuitive at 15 elements and unreadable at 500. Edges cross, automatic layouts rearrange existing nodes whenever the graph changes (destroying your mental map), and it is hard to tell whether you are looking at the whole system or just a dense corner of it.

A Dependency Structure Matrix (DSM) trades intuitive arrows for scalability. Every element gets one row and one column. There are no crossing lines, the layout is deterministic, and a codebase of a thousand types fits on a single screen.

That makes the DSM and the **Code Graph Explorer** complementary rather than competing views:

* **Use the DSM to scan the whole system** — spot cycles, oversized modules, leaking internals, misplaced classes, and stray dependencies.
* **Use the Code Graph Explorer to inspect a small slice** — once the DSM points to 5 or 15 suspicious types, trace exact call chains, inheritance paths, or explicit layers in the graph.

All screenshots come from the **DSM** tab of **C# Code Analyst**. **Appendix A** documents what is in the matrix, what its colours mean, and how to navigate it.

---

## 1. Two Minutes to Read Your First Matrix

All examples here follow one convention:

> **A number in cell (row R, column C) means: C uses R.**

A quick mnemonic: read **from the top down, then left** — column calls row.

Two reading directions follow directly:

* **Across a row:** *"Who uses me?"* (fan-in / afferent coupling). A full row means many parts of the system rely on this element.
* **Down a column:** *"What do I use?"* (fan-out / efferent coupling). A full column means this element reaches into many other parts.

**If you keep mixing up rows and columns:** click any **row header** in C# Code Analyst. A coloured bar appears on the right edge of every related row header — **green** means *"uses my selection"*, **blue** means *"used by my selection"*, **orange** means *"both"*. You do not need to memorize the convention to start exploring.

*Note on external literature:* roughly half of DSM tools and books use the mirrored convention (row uses column). If a matrix elsewhere appears backwards, check its convention first.

### Applying the rule: DSM vs. Graph on one concrete question

Suppose you want to know which types from `CSharpCodeAnalyst.AnalyzerSdk` the `CSharpCodeAnalyst` application actually uses.

With the reading rule in mind, expand `AnalyzerSdk` and scan down column `1 CSharpCodeAnalyst` (*"What do I use?"*). In one glance you see both what is used (`IAnalyzer`, `IPublisher`, `SearchExpressionFactory`, `IExpression`, …) and what stays completely unused from outside (`FullNameSearch`, `NameSearch`, `Term`, `PascalCaseSearch`):

![](Images/public-interface.png)

In the Code Graph Explorer, answering the same question takes two steps: add both assemblies, click **"Complete relationships (deep)"** on the graph toolbar (which pulls in relationships in both directions between the two assemblies), then run **"Focus on outgoing (deep)"** on `CSharpCodeAnalyst` to remove the reverse direction and keep only what the application uses:

![](Images/public-interface-graph.png)

Both views give the same answer. The matrix is faster for *"what touches what across the system?"*; the graph is better for *"how does A reach B through C?"*.

---

## 2. The First Look: Squinting at the Shape

Before reading individual cells, zoom out and look at the matrix as a picture. The overall shape tells you more than any single number.

**The lower-left triangle.** In this convention, tools sort consumers toward the top and foundations toward the bottom. In a cycle-free, layered system, every entry lands in the **lower-left triangle**: elements higher up use elements further down. Dependencies flow downhill like water.

In the top screenshot (`full.png`), every single number sits below the diagonal. At the assembly level, the system is cycle-free. You can also see two largely separate subsystems (`CSharpCodeAnalyst.*` in rows 1–536 and `DsmSuite.*` in rows 540–826) that meet only in column 1, where the application wires the viewer in.

**The block diagonal.** The second healthy pattern: dense squares along the diagonal (lots of interaction *within* a module) surrounded by empty space (little interaction *between* modules). That is the visual definition of high cohesion and loose coupling. You see this once you expand namespaces: inside `DsmViewer.ViewModel` things may be busy, while the area between `ViewModel` and `CodeParser` stays empty.

**The starry sky.** The unhealthy counterpart: entries scattered across the whole matrix, on both sides of the diagonal, with no recognizable blocks. Every part talks to every other part. Such a system has no architecture, only code. Fine-grained analysis does not help much here — the first step is establishing basic boundaries at all.

A useful rule of thumb: **a healthy system looks boring in a DSM.** Triangle, compact blocks, lots of whitespace. Anything that catches the eye — entries above the diagonal, crosses, lonely numbers far away from the diagonal — is worth investigating.

### What the DSM does not show well: exact layer depth

Triangularization (sorting) guarantees that an acyclic graph fits below the diagonal, and puts consumers above their providers. It does **not** produce a unique order — two different tools will sort independent branches differently.

So use the DSM to verify **whether** layering holds (nothing above the diagonal), not to read off **which** numbered layer an assembly belongs to. For an explicit layer view, open the graph with a hierarchical layout such as ELK:

![](Images/layer-graph.png)

*Note on shading:* in C# Code Analyst, expanding a module draws a shaded square along the diagonal (one shade per nesting level). That shading shows module size and nesting depth, **not** coupling. Dependencies are the numbers (or dark cells when zoomed out); cycle cells are marked orange. See Appendix A for details.

---

## 3. Everyday Questions a DSM Answers

Instead of memorizing patterns in the abstract, it helps to approach a DSM with concrete questions from day-to-day work.

### 3.1 "I'm new to this codebase — where do I start reading?"

Expand the tree (or zoom out on the full matrix) and look at row and column density. Every element leaves a fingerprint made of two values: how full its row is (fan-in) and how full its column is (fan-out). Five roles show up in almost every codebase:

* **The foundation (full row, empty column).** Many use it, it uses nothing — e.g. `CodeGraph` (153, 1, 47, 86, 11) and `Common.Util`. **Start reading here** to understand the core domain model.
  *Watch out for dumping grounds:* a domain core like `CodeGraph` is supposed to look like this. A `Common.Util` that grew into a bin for "didn't know where to put it" is a disguised coupling amplifier. Test: expand it. If it decomposes into unrelated sub-clusters (logging, string helpers, file I/O) used by *different* consumers, it is three modules masquerading as one.
* **The orchestrator (empty row, full column).** Uses everything, used by no one — e.g. `CSharpCodeAnalyst` (column 1: 14, 9, 9, 24, 89, 153, …). **Read this second** to see how the pieces are wired together. At the application root, this shape is expected. In the middle of domain logic, an orchestrator "service" with an empty row and full column often holds logic that belongs in the modules it calls.
* **The interface package (few populated cells in its row, almost empty column).** `Contracts` and `AnalyzerSdk` fit this pattern: they have high dependency counts, but only in the columns of their intended consumers (`AnalyzerSdk` is used by `CSharpCodeAnalyst` with 89 and `Analyzers` with 87). High numbers here are healthy because they are concentrated in the right places rather than scattered across the codebase.
* **The god class (full row AND full column — a cross).** Used by many *and* uses many. Visually, horizontal and vertical entries cross on the diagonal. This is a **change amplifier**: the full column gives it many reasons to change, and the full row radiates every change upward to many callers. Rarely visible at the assembly level; look for it at the class level behind names like `Manager`, `Context`, `Engine`, or `Helper`.
* **The island (empty row, empty column).** Used by nobody, uses nothing. Usually dead code, a plugin loaded via reflection (static analysis cannot see it), or an entry point the parser missed.

### 3.2 "What is this module's *real* public interface?"

`public` modifiers define what can be called from outside; the DSM shows what actually is called:

1. Expand a namespace (e.g. `CSharpCodeAnalyst.AnalyzerSdk` or `CodeParser`) to see its classes.
2. Ignore everything inside its own diagonal block — that is internal traffic.
3. Scan the rows of that module in columns **outside** the block. Every row with an entry is part of the module's **de facto interface**.

Three checks follow immediately:

* **De facto vs. intended:** if 15 of 20 classes are used from outside, the namespace boundary is mostly decoration. The smaller the share of externally touched rows, the tighter the encapsulation.
* **Concrete vs. abstract:** are callers binding to interfaces/DTOs (like `IAnalyzer`, `IExpression`, `Contracts`), or reaching past them straight into concrete implementation classes? Look back at `Images/public-interface.png`: external callers touch `SearchExpressionFactory` and `IExpression`, while the concrete search implementations (`FullNameSearch`, `NameSearch`, `PascalCaseSearch`) stay blank — cleanly hidden behind the factory.
* **Breadth vs. depth:** five consumers using one facade class is healthy; five consumers each reaching into a different internal class means the module is leaking from five wounds.

**Tip (relation matrix):** if you want to inspect the exact coupling between just two modules without expanding the whole tree, **right-click the cell** where they meet and choose **Show relation matrix**. The view filters down to only those two subtrees. Click the **Home** button in the top-left corner to return to the full matrix.

### 3.3 "Where are the cycles — and where do I cut them?"

Cycles matter because the elements involved form **one inseparable module**, regardless of how the namespaces are drawn. None of them can be understood, tested, or extracted on its own.

Because the rows are sorted topologically:

* **Anything above the diagonal is guaranteed to participate in a cycle.** In an acyclic graph, sorting pushes every entry below the diagonal.
* **Orange cells mark direct two-cycles** (A uses B and B uses A). They appear mirror-symmetrically across the diagonal — mentally fold the matrix along the diagonal, and any two cells landing on each other are a mutual dependency. No sort order can hide a mirrored pair; one of the two cells always stays above the diagonal.

![](Images/simple-dependency.png)

* **Several cells above the diagonal in one area mark a cycle cluster.** Look at `DsmSuite.DsmViewer.Application.Actions`:

![](Images/multiple-cycles.png)

![](Images/graph.png)

Sort order: `Snapshot`, `Filtering`, `Management`, `Element`, `Relation`, `Base`. Four cells sit above the diagonal — and each has a filled orange mirror cell below the diagonal. All four go through `Management`: `Management` uses `Snapshot` and `Filtering`, while `Element` and `Relation` use `Management` (and vice versa).

That shape tells you how to break it: this is not a long ring, it is a **star around a mediator** (typical with callbacks). Because all four cycles return to the same hub, they can often be broken with the same mechanism (an interface or event). Once inverted, the star collapses into a clean hierarchy with `Management` on top.

<details>
<summary>Background: how the square bounds longer cycles (and why other tools have bystanders)</summary>

A cycle over three or more elements (`A → B → C → A`) has no orange mirrored pair. After sorting, at least one edge still has to climb uphill — sitting **above** the diagonal at `(row i, column j)`.

Draw the horizontal and vertical lines from that cell to the diagonal. Because all non-cycle edges run downhill (below the diagonal), any return path from the upper element back down to the lower element cannot leave that span. The resulting square is the search area for the cycle: every cell **above** the diagonal inside it is guaranteed to be on a cycle; cells **below** the diagonal inside it are candidates for the return path.

When multiple cells sit above the diagonal and their squares overlap, merge overlapping squares until nothing merges anymore (in the `Actions` example above, the four squares share `Management` and merge into the 5×5 red square from `Snapshot` to `Relation`).

In general DSM tools, a merged square is only a *hull*: an unrelated bystander (e.g. `Base`) could happen to be sorted into the middle of the span. **C# Code Analyst** sorts using strongly connected components (Tarjan + topological sort), so each cycle cluster is always kept as one contiguous block with no bystanders inside. Keep the bystander caveat in mind if you read matrices from other tools.

</details>

### 3.4 "Which dependency should I clean up first?"

Cell numbers (reference counts) mean completely different things depending on where they sit:

* **High numbers in expected places** — the `153` from `CSharpCodeAnalyst` to `CodeGraph`, or the `74` from `DsmViewer.Application` to `DsmViewer.Model` — mark **load-bearing walls**. You do not want to remove them, but you want to know where they are before refactoring around them. A high number between two modules that are *supposed* to be independent means the opposite: they are fused, and the separation exists only on paper.
* **Low numbers in unexpected places** — a lonely `1` or `2` far away from other entries — are usually a forgotten `using`, a shortcut under deadline pressure, or a misplaced helper class. For instance, in `full.png`, `CSharpCodeAnalyst` has a `1` on `DsmSuite.DsmViewer.View`. Here that single reference is intentional (embedding the viewer control — a deep module with a narrow entry point). Elsewhere, a lonely `1` is often accidental. The DSM raises the question; the code answers it.
* **Far bottom-left entries (layer-skipping):** an entry sitting below the diagonal is cycle-free, so it will never turn orange. Still, if an entry sits far in the bottom-left corner, a top-level module is reaching straight past intermediate layers into a low-level one. Expected for shared models or `Contracts`; worth checking if UI code reaches directly into persistence.

A practical cleanup rule follows: **prioritize by damage divided by weight.** A cycle or layering violation with weight `2` takes an hour to fix; the same violation with weight `90` is a project. Start with the `1`s and `2`s — each one removed makes the matrix cleaner and exposes the next real issue.

### 3.5 "Is this class in the wrong namespace?"

Expand two neighbouring namespaces and scan along the diagonal blocks. If a class sits inside Namespace A's block, has **no** entries within block A, and has several entries in Namespace B's block, it probably lives in the wrong namespace.

In a Solution Explorer tree, misplaced classes sit quietly for years. In a DSM, an empty stretch inside the home block paired with a cluster outside it stands out immediately.

### 3.6 "Can I extract this module into its own project or package?"

Before creating a new project or NuGet package, inspect the target module's block from three angles:

1. **Down its column (below the block):** every dependency the extracted package would have to bring along.
2. **Across its row (outside the block):** every caller that will be affected, and which classes form the API surface you have to keep stable.
3. **Above the diagonal (in its row or column):** any cycle that currently makes a clean extraction impossible.

Look at `DsmSuite.Common.Util` in `full.png`: it is used by five `DsmSuite` assemblies (`ViewModel`, `Application`, `Analyzer.Model`, `DsmViewer.Model`, `Common.Model`) plus a single `1` from `CSharpCodeAnalyst`. That tells you immediately that `Common.Util` is de facto `DsmSuite`-internal, not a solution-wide utility — removing that one reference cleanly separates the two suites if they ever split into separate repositories.

### 3.7 "If I touch this, who trembles?" (Change impact & testability)

You can trace blast radius directly in the matrix. Suppose you plan a breaking change to `CodeGraph`:

1. Read `CodeGraph`'s row: every directly affected assembly.
2. For each of those, read *its* row in turn: the indirectly affected assemblies.
3. Repeat until nothing new appears. That is the **transitive closure** — the worst-case shockwave of a change.

In a lower-triangular system, the wave travels strictly upward and stops at the application root. Inside a cycle cluster, the wave loops through the entire square no matter which member you touch.

> **C# Code Analyst** computes the average transitive closure across all types as **Propagation Cost** on its metrics tab. The absolute percentage is hard to judge on its own, but tracking its **trend across releases** is useful: if it climbs steadily, the codebase is felting up even when individual commits look tidy.

A side note on **unit testing**: at the class level, scan for the fullest columns (highest fan-out). Those are usually the classes with the most constructor dependencies and the heaviest mock setup — good candidates when you want to improve testability by splitting responsibilities.

---

## 4. Quick Reference: Pattern → Meaning → Action

| What you see | What it usually means | Next step |
|---|---|---|
| Everything below the diagonal, compact blocks | Cleanly layered, cohesive modules | Leave alone; check zoomed-in areas only where needed |
| Scattered dots on both sides ("starry sky") | No enforced boundaries | Establish coarse layers before doing fine-grained refactoring |
| Any entry above the diagonal | Cycle (guaranteed) | Inspect the block; break the smallest weight first |
| Orange mirrored pair | Direct two-cycle (`A ↔ B`) | Right-click → **Show relation matrix**; invert one side via interface/event |
| Cross on the diagonal (full row + full column) | God class / change amplifier | Expand or inspect class; split by responsibility |
| Full row at the bottom, empty column | Core foundation — or `Util` dumping ground | Expand: one domain core = keep; unrelated clusters = split |
| Lonely `1` or `2` far from the diagonal | Accidental shortcut or narrow integration point | Right-click → **Show relation matrix**; delete if accidental |
| Empty in own block, populated in neighbour's | Misplaced class | Move class to the namespace it actually talks to |
| Most rows of a module touched from outside | Perforated encapsulation | Hide internal classes behind a facade or `Contracts` |
| Entry far in the bottom-left corner | Layer-skipping (acyclic, but bypasses middle layers) | Fine for shared models/contracts; suspicious for `UI → Persistence` |

**The three-second eye test:**
* **Good:** predictable. Someone who knows the architecture can guess where the numbers sit and be right. Dense blocks on the diagonal, whitespace between them, heavy weights concentrated on explicit contract packages.
* **Bad:** surprises everywhere — entries above the diagonal, crosses in domain logic, `Common`/`Util` with the fullest row, and lots of stray `1`s acting as gravel in the gearbox because no single `1` ever looked worth fixing.

---

## 5. Practice on the Real Matrix

Try answering these four questions on `Images/full.png` and `Images/zoomed.png` before opening the answers.

**1. In `full.png`, why is it a good sign that the row of `CSharpCodeAnalyst` (row 1) is completely empty?**

<details>
<summary>Answer</summary>

`CSharpCodeAnalyst` is the application at the top of the dependency chain. Any entry in its row would mean a library depends back on the application, inverting the dependency direction and making the library unusable on its own.

</details>

**2. `CSharpCodeAnalyst.Analyzers` has entries `87` (on `AnalyzerSdk`) and `86` (on `CodeGraph`) in its column, and nothing else. What does that say about the plugin design?**

<details>
<summary>Answer</summary>

The analyzers talk exclusively to the SDK contract and the graph model — not to the host application, not to the parser, and not to the DSM viewer. That is the matrix signature of a clean plugin boundary: extensions depend on the contract and the data model, nothing else.

</details>

**3. `DsmSuite.Common.Util` is used by five `DsmSuite` assemblies plus a single `1` from `CSharpCodeAnalyst`. What does that tell you if you ever want to separate the two suites?**

<details>
<summary>Answer</summary>

`Common.Util` is de facto a `DsmSuite`-internal library. Only a single type reference ties the `CSharpCodeAnalyst` side to it, so decoupling the two suites requires touching just that one spot (inspectable directly via right-click → **Show relation matrix**).

</details>

**4. Look at the fully expanded, zoomed-out matrix below (`zoomed.png`). How do you read the overall picture, and where would you look first in a refactoring review?**

![](Images/zoomed.png)

<details>
<summary>Answer</summary>

The overall architecture is cleanly layered (almost everything lies below the diagonal, clear diagonal blocks, and the intentional `Analyzers → Analyzers.Sdk` coupling stands out as a neat rectangular band).

Two places stand out for a closer look:
1. **The oversized top-left block (`Large Module`):** this is the top-level application (`CSharpCodeAnalyst`), roughly a quarter of all types in the solution. Its column reaches down across the entire system (it wires everything together), while its row is empty. Internally it still breaks into sub-blocks, which makes it a candidate to check whether parts belong in dedicated feature assemblies.
2. **The tiny orange markers in the lower-right blocks:** internal cycles inside `DsmSuite` assemblies (such as the `Actions` cluster from section 3.3). Zooming in there gives concrete, bounded refactoring targets.

</details>

---

## Appendix A: The Matrix View in C# Code Analyst

What is in the matrix on the **DSM** tab, what its colours mean, and how to operate it. Most of this is not labelled in the UI itself, so use this as a lookup.

### What is in the matrix

* **One row per type.** Methods, fields, and properties are not shown individually; their dependencies roll up to the containing type. Types outside the solution are omitted.
* **Single-child namespaces are collapsed into one row**, so a row can read `CSharpCodeAnalyst.CodeGraph` instead of forcing two expands that each reveal one line. A row label is always the path relative to its parent.
* **Rows and columns are sorted automatically** so dependencies fall below the diagonal, and every cycle cluster is kept as one contiguous block.

Every dependency appears **once**, from a column at the top to a row on the left.

### Order numbers and column headers

Every row carries a sequential number, repeated in its column header to cross-reference column and row. The numbering follows the currently visible tree, so **it changes whenever you expand or collapse an element** — do not note down numbers as permanent IDs.

Column headers show the element name next to the number, which makes the header strip tall. The **collapse toggle button** in the top-left toolbar reduces headers to numbers only, reclaiming vertical space when you only care about the overall shape.

### Diagonal blocks

Expanding an element draws a shaded square on the diagonal covering its descendants:

> **Inside the square** = internal to that assembly or namespace.
> **Outside the square** = crosses the boundary.

Four shades of blue-grey indicate nesting depth (darker = deeper) and **repeat after four levels**: the fifth level looks like the first. On deeply nested trees, verify block boundaries by their edges rather than by shade alone.

### Cell colours

| Colour | Meaning |
|---|---|
| Light neutral | No dependency, outside any expanded block |
| Blue-grey ramp (4 shades) | Inside an expanded block (darker = deeper) |
| **Warm orange** | **Mutual dependency (direct two-cycle)** |

Orange overrides block shading so cycles stay visible inside expanded modules. Hovering or selecting a row or column draws a translucent crosshair overlay to trace cells back to their headers.

### Cell numbers

The number is the **dependency weight**: how many distinct type-to-type dependencies are aggregated under that pair of elements. Above `9999` it displays `>9K`; the tooltip always shows the exact count.

> **Fully expanded, every populated cell reads `1`.** One type depending on another counts once, regardless of how many method calls or field accesses exist between them. Numbers on collapsed rows are sums of the type-level cells inside.

### Zoomed out

Below roughly one-third zoom, numbers become too small to read and are dropped:

| Appearance | Meaning |
|---|---|
| Light | Empty cell |
| **Near-black fill** | **Populated cell** |
| **Warm orange** | **Cycle** |

Diagonal block shading stays visible, so module structure and dependency density remain readable together. Hovering any cell still shows the exact names and weight in the tooltip.

### Coloured bars beside row headers

The vertical bar on the right edge of each row header is **relative to the row you last clicked**:

| Colour | Meaning |
|---|---|
| Green | This row **uses** the selected element |
| Blue | This row **is used by** the selected element |
| Orange | Both — **mutual dependency** |

Requires a **row** selection. Clicking a column header draws the crosshair but clears the bars.

### Controls & toolbar

* **Ctrl + mouse wheel:** zoom the matrix (from zoomed-out overview up to 400%).
* **Wheel / Shift + wheel:** scroll vertically / horizontally from anywhere in the matrix, headers included. (Scroll bars shrink when zoomed out, so the wheel is usually easier.)
* **Click a row header:** select it and light up the green/blue/orange indicator bars.
* **Click the arrow on a row header:** expand or collapse; hold **Shift** to expand or collapse recursively.
* **Hover a cell:** tooltip with consumer, provider, and exact weight. **Hover a header:** full element name and type.
* **Right-click a cell → Show relation matrix:** filter the view down to just that cell's consumer and provider subtrees, hiding everything else.
* **Top-left toolbar** (hides automatically when zoomed far out):
  * **Open file:** load an external `.dsm` or `.dsi` file into the tab.
  * **Home:** restore the full matrix and reset zoom to 100% (undoes *Show relation matrix*).
  * **Toggle column names:** switch column headers between `number + name` and `number` alone.

The view is **read-only**: it is a projection of the parsed code, so there is nothing to edit here. Metrics are computed on the application's own metrics tab rather than shown beside the rows.
