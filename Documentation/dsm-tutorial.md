# Reading DSMs

[TOC]

![](Images/full.png)

## Why Use a Matrix When You Already Have a Graph?

A node-and-edge graph is intuitive at 15 elements and unreadable at 500. Edges cross, automatic layouts rearrange existing nodes whenever the graph changes (destroying your mental map), and it is hard to tell whether you are looking at the whole system or just a dense corner of it.

A Dependency Structure Matrix (DSM) trades intuitive arrows for scalability. Every element gets one row and one column. There are no crossing lines, the layout is deterministic, and a codebase of a thousand types fits on a single screen.

That makes the DSM and the **Code Graph Explorer** complementary rather than competing views:

* **Use the DSM to scan the whole system**: spot cycles, oversized modules, leaking internals, misplaced classes, and stray dependencies.
* **Use the Code Graph Explorer to inspect a small slice**: once the DSM points to 5 or 15 suspicious types, trace exact call chains, inheritance paths, or explicit layers in the graph.

All matrix screenshots come from the **DSM** tab of **C# Code Analyst**. **Appendix A** documents what is in the matrix, what its colours mean, and how to navigate it.

---

## 1. Two Minutes to Read Your First Matrix

All examples here follow one convention:

> **A number in cell (row R, column C) means: C uses R.**

A quick mnemonic: read **from the top down, then left**. Column calls row.

Two reading directions follow directly:

* **Across a row:** *"Who uses me?"* (fan-in, afferent coupling). A full row means many parts of the system rely on this element.
* **Down a column:** *"What do I use?"* (fan-out, efferent coupling). A full column means this element reaches into many other parts.

**If you keep mixing up rows and columns:** click any **row header** in C# Code Analyst. A coloured bar appears on the right edge of every related row header. **Green** means *"uses my selection"*, **blue** means *"used by my selection"*, **orange** means *"both"*. You do not need to memorize the convention to start exploring.

*Note on external literature:* roughly half of DSM tools and books use the mirrored convention (row uses column). If a matrix elsewhere appears backwards, check its convention first.

### Applying the rule: one question, matrix and graph

Suppose you want to know which types from `CSharpCodeAnalyst.AnalyzerSdk` the `CSharpCodeAnalyst` application actually uses.

With the reading rule in mind, expand `AnalyzerSdk` and scan down column `1 CSharpCodeAnalyst` (*"What do I use?"*). In one glance you see both what is used (`IAnalyzer`, `IPublisher`, `SearchExpressionFactory`, `IExpression`, …) and what the application never touches (`FullNameSearch`, `NameSearch`, `Term`, `PascalCaseSearch`):

![](Images/public-interface.png)

In the Code Graph Explorer, answering the same question takes two steps: add both assemblies, click **"Complete relationships (deep)"** on the graph toolbar (which pulls in relationships in both directions between the two assemblies), then run **"Focus on outgoing (deep)"** on `CSharpCodeAnalyst` to remove the reverse direction and keep only what the application uses:

![](Images/public-interface-graph.png)

Both views tell the same story. The numbers differ, because the graph counts individual relationships while a DSM cell counts type-to-type dependencies. The matrix is faster for *"what touches what across the system?"*; the graph is better for *"how does A reach B through C?"*.

---

## 2. The First Look: Squinting at the Shape

Before reading individual cells, zoom out and look at the matrix as a picture. The overall shape tells you more than any single number.

**The lower-left triangle.** In this convention, tools sort consumers toward the top and foundations toward the bottom. In a cycle-free, layered system, every entry lands in the **lower-left triangle**: elements higher up use elements further down. Dependencies flow downhill like water.

In the screenshot at the top of this page, every single number sits below the diagonal. At the assembly level, the system is cycle-free. You can also see two largely separate subsystems (`CSharpCodeAnalyst.*` in rows 1–536 and `DsmSuite.*` in rows 540–826) that meet only in column 1, where the application wires the viewer in.

**The block diagonal.** The second healthy pattern: dense squares along the diagonal (lots of interaction *within* a module) surrounded by empty space (little interaction *between* modules). That is the visual definition of high cohesion and loose coupling. You see this once you expand namespaces: inside `DsmViewer.ViewModel` things may be busy, while the area between `ViewModel` and `CodeParser` stays empty.

**The starry sky.** The unhealthy counterpart: entries scattered across the whole matrix, on both sides of the diagonal, with no recognizable blocks. Every part talks to every other part. Such a system has no architecture, only code. Fine-grained analysis does not help much here; the first step is establishing basic boundaries at all.

A useful rule of thumb: **a healthy system looks boring in a DSM.** Triangle, compact blocks, lots of whitespace. Anything that catches the eye (entries above the diagonal, crosses, lonely numbers far away from the diagonal) is worth investigating.

### What the DSM does not show well: exact layer depth

Sorting guarantees that an acyclic graph fits below the diagonal, and puts consumers above their providers. It does **not** produce a unique order: two different tools will sort independent branches differently.

So use the DSM to verify **whether** layering holds (nothing above the diagonal), not to read off **which** numbered layer an assembly belongs to. For an explicit layer view, open the graph with a hierarchical layout such as ELK:

![](Images/layer-graph.png)

*Note on shading:* expanding a module draws a shaded square along the diagonal (one shade per nesting level). That shading shows module size and nesting depth, **not** coupling. Dependencies are the numbers (or dark cells when zoomed out); cycle cells are marked orange. See Appendix A for details.

---

## 3. Everyday Questions a DSM Answers

Instead of memorizing patterns in the abstract, it helps to approach a DSM with concrete questions from day-to-day work.

### 3.1 "I'm new to this codebase. Where do I start reading?"

Expand the tree (or zoom out on the full matrix) and look at row and column density. Every element leaves a fingerprint made of two values: how full its row is (fan-in) and how full its column is (fan-out). Five roles show up in almost every codebase:

* **The foundation (full row, empty column).** Many use it, it uses nothing, for example `CodeGraph` (153, 1, 47, 86, 11) and `Common.Util`. **Start reading here** to understand the core domain model.
  *Watch out for dumping grounds:* a domain core like `CodeGraph` is supposed to look like this. A `Common.Util` that grew into a bin for "didn't know where to put it" is a disguised coupling amplifier. Test: expand it. If it decomposes into unrelated sub-clusters (logging, string helpers, file I/O) used by *different* consumers, it is three modules masquerading as one.
* **The orchestrator (empty row, full column).** Uses everything, used by no one, for example `CSharpCodeAnalyst` (column 1: 14, 9, 89, 153, …). **Read this second** to see how the pieces are wired together. At the application root, this shape is expected. In the middle of domain logic, an orchestrator "service" often holds logic that belongs in the modules it calls.
* **The interface package (a few targeted cells in its row, almost empty column).** `AnalyzerSdk` fits this pattern: it is used by `CSharpCodeAnalyst` (89) and `Analyzers` (87). High numbers are healthy here because they sit exactly where the architecture intends them.
* **The god class (full row AND full column, a cross).** Used by many *and* uses many. Horizontal and vertical entries cross on the diagonal. This is a **change amplifier**: the full column gives it many reasons to change, and the full row radiates every change upward to many callers. Rarely visible at the assembly level; look for it at the class level behind names like `Manager`, `Context`, `Engine`, or `Helper`.
* **The island (empty row, empty column).** Used by nobody, uses nothing. Usually dead code, a plugin loaded via reflection (static analysis cannot see it), or an entry point the parser missed.

### 3.2 "What is this module's *real* public interface?"

`public` modifiers define what *can* be called from outside; the DSM shows what actually *is* called:

1. Expand a namespace (e.g. `CSharpCodeAnalyst.AnalyzerSdk` or `CodeParser`) to see its classes.
2. Ignore everything inside its own diagonal block. That is internal traffic.
3. Scan the rows of that module in columns **outside** the block. Every row with an entry is part of the module's **de facto interface**.

Three checks follow immediately:

* **De facto vs. intended:** if 15 of 20 classes are used from outside, the namespace boundary is mostly decoration. The smaller the share of externally touched rows, the tighter the encapsulation.
* **Concrete vs. abstract:** are callers binding to interfaces and data types (like `IAnalyzer`, `IExpression`), or reaching past them into concrete implementation classes? In the screenshot of chapter 1, external callers touch `SearchExpressionFactory` and `IExpression`, while the concrete search implementations (`FullNameSearch`, `NameSearch`, `PascalCaseSearch`) stay blank, cleanly hidden behind the factory.
* **Breadth vs. depth:** five consumers using one facade class is healthy; five consumers each reaching into a different internal class means the module is leaking from five wounds.

**Tip:** to inspect the coupling between just two modules without reading the whole tree, **right-click the cell** where they meet and choose **Show relation matrix**. The view narrows to those two subtrees. **Full matrix** on the **DSM Tools → DSM** ribbon tab brings you back.

### 3.3 "Where are the cycles, and where do I cut them?"

Cycles matter because the elements involved form **one inseparable module**, regardless of how the namespaces are drawn. None of them can be understood, tested, or extracted on its own.

*Read this at the level you are looking at.* A cycle between two namespaces means the namespaces depend on each other. The individual classes inside them need not form a cycle: class `A1` may use `B1` while `B2` uses `A2`. Expand to find out which it is.

#### The smallest cycle: the mirrored pair

If A uses B and B uses A, both cell (row A, column B) and cell (row B, column A) are filled. The two cells lie **mirror-symmetrically across the diagonal**, and C# Code Analyst paints them orange. No sort order can hide such a pair: one of the two elements has to sit on top, so one of the two cells always ends up above the diagonal.

![](Images/simple-dependency.png)

#### Longer cycles: the square

A cycle over three or more elements (`A → B → C → A`) has no mirrored pair and therefore no orange cell. In the order `A`, `B`, `C` it looks like this (● marks a dependency, column uses row):

| | A | B | C |
|---|:-:|:-:|:-:|
| **A** | ＼ | | ● |
| **B** | ● | ＼ | |
| **C** | | ● | ＼ |

Two entries run downhill, below the diagonal (`A` uses `B`, `B` uses `C`). One has to climb back up (`C` uses `A`), and it sits **above** the diagonal. That cell is your starting point.

Now draw the horizontal and the vertical line from that cell to the diagonal. **The cycle lies entirely within the square you get.** To see why, read the sorted elements as a list from top to bottom. A cell below the diagonal is a step **down** that list (an element uses one listed further down). A cell above the diagonal is a step **up**.

Take five elements and a single cell above the diagonal, "`D` uses `B`":

```
A
B  <--+
C     |   the only step up: D uses B
D  ---+
E
```

For this to be a cycle, `B` has to lead back to `D`, and apart from the one step up there are only steps down:

* `B` can reach `D` directly, or by way of `C` (`B` uses `C`, `C` uses `D`).
* `A` cannot take part. It is above `B`, and no step down leads there.
* `E` cannot take part either. Once you are at `E` you are below `D`, and no step leads back up to it.

So only `B`, `C` and `D` can be involved, and those are exactly the rows and columns the square covers. It is the **search area** for the cycle.

#### Several cells above the diagonal: merge the squares

With two steps up, a cycle can use one to get out of the other one's square. Add a second one to the example, "`E` uses `C`":

```
A
B  <--+
C  <--|--+
D  ---+  |   D uses B   (square B to D)
E  ------+   E uses C   (square C to E)
F
```

Now this cycle is possible: `D` → `B` → `E` → `C` → `D`. It goes up to `B`, down to `E`, up to `C` and down to `D` again. On the way it visits `E`, which lies outside the square `B` to `D`. So one square per cell is no longer enough. The rule is:

1. Draw the square for every cell above the diagonal.
2. If two squares share an element, merge them into a larger one.
3. Repeat until nothing merges anymore.

Here the two squares share `C` and `D` and merge into one from `B` to `E`.

A cycle cannot leave a merged square. To get out and come back, it has to cross the edge of the square once downwards and once upwards. The way up needs a cell above the diagonal, and the square of that cell reaches across the edge. It therefore shares an element with the merged square and is already part of it. In the example, `A` and `F` stay out: no step up reaches them.

#### What the square proves, and what it does not

* A cell **above** the diagonal is **guaranteed** to be on a cycle. In an acyclic graph, sorting would have pushed it below.
* A filled cell **below** the diagonal inside the square is only a **candidate** for a return path.
* An element inside the square is likewise a candidate, not a proven member. The square is a *hull*: an unrelated bystander may be sorted into the middle of it.

**C# Code Analyst** removes that last uncertainty. It keeps the members of each cycle cluster together as one contiguous block, so the merged square closes up to exactly the cluster: every element in it participates, and every filled cell inside it lies on some cycle. Keep the bystander caveat in mind when you read matrices from other tools.

#### An example, and where to cut

Look at `DsmSuite.DsmViewer.Application.Actions`, sorted as `Snapshot`, `Filtering`, `Management`, `Element`, `Relation`, `Base`:

![](Images/multiple-cycles.png)

![](Images/graph.png)

Four cells sit above the diagonal. Each gives a small square (orange frames), all four touch `Management`, so they merge into one 5×5 square (red frame) from `Snapshot` to `Relation`. `Base` stays outside: four of the others use it, but it uses none of them.

Each of the four cells also has an orange mirror cell below the diagonal. In words: `Management` and each of the other four (`Snapshot`, `Filtering`, `Element`, `Relation`) use each other.

That shape tells you how to break it. This is not a long ring, it is a **star around a mediator** (typical with callbacks). Since all four cycles pass through the same hub, they can often be broken with the same mechanism, such as an interface or an event. Invert one direction of each pair and the star collapses into a clean hierarchy.

### 3.4 "Which dependency should I clean up first?"

The number in a cell counts the type-to-type dependencies behind it (not the individual calls). It means completely different things depending on where it sits:

* **High numbers in expected places**, such as the `153` from `CSharpCodeAnalyst` to `CodeGraph` or the `74` from `DsmViewer.Application` to `DsmViewer.Model`, mark **load-bearing walls**. You do not want to remove them, but you want to know where they are before refactoring around them. A high number between two modules that are *supposed* to be independent means the opposite: they are fused, and the separation exists only on paper.
* **Low numbers in unexpected places**, a lonely `1` or `2` far away from other entries, are usually a forgotten `using`, a shortcut under deadline pressure, or a misplaced helper class. In the screenshot at the top, `CSharpCodeAnalyst` has a `1` on `DsmSuite.DsmViewer.View`. Here that single reference is intentional (embedding the viewer control, a deep module with a narrow entry point). Elsewhere, a lonely `1` is often accidental. The DSM raises the question; the code answers it.
* **Far bottom-left entries** may be layer-skipping. They are cycle-free and will never turn orange, but a top-level module may be reaching straight past intermediate layers into a low-level one. Expected for shared models or contracts; worth checking if UI code reaches directly into persistence.

A practical cleanup rule follows: **prioritize by damage divided by weight.** A cycle or layering violation with weight `2` is often an hour's work; the same violation with weight `90` is a project. Start with the `1`s and `2`s. Each one removed makes the matrix cleaner and exposes the next real issue.

### 3.5 "Is this class in the wrong namespace?"

A class that belongs to a namespace usually has something to do with its neighbours there. Look for one that does not. In this example, `PriceFormatter` lives in `Orders`, next to `OrderService` and `Order`. The lines mark the two expanded namespaces, `x` marks a dependency (column uses row):

```
                              1  2 | 3  4  5
  Reporting  1 ReportPrinter  .    |
             2 Report         x  . |
                             ------+---------
  Orders     3 OrderService        | .
             4 Order             x | x  .
             5 PriceFormatter x  x |       .
```

Check `PriceFormatter` (number 5) in two steps:

1. **Inside its own block:** start at the diagonal cell (5, 5) and stay within the `Orders` square. Look **left** along row 5 (columns 3 and 4): empty, so no neighbour uses it. Look **up** along column 5 (rows 3 and 4): empty, so it uses no neighbour.
2. **Outside its own block:** keep looking left along row 5. Columns 1 and 2 have entries, and both users live in `Reporting`.

So `PriceFormatter` has nothing to do with `Orders` and probably belongs in `Reporting`.

Treat this as a hint, not a verdict. An interface or data type that a module deliberately offers to others can look exactly the same.

### 3.6 "Can I extract this module into its own project or package?"

Before creating a new project or NuGet package, inspect the target module's block from three angles:

1. **Down its columns, outside the block:** every dependency the extracted package would have to bring along (and, transitively, theirs).
2. **Across its rows, outside the block:** every caller that will be affected, and which classes form the API surface you have to keep stable.
3. **Above the diagonal, in those rows or columns:** any cycle that currently makes a clean extraction impossible.

Look at `DsmSuite.Common.Util` in the screenshot at the top: it is used by five `DsmSuite` assemblies (`ViewModel`, `Application`, `Analyzer.Model`, `DsmViewer.Model`, `Common.Model`) plus a single `1` from `CSharpCodeAnalyst`. So `Common.Util` is de facto internal to `DsmSuite`, not a solution-wide utility. Removing that one reference would cut this tie if the two suites ever move into separate repositories.

### 3.7 "If I touch this, who trembles?"

You can trace the blast radius directly in the matrix. Suppose you plan a breaking change to `CodeGraph`:

1. Read `CodeGraph`'s row: every directly affected assembly.
2. For each of those, read *its* row in turn: the indirectly affected assemblies.
3. Repeat until nothing new appears. That is the **transitive closure**, the worst-case shockwave of a change.

In a lower-triangular system, the wave travels strictly upward and stops at the application root. Inside a cycle cluster, it reaches every member no matter which one you touch.

> **C# Code Analyst** computes the average transitive closure across all types as **Propagation Cost** in its system metrics. The absolute percentage is hard to judge on its own, but its **trend across releases** is useful: if it climbs steadily, the codebase is felting up even when individual commits look tidy.

A side note on **unit testing**: at the class level, scan for the fullest columns (highest fan-out). Those are usually the classes with the most dependencies to set up or mock, and good candidates when you want to improve testability by splitting responsibilities.

---

## 4. Quick Reference

| What you see | What it usually means | Section |
|---|---|---|
| Everything below the diagonal, compact blocks | Cleanly layered, cohesive modules | 2 |
| Scattered dots on both sides | No enforced boundaries | 2 |
| Entry above the diagonal | Cycle | 3.3 |
| Orange mirrored pair | Direct two-cycle (`A ↔ B`) | 3.3 |
| Full row, empty column | Core foundation, or a `Util` dumping ground | 3.1 |
| Cross on the diagonal | God class, change amplifier | 3.1 |
| Most rows of a module touched from outside | Perforated encapsulation | 3.2 |
| Lonely `1` or `2` far from the diagonal | Accidental shortcut, or a narrow integration point | 3.4 |
| Empty in its own block, busy in the neighbour's | Misplaced class | 3.5 |

**The three-second eye test:**

* **Good:** predictable. Someone who knows the architecture can guess where the numbers sit and be right. Dense blocks on the diagonal, whitespace between them, heavy weights concentrated on explicit contract packages.
* **Bad:** surprises everywhere. Entries above the diagonal, crosses in domain logic, `Common`/`Util` with the fullest row, and lots of stray `1`s acting as gravel in the gearbox because no single `1` ever looked worth fixing.

---

## 5. Practice on the Real Matrix

Try answering these four questions before opening the answers.

**1. In the screenshot at the top, why is it a good sign that row 1 (`CSharpCodeAnalyst`) is completely empty?**

<details>
<summary>Answer</summary>

`CSharpCodeAnalyst` is the application at the top of the dependency chain. Any entry in its row would mean a library depends back on the application, inverting the dependency direction and making that library unusable on its own.

</details>

**2. `CSharpCodeAnalyst.Analyzers` has the entries `87` (on `AnalyzerSdk`) and `86` (on `CodeGraph`) in its column, and nothing else. What does that say about the plugin design?**

<details>
<summary>Answer</summary>

The analyzers talk only to the SDK contract and the graph model, not to the host application, the parser, or the DSM viewer. That is the matrix signature of a clean plugin boundary: extensions depend on the contract and the data model, nothing else.

</details>

**3. `DsmSuite.Common.Util` is used by five `DsmSuite` assemblies plus a single `1` from `CSharpCodeAnalyst`. What does that tell you if you ever want to separate the two suites?**

<details>
<summary>Answer</summary>

`Common.Util` is de facto a `DsmSuite`-internal library. Only a single type dependency ties the `CSharpCodeAnalyst` side to it, so for this library there is just one spot to touch (right-click the cell, then **Show relation matrix**).

</details>

**4. Look at the fully expanded, zoomed-out matrix below. How do you read the overall picture, and where would you look first in a refactoring review?**

![](Images/zoomed.png)

<details>
<summary>Answer</summary>

The overall architecture is cleanly layered: almost everything lies below the diagonal, the diagonal blocks are clear, and the intentional coupling from `Analyzers` to `AnalyzerSdk` stands out as a compact rectangular band.

Two places deserve a closer look:

1. **The oversized top-left block ("Large Module"):** the top-level application, by far the largest block. Its columns reach down across the whole system (it wires everything together), while its rows are empty towards the outside. Internally it still breaks into sub-blocks, so it is worth checking whether parts belong in dedicated feature assemblies.
2. **The tiny orange markers in the lower-right blocks:** internal cycles inside `DsmSuite` assemblies, such as the `Actions` cluster from section 3.3. Zooming in there gives concrete, bounded refactoring targets.

</details>

---

## Appendix A: The Matrix View in C# Code Analyst

What is in the matrix on the **DSM** tab, what its colours mean, and how to operate it. Most of this is not labelled in the UI itself, so use it as a lookup.

### What is in the matrix

* **One row per type.** Methods, fields, and properties are not shown; their dependencies count towards the containing type. Types from outside the solution are left out.
* **Namespaces that hold nothing but a single other namespace are merged into one row**, so a row can read `CSharpCodeAnalyst.CodeGraph` instead of forcing two expands that each reveal one line. A row label is always the namespace path relative to its parent.
* **Rows and columns are sorted automatically** so dependencies fall below the diagonal, and every cycle cluster is kept as one contiguous block. Section 3.3 relies on that.

Every dependency appears **once**: read from a column at the top to a row on the left.

### Order numbers and column headers

Every row carries a number, repeated in its column header to cross-reference column and row. The numbering follows the tree as it currently stands, so **it changes whenever you expand or collapse something**. Do not use it as a permanent ID.

Column headers show the element name next to the number, which makes the header strip tall. **Compact headers** on the **DSM Tools → DSM** ribbon tab reduces them to the number alone, reclaiming vertical space when you only care about the shape.

### Diagonal blocks

Expanding an element draws a shaded square on the diagonal covering everything inside it:

> **Inside the square** = internal to that assembly or namespace.
> **Outside the square** = crosses the boundary.

Four shades of blue-grey indicate nesting depth (darker = deeper) and **repeat after four levels**: the fifth level looks like the first. On deeply nested trees, check where a block starts and ends rather than trusting the shade.

### Cell colours

| Colour | Meaning |
|---|---|
| Light neutral | No dependency, outside any expanded block |
| Blue-grey ramp (4 shades) | Inside an expanded block (darker = deeper) |
| **Warm orange** | **Mutual dependency (direct two-cycle)** |

Orange overrides block shading, so cycles stay visible inside expanded modules. Hovering or selecting a row or column darkens it into a crosshair, so you can follow a cell back to its two elements.

### Cell numbers

The number is the **dependency weight**: how many distinct type-to-type dependencies are aggregated under that pair of elements. Above `9999` it reads `>9K`; the tooltip always shows the exact count.

> **Fully expanded, every populated cell reads `1`.** One type depending on another counts once, however many method calls or field accesses lie behind it. The larger numbers on collapsed rows are sums of the cells inside.

### Zoomed out

Below roughly a third of full size, numbers are too small to read and are dropped:

| Appearance | Meaning |
|---|---|
| Light | Empty cell |
| **Near-black fill** | **Populated cell** |
| **Warm orange** | **Cycle** |

Diagonal block shading stays, so module structure and dependencies remain readable together. Hovering a cell still shows the exact names and weight.

### Coloured bars beside row headers

The bar on the right edge of each row header is **relative to the row you last clicked**:

| Colour | Meaning |
|---|---|
| Green | This row **uses** the selected element |
| Blue | This row **is used by** the selected element |
| Orange | Both (mutual dependency) |

It needs a **row** selection. Clicking a column header draws the crosshair but clears the bars.

### Controls

* **Ctrl + mouse wheel** zooms the matrix, up to 400%.
* **Wheel / Shift + wheel** scrolls vertically / horizontally from anywhere in the matrix, headers included. The scroll bars get thin when zoomed out, so the wheel is usually easier.
* **Click a row header** to select it and light up the indicator bars.
* **Click the arrow on a row header** to expand or collapse; hold **Shift** to do it recursively.
* **Hover a cell** for consumer, provider, and weight; **hover a header** for the element's full name and type.
* **Right-click a cell → Show relation matrix** narrows the view to that cell's consumer and provider subtrees.
* **DSM Tools → DSM** ribbon tab:
  * **Full matrix** restores the full matrix (undoes *Show relation matrix*) and resets the zoom to 100%.
  * **Compact headers** switches column headers between name plus number and number alone.
  * **Open DSM/DSI** and **Export DSI** load or export DsmSuite files.

The view is **read-only**: it is a projection of the parsed code, so there is nothing to edit here. Metrics are computed on the application's own tabs rather than shown beside the rows.
