# Reading DSMs

[TOC]

![](Images/full.png)

## Why Use a Matrix When You Already Have a Graph?

Graph visualizations work well with a few elements but are unreadable with hundreds. Edges cross and automatic layouts rearrange existing nodes whenever the graph changes (destroying your mental map).

A Dependency Structure Matrix (DSM) trades intuitive arrows for better scalability. Each element gets its own row and column. There are no crossing lines, the same code always gives the same layout, and you can see hundreds of types in one clear picture.

The DSM and the **Code Explorer** answer different questions:

* **Use the DSM when you want to see the whole system**: spot oversized modules, leaking internals, misplaced classes, and stray dependencies.
* **Use the Code Explorer when you already have a starting point**, such as a class or a method: follow its calls, look at its inheritance tree, or find out who uses it.

All matrix screenshots are from the **DSM** tab in **C# Code Analyst** and show an earlier version of its own source code. Back then, it still included parts of the DsmSuite viewer, so you'll see assemblies named `DsmSuite.*` in the examples. **Appendix A** explains the colors and how to use the DSM.

---

## 1. Two Minutes to Read Your First Matrix

All examples here follow one convention:

> **A number in cell (row R, column C) means: C uses R.**

Here's a quick way to remember: read **from the top down, then to the left**. The column uses the row.

```
          1  2  3
1 UI      .
2 Service x  .
3 Storage    x  .
```

In this small matrix, the `.` shows the diagonal and `x` marks a dependency. `UI` (column 1) uses `Service` (row 2), and `Service` (column 2) uses `Storage` (row 3).

Two reading directions follow directly:

* **Across a row:** *"Who uses me?"* (fan-in, afferent coupling). A full row means many parts of the system rely on this element.
* **Down a column:** *"What do I use?"* (fan-out, efferent coupling). A full column means this element reaches into many other parts.

**Tip:** if you keep confusing rows and columns, just click any **row header** in C# Code Analyst. A colored bar will show up on the right edge of each related row header. **Green** means *"uses my selection"*, **blue** means *"used by my selection"*, and **orange** means *"both"*. You don't have to memorize the convention to get started.

*Note on other tools:* DsmSuite, Lattix, and IntelliJ IDEA read a cell the same way: the column uses the row. NDepend does too, but it shows every dependency twice: blue means *"column uses row"*, green means *"row uses column"*. So in NDepend, an entry above the diagonal is normal and does not mean there is a cycle.

### Applying the rule: one question, matrix and graph

Suppose you want to know which types from `CSharpCodeAnalyst.AnalyzerSdk` the `CSharpCodeAnalyst` application actually uses.

With the reading rule in mind, expand `AnalyzerSdk` and scan down column `1 CSharpCodeAnalyst` (*"What do I use?"*). In one glance you see both what is used (`IAnalyzer`, `IPublisher`, `SearchExpressionFactory`, `IExpression`, …) and what the application never touches (`FullNameSearch`, `NameSearch`, `Term`, `PascalCaseSearch`):

![](Images/public-interface.png)

To answer the same question in the Code Explorer, follow three steps: add both assemblies, click **"Complete relationships (deep)"** on the graph toolbar to pull in relationships in both directions, then run **"Focus on outgoing (deep)"** on `CSharpCodeAnalyst` to keep only what the application uses. In the screenshot below, `AnalyzerSdk` is still collapsed to its namespaces, since expanding to individual types would make the graph too crowded.

![](Images/public-interface-graph.png)

Both views show the same dependencies, but they count them differently. The graph counts each relationship, while a DSM cell counts type-to-type dependencies. For example, if class `A` calls two methods in class `B`, the graph shows 2, but the DSM shows 1. The matrix is faster for seeing *"what connects to what across the system?"* The graph is better for tracing *"how does A reach B through C?"*

**Tip:** to inspect the coupling between just two modules without reading the whole tree, **right-click the cell** where they meet and choose **Focus on this cell**. The view narrows to those two subtrees. **Full matrix** on the **DSM Tools → DSM** ribbon tab brings you back.

---

## 2. The First Look: Seeing the Big Picture

Before looking at individual cells, zoom out and view the matrix as a whole. The overall shape tells you more than any single number.

**The lower-left triangle.** With this convention, tools place consumers at the top and foundations at the bottom. In a cycle-free, layered system, every entry falls into the **lower-left triangle**: elements higher up use those further down. Dependencies flow downward, like water.

![](Images/big-picture.png)

In this screenshot, every single number sits below the diagonal (orange). At the assembly level, the system is cycle-free. You can also see two largely separate subsystems (blue): `CSharpCodeAnalyst.*`, labeled 1–536, and `DsmSuite.*`, labeled 540–826. The space where their rows and columns cross is completely empty (green) except for column 1 (violet), where the application wires the viewer in.

**The block diagonal.** To see the second healthy pattern, expand the modules. When a module is collapsed, it's just one cell on the diagonal, so you can't see what's inside. When you expand a module, it becomes a **block**: a shaded area on the diagonal that shows everything inside the module. In a healthy system, these blocks contain many entries (lots of interaction *within* a module), and the space between them is mostly empty (little interaction *between* modules). **That is the visual definition of high cohesion and loose coupling.** For example, inside `DsmViewer.ViewModel` things may be busy, while the area between `ViewModel` and `CodeParser` stays empty.

In this screenshot, only these two modules are expanded. Each dark cell is a dependency:

![](Images/block-diagonal.png)

**The starry sky.** The unhealthy version is when entries are scattered all over the matrix, on both sides of the diagonal, with no clear blocks. Every part talks to every other part. This kind of system has no real architecture, just code. Detailed analysis won't help much here. The first step is to set up some basic boundaries.

Here is a good rule of thumb: **a healthy system looks boring in a DSM.** You'll see a triangle, compact blocks, and lots of whitespace. Anything that catches the eye (entries above the diagonal, crosses, lonely numbers far away from the diagonal) is worth a closer look.

### What the DSM does not show well: exact layer depth

Sorting makes sure that an acyclic graph fits below the diagonal and puts consumers above their providers. However, it does **not** create a unique order. Different tools may sort independent branches in different ways.

So, use the DSM to check **whether** the system has clean layers (nothing above the diagonal), not to find out **which** numbered layer an assembly belongs to. Whether these are the layers you planned, you have to check yourself. For a clear layer view, open the graph with a hierarchical layout like **Layered**:

![](Images/layer-graph.png)

*Note on shading:* expanding a module draws a shaded block on the diagonal (one shade per nesting level). That shading shows module size and nesting depth, **not** coupling. Dependencies are the numbers (or dark cells when zoomed out); mutual dependencies (direct two-cycles) are marked orange. See Appendix A for details.

### What an empty cell does not tell you

An empty cell means that the code has no direct reference. It does not mean that the two elements are independent. The matrix cannot show you:

* **Connections made at runtime.** If a class is loaded with reflection, no cell shows it. If a class only knows an interface, you see the interface, but not the class that does the work behind it.
* **Shared knowledge.** One class writes a file, another one reads it. If you change the format, you have to change both, but neither uses the other.
* **External libraries.** They are not in the matrix. So you won't see if your UI code talks directly to a database library.

For shared knowledge, the Git history can help: classes that often change together may have such a hidden connection. See [Analyze a GIT repository](../README.md#analyze-a-git-repository).

---

## 3. Everyday Questions a DSM Answers

Rather than memorizing abstract patterns, it's better to approach a DSM with real questions from your daily work.

### 3.1 "I'm new to this codebase. Where do I start reading?"

Expand the tree or zoom out on the full matrix and check how full each row and column is. Each element leaves a fingerprint with two values: how full its row is (fan-in) and how full its column is (fan-out). You'll see five common roles in almost every codebase:

* **The foundation (full row, empty column).** Many use it, it uses nothing, for example `CodeGraph` (153, 1, 47, 86, 11) and `Common.Util`. **Start reading here** to understand the core domain model.
 *Watch out for dumping grounds:* A domain core like `CodeGraph` should look this way. But if `Common.Util` has turned into a bin for "didn't know where to put it," it's really a hidden coupling amplifier. To check, expand it. If it breaks into unrelated sub-clusters (like logging, string helpers, file I/O) used by *different* consumers, it's actually three modules pretending to be one.
* **The orchestrator (empty row, full column).** Uses everything but isn't used by anyone, like `CSharpCodeAnalyst` (column 1: 14, 9, 89, 153, …). **Read this second** to see how everything is connected. At the application root, this is normal. In the middle of domain logic, an orchestrator "service" often holds logic that could be in the modules it calls.
* **The interface package (a few targeted cells in its row, almost empty column).** `AnalyzerSdk` is a good example: it's used by `CSharpCodeAnalyst` (89) and `Analyzers` (87). High numbers are fine here because they're exactly where the architecture expects them.
* **The god class (full row AND full column, a cross).** Used by many and also uses many. Horizontal and vertical entries cross on the diagonal. This is a **change amplifier**: the full column means it has many reasons to change, and the full row means every change affects many callers. You rarely see this at the assembly level; look for it at the class level with names like `Manager`, `Context`, `Engine`, or `Helper`.
* **The island (empty row, empty column).** This is code that nobody uses and that doesn't use anything else in the solution. It's often dead code, a standalone data type, or a type that only interacts with external or framework libraries (which aren't shown in the matrix). In contrast, a plugin loaded with reflection usually has an empty row but a filled column: nothing in the code refers to it, but it still uses the rest of the codebase.

### 3.2 "What is this module's *real* public interface?"

`public` modifiers show what can be called from outside, but the DSM shows what is actually called.

Earlier, in chapter 1, we checked a single column to see what one consumer uses from `AnalyzerSdk`. Now, let's find out what the whole system uses. This is the module's real interface. Expand the module and look at its rows:

![](Images/module-interface.png)

1. **Ignore the block (blue).** These entries show how the module's own classes use each other.
2. **Look at the green areas** on either side of the block. These columns represent all the other modules.
3. **Every row with a number in a green area is part of the real interface.** This means someone outside the module uses this class.

Here only two modules use `AnalyzerSdk`: `CSharpCodeAnalyst` (column 1) and `CSharpCodeAnalyst.Analyzers` (column 255). Four rows have no number in the green areas. Nobody outside uses these classes, so they are internal details.

Once you know which rows are used from outside, you can check three things to see how well the module is encapsulated:

* **De facto vs. intended:** If 15 out of 20 classes are used from outside, the namespace boundary is mostly decoration. The fewer rows used from outside, the better the encapsulation. `AnalyzerSdk` is an exception: 22 of its 26 rows are used from outside, but that's expected since its main job is to be used by others (see 3.1).
* **Concrete vs. abstract:** Are callers using interfaces and data types (like `IAnalyzer`, `IExpression`), or are they reaching into concrete implementation classes? In the screenshot, both `CSharpCodeAnalyst` and `Analyzers` use `SearchExpressionFactory` and `IExpression`, while the concrete search implementations (`FullNameSearch`, `NameSearch`, `PascalCaseSearch`) stay blank. These are cleanly hidden behind the factory.
* **One entry point vs. many:** It's a good sign if five consumers all use the same facade class. If each one uses a different internal class, the module doesn't have a real boundary.

In his book *A Philosophy of Software Design*, John Ousterhout calls a module **deep** if it hides a lot of functionality behind a small, simple interface. The DSM shows you one part of this: how many types are used from outside. It does not show how complicated these types are to use, or how much functionality is behind them.

### 3.3 "Where are the cycles, and where do I cut them?"

In a cycle, every element needs all the others, directly or indirectly: `B` uses `C`, `C` uses `D`, and `D` uses `B` again. Such elements form **one inseparable module**, no matter how the namespaces are drawn. You cannot understand, test, or extract one of them on its own.

> **💡 If you are looking for cycles, do not search for them in the matrix.**
>
> You can miss some: a cycle inside a collapsed module is invisible until you expand the module. Use the cycle search instead. It finds all cycles, and you do not need the matrix for it:
>
> 1. Click **Cycles** in the ribbon.
> 2. In the **Cycle Groups** tab, right-click a cycle and choose **Show in Code Explorer**. In the graph you can simply follow the arrows.

Still, you will come across cycles while you read a matrix. This section explains what you see then.

#### How to recognize a cycle

> **An entry above the diagonal means: there is a cycle.**

If there are no cycles, sorting puts every entry below the diagonal. So if you see an entry above it, it's not just a sorting issue.

**Orange** marks the simplest cycle: two elements that use each other directly. The two orange cells mirror each other across the diagonal:

![](Images/simple-dependency.png)

A longer cycle, like `B → C → D → B`, doesn't need a pair of orange cells. In that case, nothing is orange, and the only sign is the entry above the diagonal.

#### Where to look: the square

Start with the entry above the diagonal. Draw a line to the left and another down, each until you hit the diagonal. This forms a square:

```
     1  2  3  4  5
1 A  .
2 B  x  .-----x     <- D uses B (above the diagonal)
3 C     x  .  |
4 D     +--x--.     <- the square covers B, C, D
5 E           x  .
```

**The square is your search area.** The cycle behind this entry is completely inside the square, in this case between `B`, `C`, and `D`. You can ignore everything outside, like `A` and `E`.

Don't confuse the square with a block. A **block** is a module you've expanded, while the **square** is just a mental outline you draw around a possible cycle.

If you see several entries above the diagonal and their squares overlap, treat them as one big square. Appendix B explains why this works, but you don't need to know that to use the matrix.

#### What the matrix tells you, and what it does not

It tells you:

* **That there is a cycle**, and roughly where.
* **Who is involved, if all rows in the square have the same parent**, for example collapsed assemblies or classes in one namespace. In that case, everything inside the square is part of the cycle.

It does not tell you:

* **The path of the cycle.** You would have to piece it together cell by cell.
* **Whether the classes themselves form a cycle, if they are in different namespaces.** For example, if class `A1` uses `B1`, and class `B2` uses `A2`, the namespaces `A` and `B` depend on each other, so you'll see an entry above the diagonal. But none of the four classes is actually part of a cycle. The square might also include classes that aren't involved.

The cycle search answers both questions (see the beginning of this section).

#### An example, and where to cut

Look at `DsmSuite.DsmViewer.Application.Actions`:

![](Images/cycle-squares.png)

1. **Draw one square for each entry above the diagonal.** There are four such entries: `9` and `2` in the column of `Management`, `4` and `1` in its row. So there are four squares, two big ones (blue) and two small ones (yellow).
2. **Put overlapping squares together.** Each small square lies inside a big one, and the two big ones overlap at `Management`. Together they are one big square, from `Element` to `Snapshot`.

All rows have the same parent, so these five elements make up the cycle. `Base` is outside the cycle: four of the others use it, but it doesn't use any of them.

Every orange cell lies in the row or the column of `Management`. In words: `Management` and each of the other four (`Element`, `Filtering`, `Relation`, `Snapshot`) use each other. The graph shows the same:

![](Images/graph.png)

That shape shows you how to break the cycle. It's not a long ring, but a star around a mediator (which is common with callbacks). Since everything goes through the same hub, you can often break all four pairs with the same mechanism, like an interface or an event. If you reverse one direction in each pair, the star collapses into a clean hierarchy.

#### How to resolve a cycle

You do not have to remove every cycle. Some are intentional, and some design patterns even need them. But it is a good rule to keep your namespaces free of cycles. [Why look for cycles?](why-look-for-cycles.md) explains the reasons.

Not every cycle needs the same solution. First, check if the classes themselves form a cycle or if it's just their namespaces.

If the classes form a cycle, you'll need to change the code. You can break one direction with an interface or an event, like in the example above. Sometimes there's a simpler way: if the other class only needs a small part of your class, move that part into its own class. Then both can use it, and they won't depend on each other anymore.

If only the namespaces form a cycle, the code is just in the wrong place. Often it is enough to move one class to another namespace. If only a part of the class belongs there, split the class and move only that part.

**Which direction should you cut?** Compare the two numbers of an orange pair. If one is much smaller, start there: it is less work, and it is often the direction nobody intended. If the numbers are similar, as in the example above (`12` and `9`, `4` and `4`), they do not help. Then ask which module should not know about the other.

### 3.4 "Which dependency should I clean up first?"

The number in a cell shows how many type-to-type dependencies are behind it (not individual calls). What it means depends on where the cell is:

* **High numbers in expected places**, like the `153` from `CSharpCodeAnalyst` to `CodeGraph` or the `74` from `DsmViewer.Application` to `DsmViewer.Model`, show load-bearing walls. You don't want to remove these, but you should know where they are before refactoring. If you see a high number between two modules that are supposed to be independent, it means they're actually fused together and the separation is only on paper.
* **Low numbers in unexpected places**, a lonely `1` or `2` far away from other entries, are usually a shortcut under deadline pressure or a misplaced helper class. But a `1` can also be intentional. The DSM raises the question, the code answers it.
*Don't judge a `1` by itself:* In the screenshot at the top of this document, `CSharpCodeAnalyst` has a `1` on `DsmSuite.DsmViewer.View`. At first, this looks like a narrow entry point: the application just embeds the viewer control and nothing else. But if you look further down the same column, the application also uses `ViewModel` (5), `Application` (5), `Analyzer.Model` (1), `DsmViewer.Model` (3), and `Common.Util` (1). So it's not just using the control; it's also reaching into the parts behind it. The `1` is fine, but the viewer doesn't have a real boundary (see "One entry point vs. many" in 3.2).
* **Far bottom-left entries** may be layer-skipping. They are cycle-free and will never turn orange, but a top-level module may be reaching straight past intermediate layers into a low-level one. Expected for shared models or contracts; worth checking if UI code reaches directly into persistence.

**Start with the small numbers in the wrong places.** An unwanted cycle or layering violation is a problem, even if the number is small. The number gives you an idea of how much work it takes to fix: a `2` might take an hour, while a `90` could be a whole project. Begin with the `1`s and `2`s. Each one you remove makes the matrix cleaner and helps you spot the next issue more easily.

### 3.5 "Is this class in the wrong namespace?"

A class in a namespace usually relates to its neighbors. Look for any that do not. For example, `PriceFormatter` is in `Orders`, next to `OrderService` and `Order`. The lines show the two expanded namespaces, and `x` marks a dependency (column uses row):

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

1. **Inside its own block:** start at the diagonal cell (5, 5) and stay within the `Orders` block. Look **left** along row 5 (columns 3 and 4): empty, so no neighbor uses it. Look **up** along column 5 (rows 3 and 4): empty, so it uses no neighbor. *(For a class sitting in the middle of its block, check both directions along its row and column inside the block.)*
2. **Outside its own block:** keep scanning along row 5 and column 5 outside `Orders`. Columns 1 and 2 have entries in row 5, and both users live in `Reporting`.

So `PriceFormatter` has nothing to do with `Orders` and probably belongs in `Reporting`.

Treat this as a hint, not a verdict. An interface or data type that a module deliberately offers to others can look exactly the same.

### 3.6 "Can I extract this module into its own project or package?"

Before you create a new project or NuGet package, expand the module and look at the three areas around its block. Here is `DsmSuite.DsmViewer.Model` as an example:

![](Images/extract-module.png)

1. **Below the block (green): what the module needs.** Everything with a number here has to come along, together with everything it needs itself. Here these are `Common.Model` and `Common.Util`.
2. **To the left of the block (violet): who uses the module.** These callers are affected. The rows with a number are the classes you have to keep stable, because they are the API of the new package. Here they are mostly interfaces, such as `IDsmModel` and `IDsmElement`.
3. **Above the block and to the right of it (orange): signs of a cycle.** A number here is a warning sign: the module is probably part of a cycle, and then you cannot extract it cleanly. Numbers above the diagonal *inside* the block do not matter here, such as the circled `1`, because the whole block moves together. If you find nothing, the module can still be part of a cycle. To be sure, use the cycle search (see 3.3).

### 3.7 "What is affected if I change this?"

You can trace the blast radius directly in the matrix. Suppose you plan a breaking change to `CodeGraph`:

1. Read `CodeGraph`'s row: every directly affected assembly.
2. For each of those, read *its* row in turn: the indirectly affected assemblies.
3. Repeat until nothing new appears. That is the **transitive closure**, the worst-case shockwave of a change.

In a lower-triangular system, the wave travels strictly upward and stops at the application root. Inside a cycle cluster, it reaches every member no matter which one you touch.

> **C# Code Analyst** computes the average transitive closure across all types as **Propagation Cost** in its system metrics. The absolute percentage is hard to judge on its own, but its **trend across releases** is useful: if it climbs steadily, the codebase is becoming entangled even when individual commits look tidy.

A quick note on **unit testing**: at the class level, look for the fullest columns (highest fan-out). These are usually the classes with the most dependencies to set up or mock, and are good candidates if you want to improve testability by splitting responsibilities.

---

## 4. Quick Reference

| What you see | What it usually means | Section |
|---|---|---|
| Everything below the diagonal, compact blocks | Cleanly layered, cohesive modules | 2 |
| Scattered dots on both sides | No enforced boundaries | 2 |
| Entry above the diagonal | Cycle (at this level, or between enclosing containers) | 3.3 |
| Orange mirrored pair | Direct two-cycle (`A ↔ B`) | 3.3 |
| Full row, empty column | Core foundation, or a `Util` dumping ground | 3.1 |
| Cross on the diagonal | God class, change amplifier | 3.1 |
| Most rows of a module used from outside | The module hides very little, or it is an interface package | 3.2 |
| Lonely `1` or `2` far from the diagonal | Accidental shortcut, or a narrow integration point | 3.4 |
| Empty in its own block, busy in the neighbor's | Misplaced class | 3.5 |

**The three-second eye test:**

* **Good:** predictable. Someone who knows the architecture can guess where the numbers sit and be right. Dense blocks on the diagonal, empty space between them, heavy weights concentrated on explicit contract packages.
* **Bad:** surprises everywhere. Entries above the diagonal, crosses in domain logic, `Common`/`Util` with the fullest row, and lots of stray `1`s, because no single `1` ever looked worth fixing.

---

## 5. Practice on the Real Matrix

Try to answer these four questions before looking at the answers.

**1. In the screenshot at the top of this document, why is it a good sign that row 1 (`CSharpCodeAnalyst`) is completely empty?**

<details>
<summary>Answer</summary>

`CSharpCodeAnalyst` is the application at the top of the dependency chain. Any entry in its row would mean a library depends back on the application, inverting the dependency direction and making that library unusable on its own.

</details>

**2. `CSharpCodeAnalyst.Analyzers` has the entries `87` (on `AnalyzerSdk`) and `86` (on `CodeGraph`) in its column, and nothing else. What does that say about the plugin design?**

<details>
<summary>Answer</summary>

The analyzers talk only to the SDK contract and the graph model, not to the host application, the parser, or the DSM viewer. That is the matrix signature of a clean plugin boundary: extensions depend on the contract and the data model, nothing else.

</details>

**3. `DsmSuite.Common.Util` is used by five `DsmSuite` assemblies plus a single `1` from `CSharpCodeAnalyst`. What does that tell you if you ever want to move `DsmSuite` into its own repository?**

<details>
<summary>Answer</summary>

`Common.Util` is de facto a `DsmSuite`-internal library. Only a single type dependency ties `CSharpCodeAnalyst` to it, so for this library there is just one spot to touch (right-click the cell, then **Focus on this cell**).

</details>

**4. Look at the fully expanded, zoomed-out matrix of the `CSharpCodeAnalyst` assemblies below. How do you read the overall picture, and where would you look first in a refactoring review?**

![](Images/zoomed.png)

<details>
<summary>Answer</summary>

The overall architecture is cleanly layered: almost everything lies below the diagonal, the diagonal blocks are clear, and the intentional coupling from `Analyzers` to `AnalyzerSdk` stands out as a compact rectangular band.

There are two areas that deserve a closer look:

1. **The oversized top-left block ("Large Module"):** This is the top-level application and the largest block by far. Its columns reach down across the whole system, wiring everything together, while its rows are empty toward the outside. Inside, it still breaks into sub-blocks, so it's worth checking if some parts should be in separate feature assemblies.
2. **The small orange markers inside the `CodeGraph` block (the fifth large block along the diagonal):** These show internal mutual dependencies inside an otherwise clean foundation assembly. Zooming in here gives you clear, limited refactoring targets.

</details>

---

## Appendix A: The Matrix View in C# Code Analyst

This section explains what is in the matrix on the **DSM** tab, what the colors mean, and how to use it. Most of this is not labeled in the UI, so use this as a reference.

### What is in the matrix

* **One row per type.** Methods, fields, and properties are not shown; their dependencies count toward the containing type. Types from outside the solution are left out.
* **Namespaces that hold nothing but a single other namespace are merged into one row**, so a row can read `CSharpCodeAnalyst.CodeGraph` instead of forcing two expands that each reveal one line. A row label is always the namespace path relative to its parent.
* **Rows and columns are sorted automatically within each parent** so dependencies fall below the diagonal, and the members of a cycle on that level always stand next to each other. Section 3.3 and Appendix B rely on that.
* **An expanded type has no row of its own.** If a type contains nested types, expanding it shows only those. Its own dependencies are visible again once you collapse it.

Every dependency appears **once**: read from a column at the top to a row on the left.

### Order numbers and column headers

Every row carries a number, repeated in its column header so you can match columns back to rows. Treat it as a visual lookup number for the current matrix rather than a permanent ID.

Column headers show the element name next to the number, which makes the header strip tall. **Compact headers** on the **DSM Tools → DSM** ribbon tab reduces them to the number alone, reclaiming vertical space when you only care about the shape.

### Diagonal blocks

When you expand an element, a shaded block appears along the diagonal and covers everything inside that element.

> **Inside the block** = internal to that assembly or namespace.
> **Outside the block** = crosses the boundary.

There are four shades of blue-gray to show how deep the nesting is. Darker shades mean deeper levels, and after four levels, the colors repeat, so the fifth level uses the first shade again. In deeply nested trees, look at where a block begins and ends instead of relying only on the color.

### Cell colors

| Color | Meaning |
|---|---|
| Light neutral | No dependency, outside any expanded block |
| Blue-gray ramp (4 shades) | Inside an expanded block (darker = deeper) |
| **Warm orange** | **Mutual dependency (direct two-cycle)** |

Orange overrides block shading, so cycles stay visible inside expanded modules. Hovering or selecting a row or column darkens it into a crosshair, so you can follow a cell back to its two elements.

### Cell numbers

The number in each cell shows the dependency weight, which is how many unique type-to-type dependencies exist between that pair of elements. If the number is over `9999`, it displays as `>9K`, but you can always see the exact count in the tooltip.

> **Fully expanded, every populated cell reads `1`.** One type depending on another counts once, however many method calls or field accesses lie behind it. The larger numbers on collapsed rows are sums of the cells inside.

### Zoomed out

Once you zoom out far enough that numbers are no longer readable, they are dropped and populated cells are shown as solid fills instead:

| Appearance | Meaning |
|---|---|
| Light | Empty cell |
| **Near-black fill** | **Populated cell** |
| **Warm orange** | **Mutual dependency (direct two-cycle)** |

Diagonal block shading stays, so module structure and dependencies remain readable together. Hovering a cell still shows the exact names and weight.

### Colored bars beside row headers

The bar on the right side of each row header shows how that row relates to the row you have selected:

| Color | Meaning |
|---|---|
| Green | This row **uses** the selected element |
| Blue | This row **is used by** the selected element |
| Orange | Both (mutual dependency) |

It needs a **row** selection: click a row header, or a cell, which selects its row as well. Clicking a column header draws the crosshair but clears the bars.

### Search

The search box above the matrix (**Ctrl + F**) helps you find elements. It only highlights them and never hides anything:

| Appearance | Meaning |
|---|---|
| **Yellow header** | The element matches |
| Yellow number beside a row, yellow edge below a column header | So many matches are hidden inside this collapsed element |

* **Enter** goes to the next match, **Shift + Enter** to the previous one. The matrix expands whatever hides the match, selects its row, and scrolls there. After the last match it starts again.
* **Esc** clears the search and removes the marks. The selection and the expanded elements stay.
* The search looks at the **name** of an element, not at its path. Otherwise every type inside a matching assembly would match as well.
* The syntax is the same as in the other search boxes: a space means *and*, `|` means *or*, a leading `-` excludes, `type:interface` finds a kind of element, and capitals find the parts of a name (`MVM` finds `MainViewModel`).
* While the matrix is narrowed with *Focus on this cell*, only the visible part is searched. The number of matches then says *in focus*.

### Controls

* **Ctrl + mouse wheel** zooms the matrix, up to 400%. The headers grow as well, but never take more than half of the view.
* **Wheel / Shift + wheel** scrolls vertically / horizontally from anywhere in the matrix, headers included. The matrix always starts with a complete row and column.
* **Click a row header** to select it and light up the indicator bars.
* **Click the arrow on a row header** to expand or collapse; hold **Shift** to do it recursively.
* **Hover a cell** for consumer, provider, and weight; **hover a header** for the element's full name and type.
* **Right-click a cell → Focus on this cell** narrows the view to that cell's consumer and provider subtrees.
* **Ctrl + F** searches for elements, see above.
* **DSM Tools → DSM** ribbon tab:
  * **Full matrix** restores the full matrix (undoes *Focus on this cell*) and resets the zoom to 100%.
  * **Compact headers** switches column headers between name plus number and number alone.
  * **Open DSI** and **Export DSI** load or save a matrix as a `.dsi` file, the exchange format of [DsmSuite](https://github.com/ernstaii/dsmsuite.sourcecode).

This view is read-only because it just shows a projection of the parsed code. You can't edit anything here. Metrics are calculated in the application's own tabs, not next to the rows.

---

## Appendix B: Why the Square Contains the Cycle

Section 3.3 uses the square as a search area. This appendix explains why that approach works, but you don't need to understand it to use the matrix.

### One entry above the diagonal

Take five classes. Each one uses the next: `A → B → C → D → E`. In addition, `D` uses `B`. Write them as a list, in the same order as the rows of the matrix:

```
A
|
v
B <-----+
|       |
v       |
C       |  D uses B: the only way up
|       |
v       |
D ------+
|
v
E
```

Every arrow is a dependency. Most arrows go **down**. Only one goes **up**.

A cycle is a round trip: you start at a class, follow the arrows, and come back to the same class. Which classes can be part of a round trip?

* **`A`: no.** You can leave `A`, but you never come back. The only way up ends at `B`.
* **`E`: no.** No arrow leads up from `E`. The only way up starts at `D`.
* **`B`, `C`, `D`: yes.** Go down from `B` to `C` and `D`, then back up to `B`.

So the cycle lies between the two ends of the way up: `B` and `D`.

Here is the same example as a matrix:

```
     1  2  3  4  5
1 A  .
2 B  x  .-----x     <- D uses B (the only way up)
3 C     x  .  |
4 D     +--x--.     <- the square covers B, C, D
5 E           x  .
```

* An entry **below** the diagonal is an arrow that goes down: a **step down**.
* An entry **above** the diagonal is an arrow that goes up: a **step up**.

The square covers exactly the rows from `B` to `D`. That is why the cycle must be inside it.

### Several entries above the diagonal

With two steps up, a cycle can leave the first square and come back through the second one. Extend the example with `F`, let `B` also use `E`, and let `E` use `C`. The other entries below the diagonal are left out here:

```
     1  2  3  4  5  6
1 A  .
2 B     .-----x        <- D uses B  (square B..D)
3 C     |  .--+--x     <- E uses C  (square C..E)
4 D     +--|--.  |
5 E     x  +-----.     <- B uses E  (step down)
6 F                 .
```

Now there is the cycle `D → B → E → C → D`: up to `B`, down to `E`, up to `C`, down to `D`. It visits `E`, which lies outside the square from `B` to `D`. One square is no longer enough, so the rule is:

1. Draw the square for every entry above the diagonal.
2. If two squares share an element, merge them into one larger square.
3. Repeat until no squares overlap.

Here both squares share `C` and `D`. They merge into one square from `B` to `E`. `A` and `F` stay outside.

No cycle can leave a merged square. To leave it and come back, the cycle needs a step up that crosses its border. The square of that step would overlap the merged square, so it would already be part of it.

### Who is really part of the cycle?

That depends on whether the rows have the same parent:

* **Same parent**, for example collapsed assemblies or the classes of one namespace: C# Code Analyst puts the members of a cycle next to each other when it sorts. The merged square is therefore exact. Every element in it is part of the cycle, and so is every filled cell.
* **Different parents**, for example classes from two expanded namespaces: sorting never moves a class out of its namespace. An entry above the diagonal then only proves a cycle between the namespaces, and the square can contain classes that are not involved.

Other tools may sort differently. There, an entry above the diagonal can simply be the result of the sorting, and the square can contain elements that are not involved.
