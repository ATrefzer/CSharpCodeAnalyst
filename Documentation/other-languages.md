## Other languages

### C++: clangd YAML or Doxygen?

There are two ways to import a C++ codebase:

- **Via `clangd-indexer` YAML** (recommended when you have a `compile_commands.json`): uses Clang's real compiler frontend and preprocessor. You get accurate overload resolution, exact calls, constructor `Creates` edges, virtual overrides, types used inside function bodies (such as `std::make_unique<Widget>()`), and no false "hub" nodes from name collisions.
- **Via Doxygen**: requires no build and no `compile_commands.json`. Point it at any source folder to get a quick structural overview, at the cost of heuristic, name-based resolution.

---

### C++ via clangd YAML

To import C++ with Clang's semantic accuracy, generate a YAML symbol index with **`clangd-indexer`** and open it in C# Code Analyst via **Import > Import C++ from clangd YAML ...** (or convert it on Linux first with `CSharpCodeAnalyst.Linux -clangd`).

#### Step 1: Get a `compile_commands.json`

`clangd-indexer` needs a JSON Compilation Database (`compile_commands.json`) that lists the compiler flags, include paths, and defines for each `.cpp` file.

| Build system | How to generate `compile_commands.json` |
| --- | --- |
| **CMake** (Ninja / Makefiles) | `cmake -DCMAKE_EXPORT_COMPILE_COMMANDS=ON ..` *(Note: CMake's classic Visual Studio `.vcxproj` generator ignores this flag; use Ninja instead.)* |
| **Ninja** | `ninja -t compdb > compile_commands.json` |
| **Meson** | Generated automatically in the build directory. |
| **Make / QMake / custom Linux build** | Prefix the build with [Bear](https://github.com/rizsotto/Bear): `bear -- make` |
| **Visual Studio (`.sln` / `.vcxproj`)** | Use an extension such as **Clang Power Tools** (*Export Compilation Database*). |
| **IDEs** (Qt Creator, CLion, VS Code) | Many IDEs already generate `compile_commands.json` in their build folders. |

If your repository has one `compile_commands.json` per subproject, you can either merge them beforehand:

```bash
jq -s 'add' projA/compile_commands.json projB/compile_commands.json > all_compile_commands.json
```

or index each project separately and pass multiple `.yaml` files to the importer.

#### Step 2: Install `clangd-indexer`

Standard Linux distribution packages (such as Ubuntu's `apt install clangd`) and the standard Windows LLVM installer do **not** include `clangd-indexer`. Download the standalone indexing tools archive from the **[clangd GitHub Releases](https://github.com/clangd/clangd/releases)**:

- **Linux:** `clangd_indexing_tools-linux-<version>.zip`
- **Windows:** `clangd_indexing_tools-windows-<version>.zip`

Extract the archive into a folder of your choice (for example `~/tools/clangd-tools`) and **keep the `bin/` and `lib/clang/` directories together** — `clangd-indexer` loads Clang's built-in headers (`stddef.h`, `stdarg.h`, etc.) relative to its binary. Add `bin/` to your `PATH` (or symlink `bin/clangd-indexer` into `/usr/local/bin/`).

#### Step 3: Generate the YAML index

Run `clangd-indexer` on the same machine where the project's headers and build environment exist:

```bash
clangd-indexer --executor=all-TUs --format=yaml /path/to/compile_commands.json > index.yaml
```

> **Why the YAML file can be very large:** `clangd-indexer` indexes every included header, including the C++ standard library, OS headers, and third-party libraries. A large C++ project can easily produce a 500 MB–1 GB YAML file, of which 80–95% is external code. The converter streams the file in two passes so memory usage stays low.

#### Step 4: Import into C# Code Analyst

In the Windows application, open **Home > Import > Import C++ from clangd YAML ...**:

- **clangd YAML file(s):** Select one or more `.yaml` files (separated by `;`). Shared header symbols across files are deduplicated automatically.
- **Source root prefix:** Path prefix of your own source tree (for example `/home/me/myrepo/src` or `C:\Repos\MyRepo\src`). Every symbol outside this prefix — including `/usr/include` and third-party folders inside the repo — is filtered out. Both Windows and Linux paths (as well as `file://` URIs) work regardless of which OS you import on. Required for `Directories` mode, optional for `Namespaces` mode.
- **Hierarchy:** Choose **Namespaces** (`Declared`, default) to follow C++ namespaces, or **Directories** to turn folders below the source root prefix into namespaces (same rules as Doxygen below).
- **Project name:** The root assembly element in the graph.

**Working on Linux with a large YAML file?** Instead of copying a 1 GB YAML file to Windows, shrink it on Linux with `CSharpCodeAnalyst.Linux -clangd`, which filters out external headers on the spot and writes a compact plain text graph file. See [Linux CLI](command-line-arguments.md#doxygen-import-on-linux).

#### What is mapped

| C++ / clangd construct | In the graph |
| --- | --- |
| `Class`, `Struct` / `Union`, `Enum` | `Class`, `Struct`, `Enum` |
| `InstanceMethod`, `StaticMethod`, `Function`, `ConversionFunction` | `Method` (`MemberRole.Normal`). Free functions (no enclosing class) are placed under a synthetic `free` class inside their namespace so they participate in cycle detection, DSM and system metrics |
| `Constructor`, `Destructor` | `Method` with `MemberRole.Constructor` / `MemberRole.Finalizer` |
| `Field`, `StaticProperty` (C++ `static` member), `Variable` | `Field` (namespace-level/global variables sit under the namespace's synthetic `free` class) |
| `EnumConstant` | Not added as a separate node; references lift to `Uses` on the enclosing `Enum` |
| `BaseOf` relation | `Inherits` |
| `OverriddenBy` relation | `Overrides` |
| Reference to a method | `Calls` (with call-site source location) |
| Reference to a constructor | `Calls` on the constructor + `Creates` on the constructed type (omitted for base/delegating constructor calls) |
| Reference to a type or field | `Uses` (with reference source location) |
| `TypeAlias`, `Using`, `NamespaceAlias`, `Concept` | Skipped |

#### Free functions and global variables

C++ allows free functions and variables directly inside a namespace (or in the global scope) without an enclosing class. In C# Code Analyst, cycle detection compares elements at the type level and the DSM / system metrics operate on the type graph. A method sitting directly under a namespace would skip the type level during cycle lifting (hiding cycles with classes in the same namespace) and disappear from the DSM.

The clangd importer therefore groups free functions and namespace-level/global variables under a synthetic class named **`free`** inside their namespace (for example `MyProject.flux.free.DispatchAction` or `MyProject.global.free.main`). Namespaces that contain only real types do not receive a `free` class.

#### Qt signals and slots

When the C++ source files are readable on disk at the paths recorded in the YAML (which is always the case when converting with `CSharpCodeAnalyst.Linux -clangd` on the build machine, or on Windows for a local project), the clangd importer also models Qt5/Qt6 signal/slot connections like C# events:

| Qt code | In the graph | C# equivalent |
| --- | --- | --- |
| Method under `signals:` / `Q_SIGNALS:` / `Q_SIGNAL` | **Event** element | `event` |
| `emit sig(...)` or `sig(...)` | Caller **Invokes** signal | raising an event |
| `connect(a, &A::sig, b, &B::slot)` | Slot **Handles** signal; caller **Uses** signal (`EventRegistration`) and **Uses** slot (not `Calls`) | `a.Sig += b.Slot` |
| `connect(a, &A::sig, b, &B::otherSig)` | Second signal **Handles** first signal (forwarding) | |
| `connect(a, &A::sig, this, [this]{ ... })` | Caller **Uses** signal (`EventRegistration`); calls inside the lambda stay normal edges | lambda handler |
| `connect(a, &QObject::destroyed, b, &B::slot)` | External signal has no `Handles` edge, and `slot` is marked **Uses** (no false `Calls`) | |
| `disconnect(...)` | Caller **Uses** signal (`EventUnregistration`) and **Uses** slot, no `Handles` | `-=` |

How it works: Clang already resolves `QObject::connect`, `QObject::disconnect`, and every `&Class::member` pointer to exact symbol IDs and `(line, column)` positions in the YAML. The importer reads the source files only to find `signals:` header sections and the argument boundaries of each `connect(...)` / `disconnect(...)` call — no name guessing is needed.

> **Limitations:** Old Qt4 string-based `SIGNAL(...)` / `SLOT(...)` macros expand to string literals during preprocessing and are not visible in `clangd-indexer` output. If the YAML file is converted on a machine where the source files do not exist (for example, copying a Linux YAML to Windows without running `CSharpCodeAnalyst.Linux`), Qt wiring is skipped and the importer falls back to plain clangd edges. `clangd-indexer` also does not report source metrics (lines of code, cyclomatic complexity), so the metric store stays empty.

---

### C++, Python and Java (Doxygen)

To import a directory with C++, Python or Java files, you need **[doxygen](https://www.doxygen.nl/index.html)** in your search path. We use doxygen to extract the types and dependencies. Python packages and modules as well as Java packages appear as namespaces. Directories that hold no source of your own are excluded automatically: virtual environments and caches for Python (`venv`, `.venv`, `__pycache__`, `site-packages`, `.tox`), build output for Java (`build`, `target`, `out`, `bin`, `.gradle`, `.idea`) — which also keeps generated sources such as `target/generated-sources` out of the graph.

Use the "Import C++/Python/Java project (doxygen)" menu.

![](Images/import-menu.png)

The wizard asks you for the root directory of your source code, the language, the hierarchy (see below), and a project name. The project name results in a single root node containing all code elements.

How the import works inside — the passes of the converter and why each one is needed — is explained in [doxygen-import-tutorial.md](Doxygen/doxygen-import-tutorial.md).

**Code on a Linux machine?** The same import is available as a small command line tool, `CSharpCodeAnalyst.Linux`, that needs nothing but doxygen on the target. It writes the graph to a file that you open on Windows with **Import > Plain text**. See [Linux CLI](command-line-arguments.md#doxygen-import-on-linux).

![](Images/import-wizard.png)

#### Hierarchy: namespaces or directories

C# Code Analyst normally organizes code by its namespaces and ignores the folder structure (see Limitations). For C++ that is not always what you want: plenty of projects use one flat namespace — or none at all — and express their structure through directories instead. Everything would end up in a single node, which tells you nothing.

The **Hierarchy** setting of the import wizard therefore offers two options:

* **Namespaces / packages** (default) — the scopes declared in the code: C++ namespaces, Java packages, Python packages and modules.
* **Directories** — the folders below the imported source directory become the namespaces. `src/core/widgets/widget.h` results in `core` → `widgets`, regardless of which namespace the code declares.

Details of the directory mode:

* The **file name is not** part of the hierarchy, so a header and its implementation land in the same namespace, and so do two classes that live in the same folder.
* Nested types stay below their outer type and members stay below their type — a folder never breaks a type apart.
* A file directly in the imported directory, or a file outside of it (an included header from elsewhere), goes into the artificial `global` namespace.
* Source locations remain absolute, so "Open in editor" keeps working. Only the hierarchy is relative to the imported directory.

The option works for all three languages, but Python and Java rarely need it: there the package structure already mirrors the directories.

> If the code uses namespaces *and* directories, pick one. In directory mode the declared namespaces disappear completely, so two classes of the same name from different namespaces in the same folder show up twice with the same name. They are still two distinct nodes, and their dependencies are correct.

> Doxygen's Python parser is noticeably more heuristic than the C++ mode. Hierarchy, classes, and inheritance are handled reliably; however, the call references (REFERENCES_RELATION) are more incomplete with dynamic typing—Doxygen often cannot resolve self.foo() on a duck-typed object. As a result, the graph is more likely to have too few edges than incorrect ones.

#### Java specifics

A Java package becomes a namespace, so `com.example.core` results in the nested namespaces `com` → `example` → `core`. Types, fields, methods, `extends` and `implements` are reliable. A Java `enum` is a type of its own with its constants and methods below it — unlike C#, where enum members are not code elements.

The same caveat as for Python applies to the call references: doxygen resolves a call by name, without a type checker. Calls through an interface or a type parameter (`item.area()` where `item` is a `T extends Shape`) are frequently missing, so expect too few edges rather than wrong ones. Annotations produce no dependency at all.

Only your own source is in the graph. References into the JDK or into libraries are dropped, since doxygen never saw those types.

#### Constructors and destructors

Doxygen reports a constructor as an ordinary function — its XML has no flag for it — so the importer recognizes it by the naming rule of the language: a constructor carries the name of its type (`Widget::Widget`, also for a class template, whose constructor is written without the template arguments), a C++ destructor is `~Widget`, and Python uses `__init__` and `__del__`.

This matters for the metrics rather than for the graph you see. The **type cohesion** analysis leaves constructors out before it looks for groups — a constructor usually touches most fields of its class and would merge every group into one — and the **dead code** analysis does not report a destructor, since nothing calls it from code. Both used to work only for C#; a method that is genuinely a free function named like a nearby class is unaffected, because only the class a member actually belongs to is compared.

The one inaccuracy: a Python method deliberately named like its own class is read as a constructor.

#### Virtual functions

A method that overrides a virtual method of a base class gets an **Overrides** relationship to it — or **Implements** when the base method is pure virtual (`= 0`) or belongs to a Java interface, since C++ has no interfaces and a class of pure virtual methods is how it writes one. doxygen reports this itself (`reimplements` in its XML), including across several levels of inheritance.

This matters most for following calls. A caller only ever sees the base method: a dispatcher that calls `store->OnDispatch()` refers to `Store_I::OnDispatch`, not to the dozens of implementations. The incoming-call search uses the Overrides/Implements relationships to get from an implementation to the callers of its base method; without them, every call chain through a virtual call ends at the base. Overrides of methods in external base classes (`QObject::event`, the standard library) are not in the graph, because those classes are not.

#### Qt signals and slots

Doxygen natively recognizes Qt `signals:` and `slots:` sections. Signals are imported as **Event** elements (with standard **Uses** edges when referenced) and slots as ordinary **Method** elements (with standard **Calls** edges). The converter does not parse C++ source bodies to reconstruct `emit` or `connect()` wiring.

### Dart and Flutter

Dart projects are not imported via doxygen — doxygen does not support the language at all. Instead they are analyzed with Dart's own tooling (the `analyzer` package), which gives fully resolved types, calls and constructor invocations, including into the Flutter SDK.

You need a **Dart or Flutter SDK** in your search path, and the project must already be resolved with `flutter pub get` (or `dart pub get`) — otherwise `package:` imports do not resolve and the graph stays almost empty. The import dialog tells you when that is the case.

Use the "Import Dart/Flutter project" menu and select the directory containing `pubspec.yaml`. There is nothing else to configure: assembly names come from the package names, and the hierarchy below them follows the directory layout inside the package, with the library file as the last
level. So `package:app/features/auth/login_page.dart` becomes `app` → `features` → `auth` → login_page`.

The Dart/Flutter SDK and pub packages appear as separate assemblies marked as external, so you can see that a widget derives from `StatelessWidget` without pulling all of Flutter into your view.

> The first import prepares the bundled extractor tool (a one-time `dart pub get`), which needs an internet connection and takes a few seconds. Note that calls inside closures are recorded as `Uses` rather than `Calls` — a builder callback is not executed where it is written. This matches
> how the C# parser treats lambda bodies.

### Java: source (doxygen) or bytecode (jdeps)

There are two ways to get a Java project into the tool, and they answer different questions.

**From the source code, via doxygen** (see above): the project does not have to compile, and the graph goes down to methods and fields, including calls between them. This is the way to go if you want to explore the code.

**From the compiled classes, via jdeps**: needs a built project and gives you dependencies between *types* only. What it does give you is complete for that level, because it comes from the bytecode instead of from a name-based source scan — including everything that only exists after the build (Lombok, MapStruct and other annotation processors) and everything written in another JVM language, which doxygen cannot parse at all.

Use the jdeps tool to generate a dependency file. You can import this file directly using the Import menu in the Ribbon.

```
jdeps.exe -verbose:class <bin-folder1> <bin-folder2>...  >jdeps.txt
```

> **What a jdeps import cannot show you.** Its output is a flat list of `from.Type -> to.Type` lines. It says *that* one type depends on another, never *how*: a base class looks exactly like a parameter type. An imported graph therefore contains **no inheritance** — the dependency on the base class is there, but as an ordinary `Uses` edge — and interfaces and enums are indistinguishable from classes. There are no methods, fields or calls either. Everything that builds on relationship types (inheritance views, the event and architectural analyses) stays empty; what works well is the type-level picture: DSM, cycles, partitions and the dependency metrics.
>
> If you need the structure inside your types, import the sources via doxygen. The two are complementary, not redundant: doxygen goes deep but resolves by name and misses edges, jdeps stays shallow but knows what the compiler actually emitted.

---