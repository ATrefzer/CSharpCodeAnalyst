# How the Doxygen Importer Works

This guide explains how C# Code Analyst turns a C++ source folder into a `CodeGraph` using Doxygen. It walks through each step in order and explains the tricky edge cases along the way.

Python and Java use the exact same converter, with a few small differences noted at the end. For user-facing documentation, see [other-languages.md](../other-languages.md). For deeper C++ analysis using Clang instead of Doxygen, see the **clangd YAML importer** section in [other-languages.md](../other-languages.md).

## Contents

1. [Overview](#1-overview)
2. [Step 1: Running Doxygen](#2-step-1-running-doxygen)
3. [What Doxygen outputs](#3-what-doxygen-outputs)
4. [Step 2: Converting XML to a CodeGraph](#4-step-2-converting-xml-to-a-codegraph)
5. [Hierarchy modes: Namespaces vs. Directories](#5-hierarchy-modes-namespaces-vs-directories)
6. [What Doxygen cannot tell us](#6-what-doxygen-cannot-tell-us)
7. [Running on Linux](#7-running-on-linux)
8. [Tests](#8-tests)
9. [Where to make changes](#9-where-to-make-changes)

---

## 1. Overview

```
C++ source files
    │
    ▼
DoxygenRunner        writes a temporary Doxyfile and runs doxygen via ProcessRunner
    │
    ▼
xml/index.xml + one XML file per class, namespace, and source file
    │
    ▼
DoxygenXmlConverter  builds CodeElements and Relationships
    │
    ▼
CodeGraph
    ├── Windows app: returned as ParseResult and opened directly
    └── Linux CLI:   written as plain text, then opened on Windows via Import > Plain text
```

The code is split across four projects so the Linux CLI stays free of WPF and Roslyn:

| Project | Contents | Why it lives there |
| --- | --- | --- |
| `CSharpCodeAnalyst.Importers.Doxygen` | `DoxygenRunner`, `DoxygenXmlConverter`, `DoxygenHierarchyMode`, `DoxygenLanguage` | Plain `net10.0` (no WPF), shared with `CSharpCodeAnalyst.Linux` |
| `CSharpCodeAnalyst.Importers/Doxygen` | `DoxygenImporter` (`IImporter`), WPF dialog, and view model | Needs WPF for the import dialog |
| `CSharpCodeAnalyst.Linux` | `DoxygenExportCommand` | Console tool without WPF or Roslyn, publishable as a single file |
| `CSharpCodeAnalyst.Common` | `ProcessRunner` | Shared helper for running external tools |

In the Windows app, `DoxygenImporter.ImportAsync` shows the dialog on the UI thread, then runs `DoxygenRunner` and `DoxygenXmlConverter` inside `Task.Run` so the UI stays responsive.

Doxygen does not report code metrics (lines of code, cyclomatic complexity), so the returned `MetricStore` is empty.

---

## 2. Step 1: Running Doxygen

`DoxygenRunner.CreateDoxyfile` writes a Doxyfile into a temporary working directory. Each setting has a specific purpose:

| Option | Purpose |
| --- | --- |
| `EXTRACT_ALL = YES` | Include undocumented code. Without this, most codebases produce an almost empty graph. |
| `EXTRACT_PRIVATE = YES` | Include private members, which are essential for dependency analysis. |
| `EXTRACT_STATIC = YES` | Include file-local `static` functions in `.cpp` files. |
| `EXTRACT_ANON_NSPACES = YES` | Include members inside anonymous `namespace { ... }` blocks. |
| `REFERENCES_RELATION = YES` | **Most important setting.** Makes Doxygen emit `<references>` for each function body. All `Calls` and `Uses` edges come from this. |
| `REFERENCED_BY_RELATION = YES` | Emits the reverse `<referencedby>` entries (not read by the converter, since `<references>` already covers every edge). |
| `XML_PROGRAMLISTING = NO` | Prevents Doxygen from embedding full source listings into XML, which would waste gigabytes on large repos. |
| `GENERATE_HTML/LATEX = NO` | Only XML output is needed. |
| `FILE_PATTERNS` | For C++: `*.h *.hh *.hpp *.hxx *.c *.cc *.cpp *.cxx`. |

Python and Java also add `EXCLUDE_PATTERNS` (virtual environments and build folders). C++ has no default exclusions, so any third-party or build folder inside the selected directory is scanned too.

`ProcessRunner.RunAsync` drains stdout and stderr at the same time to prevent deadlocks when Doxygen prints many warnings, and kills the child process if the user cancels.

---

## 3. What Doxygen outputs

Doxygen writes two kinds of files into `xml/`:

- **`index.xml`** — a table of contents listing every `<compound>` (class, struct, namespace, file, etc.) with its `refid` and `kind`.
- **One XML file per compound** (for example `class_sensor.xml`, `namespaceutil.xml`, `sensor_8cpp.xml`) containing a `<compounddef>` and its members.

Simplified example of a class XML file:

```xml
<compounddef id="class_sensor" kind="class">
  <compoundname>app::Sensor</compoundname>
  <basecompoundref refid="class_device" prot="public">Device</basecompoundref>
  <basecompoundref prot="public">QObject</basecompoundref> <!-- external: no refid -->

  <sectiondef kind="public-func">
    <memberdef kind="function" id="class_sensor_1a01" virt="virtual">
      <type>double</type>
      <name>read</name>
      <param><type>const <ref refid="class_config">Config</ref> &amp;</type></param>
      <reimplements refid="class_device_1a07">read</reimplements>
      <location file="/src/app/sensor.h" line="12" column="12"/>
      <references refid="class_sensor_1a02">calibrate</references>
      <references refid="class_sensor_1a05">m_offset</references>
    </memberdef>
  </sectiondef>
  <location file="/src/app/sensor.h" line="8" column="1"/>
</compounddef>
```

How XML elements map into the graph:

| XML | Meaning | Graph element / edge |
| --- | --- | --- |
| `id` / `refid` | Doxygen's unique identifier | Used directly as `CodeElement.Id` |
| `compoundname` | Qualified `::`-separated name | Hierarchy (namespace → class → nested class) |
| `memberdef kind=…` | Function, variable, enum, signal, slot, etc. | `Method`, `Field`, `Enum`, `Event`, … |
| `basecompoundref refid` | Base class | `Inherits` (or `Implements` for interfaces) |
| `references refid` | Member referenced in body | `Calls` (for methods) or `Uses` (everything else) |
| `reimplements refid` | Overrides a virtual base method | `Overrides` (or `Implements` if base is pure virtual) |
| `type` / `param/type` with `ref` | Type in a signature | `Uses` |
| `location` | Declaration file, line, column | `SourceLocation` |

Because Doxygen's `refid` is reused directly as `CodeElement.Id`, resolving any reference is a single dictionary lookup (`_elementsById.TryGetValue`). Any `refid` that is not in the dictionary points to external code (such as `std::vector` or `QObject`) and is skipped.

---

## 4. Step 2: Converting XML to a CodeGraph

`DoxygenXmlConverter.Convert` runs in fixed passes. Each pass depends on what the previous passes created:

1. **Load compounds** — read `index.xml` and the XML files for types, namespaces, and files.
2. **Create assembly** — add one synthetic root `Assembly` element for the project.
3. **Create namespaces** *(Declared mode only)* — sorted by nesting depth so parents exist before children.
4. **Create types** — classes, structs, unions, interfaces, and Java enums, sorted by depth.
5. **Create type members** — methods, fields, enums, signals, slots, etc.
6. **Create namespace members** — free functions and variables inside namespaces.
7. **Create file members** — anything left over belongs to the global scope.
8. **Add inheritance** — process `<basecompoundref>`.
9. **Add member relationships** — process `<references>`, `<reimplements>`, and signature types.
10. **Remove empty namespaces** — clean up unused namespace nodes, deepest first.

### Important details

- **Whitespace removal (`Sanitize`):** All whitespace is stripped from names (`"operator =="` → `"operator=="`, `"Box< int >"` → `"Box<int>"`). The plain text graph format separates fields by whitespace, so spaces inside names would corrupt the file on Linux round-trips.
- **Namespace collisions (`_namespacesByCompoundId`):** Sometimes Doxygen emits two compounds that sanitize to the same namespace name (for example `"Foo"` and `"Foo "` when a macro follows the name). Both map to the same namespace element, and `_namespacesByCompoundId` remembers which element each compound ID points to.
- **Template-aware splitting (`SplitQualifiedName`):** Qualified names like `app::Box<std::string>::Iterator` are split on `::` only outside `< ... >`, so template arguments are never torn apart.
- **Member mapping:**

| Doxygen `kind` | `CodeElementType` | Notes |
| --- | --- | --- |
| `function` | `Method` | |
| `variable` | `Field` | |
| `enum` | `Enum` | |
| `property` | `Property` | |
| `event` | `Event` | |
| `signal` | `Event` | Qt `signals:` — reported natively by Doxygen; references become `Uses` |
| `slot` | `Method` | Qt `slots:` — reported natively by Doxygen; references become `Calls` |
| `typedef`, `define`, `friend`, … | *(skipped)* | |

- **Why file compounds are processed last:** Doxygen repeats namespace-scoped functions inside both the namespace XML and the file XML under the same `id`. Because `CreateMembers` skips IDs that already exist, processing namespaces before files ensures only true global-scope members land in the `global` namespace.
- **Constructors and destructors (`MemberRole`):** Doxygen marks constructors and destructors as plain functions. The converter recognizes them by naming convention (`Type::Type`, `~Type`, plus Python's `__init__` / `__del__`), stripping template arguments from class templates first (`Box<T>` → `Box`). Cohesion and dead-code analyses rely on this role.
- **Pure virtual methods (`Implements` vs. `Overrides`):** C++ has no `interface` keyword, so a pure virtual method (`= 0`) acts like an interface contract. Overriding a pure virtual method emits `Implements`; overriding a regular virtual method emits `Overrides`. This lets incoming-call tracing follow calls through base pointers down to concrete implementations.
- **Deduplication and self-edges:** Each `(SourceId, TargetId, RelationshipType)` triple is added only once, and self-edges (recursive calls) are ignored.

---

## 5. Hierarchy modes: Namespaces vs. Directories

Many C++ projects put all code into one flat namespace (or none at all) and organize the codebase using folders. `DoxygenHierarchyMode` handles both styles:

| Mode | Where namespaces come from | Example: `src/core/widgets/widget.h` in `namespace ui` |
| --- | --- | --- |
| `Declared` | Qualified names in the code | `ui` → `Widget` |
| `Directories` | Folders relative to the imported source directory | `src` → `core` → `widgets` → `Widget` |

In `Directories` mode:

- File names are not part of the hierarchy, so headers and `.cpp` files in the same folder share a namespace.
- Nested types stay under their outer type, and members stay under their type.
- Files directly inside the root folder (or outside it) go into the `global` namespace.
- `SourceLocations` stay absolute so "Open in editor" keeps working.
- Relationships are identical in both modes; only the parent tree changes.

---

## 6. What Doxygen cannot tell us

Doxygen is a documentation generator, not a compiler. It scans source files without include paths, preprocessor defines, or full type checking. As a result, it has known limits:

| C++ construct | What is missing or inaccurate |
| --- | --- |
| Types used inside function bodies (`std::make_unique<Widget>()`, `static_cast<Widget*>(x)`, local variables) | Missing — Doxygen only reports member references, not type references inside bodies. |
| Overloaded functions (`Handle(int)` vs. `Handle(Msg)`) | Matched by name rather than argument types, so the wrong overload may be linked. |
| Common function names (`init`, `reset`, `update`) | Unrelated calls may be assigned to the wrong function, creating false "hub" nodes and fake cycles. |
| Templates (`template<class T> void Notify(T* t) { t->Handle(); }`) | Calls on template parameters are not resolved. |
| Code-generating macros | Macro expansions are not evaluated. |
| Function pointers, `std::function`, Qt `connect()` wiring | Doxygen only records that a name was mentioned, not whether it was called, connected, or passed as a callback. |

If you need accurate C++ semantics inside method bodies and have a `compile_commands.json`, use the **clangd YAML importer** (`CSharpCodeAnalyst.Importers.Clangd`) instead. Doxygen remains the best choice when you want a quick overview of a C++ folder without setting up a build.

---

## 7. Running on Linux

`CSharpCodeAnalyst.Linux` (`DoxygenExportCommand`) uses the exact same `DoxygenRunner` and `DoxygenXmlConverter` classes as the Windows app and writes the graph using `CodeGraphSerializer` (plain text format). Spaces are stripped from the project name (`ToPlainTextName`) for the same reason names are sanitized everywhere else.

Because `CSharpCodeAnalyst.Linux` references neither WPF nor Roslyn, it can be published as a single self-contained, trimmed Linux binary.

---

## 8. Tests

Almost all tests run without Doxygen installed: they write small, realistic XML snippets into a temp folder and pass them to `DoxygenXmlConverter`.

| Test fixture (`tests/Tests/UnitTests/`) | Coverage |
| --- | --- |
| `Import/DoxygenXmlConverterTests` | Hierarchy, `global` namespace, sanitization, deduplication across file compounds, basic edges, unresolved reference count |
| `Import/DoxygenDirectoryHierarchyTests` | `Directories` mode: folder namespaces, nested types, `global`, absolute source paths, identical edges |
| `Import/DoxygenNamespaceCollisionTests` | Multiple namespace compounds collapsing to the same path |
| `Import/DoxygenMemberRoleTests` | Constructor/destructor detection, class templates, free functions |
| `Import/DoxygenOverrideTests` | `Overrides` vs. `Implements`, external bases, incoming call tracing across virtual calls |
| `Import/DoxygenQtSignalSlotTests` | Native Doxygen `signal` (`Event` / `Uses`) and `slot` (`Method` / `Calls`) mapping without source files |
| `Import/DoxygenJavaXmlConverterTests` | Java packages, Java enums, empty packages |
| `Import/DoxygenRunnerTests` | `[Explicit]` end-to-end test using a real `doxygen` binary |
| `Linux/LinuxDoxygenCommandTests` | Linux CLI command with prepared XML |

---

## 9. Where to make changes

| Task | File |
| --- | --- |
| Change Doxygen options or exclude patterns | `DoxygenRunner.CreateDoxyfile` |
| Map another `memberdef` kind | `DoxygenXmlConverter.MemberKindMap` |
| Change how edges are created from XML | `DoxygenXmlConverter.AddMemberRelationships` |
| Change namespace or directory hierarchy | `DoxygenXmlConverter.CreateType`, `ResolveDirectoryNamespace`, `EnsureNamespaceChain` |
| Change constructor/destructor detection | `DoxygenXmlConverter.DetermineMemberRole` |
| Change the Windows import dialog or progress reporting | `CSharpCodeAnalyst.Importers/Doxygen/DoxygenImporter.cs` |
| Change the Linux CLI command | `CSharpCodeAnalyst.Linux/DoxygenExportCommand.cs` |

---

## Appendix: Python and Java

Python and Java run through the exact same converter, with three differences:

- `DoxygenRunner` sets language-specific `FILE_PATTERNS` and `EXCLUDE_PATTERNS` (virtual environments for Python, build outputs for Java).
- Java packages and Python modules are emitted by Doxygen as `::`-separated namespace compounds and use the same namespace logic as C++.
- A Java `enum` is a compound of its own (`kind="enum"`), so `enum` is in `TypeKinds`. In C++, an enum is a member inside its enclosing scope.
