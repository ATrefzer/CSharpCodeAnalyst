## Other languages

### C++, Python and Java

To import a directory with C++, Python or Java files, you need **[doxygen](https://www.doxygen.nl/index.html)** in your search path. We use doxygen to extract the types and dependencies. Python packages and modules as well as Java packages appear as namespaces. Directories that hold no source of your own are excluded automatically: virtual environments and caches for Python (`venv`, `.venv`, `__pycache__`, `site-packages`, `.tox`), build output for Java (`build`, `target`, `out`, `bin`, `.gradle`, `.idea`) — which also keeps generated sources such as `target/generated-sources` out of the graph.

Use the "Import C++/Python/Java project (doxygen)" menu.

![](Images/import-menu.png)

The wizard asks you for the root directory of your source code, the language, the hierarchy (see below), and a project name. The project name results in a single root node containing all code elements.

How the import works inside — the passes of the converter and why each one is needed — is explained in [doxygen-import-tutorial.md](Doxygen/doxygen-import-tutorial.md) (German).

**Code on a Linux machine?** The same import is available as a small command line tool, `CSharpCodeAnalyst.Linux`, that needs nothing but doxygen on the target. It writes the graph to a file that you open on Windows with **Import > Plain text**. See [Doxygen import on Linux](command-line-arguments.md#doxygen-import-on-linux).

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

A Qt signal/slot connection is the C++ counterpart of a C# event, and it is modelled the same way, so tracing calls across a connection, the graph and the cycle search treat it like an event:

| Qt code | In the graph | C# equivalent |
| --- | --- | --- |
| a member under `signals:` / `Q_SIGNALS:` | an **Event** element | `event` |
| a member under `slots:` / `Q_SLOTS:` | an ordinary **Method** | handler method |
| `emit sig(…)`, `Q_EMIT sig(…)`, or a plain `sig(…)` | the emitting method **Invokes** the signal | raising the event |
| `connect(a, &A::sig, b, &B::slot)` | the slot **Handles** the signal; the connecting method **Uses** the signal (EventRegistration) and the slot | `a.Sig += b.Slot` |
| `connect(a, SIGNAL(sig()), b, SLOT(slot()))` | the same | |
| `connect(a, &A::sig, b, &B::otherSignal)` | the second signal **Handles** the first (forwarding) | |
| `connect(a, &A::sig, this, [this]{ … })` | the connecting method **Uses** the signal (EventRegistration); the calls in the lambda belong to that method | lambda as handler |
| `disconnect(…)` | the connecting method **Uses** the signal (EventUnregistration), no Handles | `-=` |

doxygen identifies the signals and slots itself (the members get kind `signal` and `slot`), and it resolves every name a function body mentions — including the names inside `SIGNAL()` / `SLOT()`. What it does not record is *how* a name is used: an `emit` and a `connect` look the same, and nothing pairs a signal with its slot. For every function body that mentions a signal, the importer therefore reads that body from the source file (the location doxygen reports) and looks for `emit` and `connect`. Only names that doxygen already resolved for that same body are accepted, so an ambiguous case — an overloaded signal named in the old string syntax, a signal of a Qt class that is not part of the graph — produces no connection rather than a guess. Comments and string literals are ignored. Without the source files (the XML imported elsewhere), signals and slots are still imported, but every reference to a signal is a plain **Uses**.

Two differences to C# events are deliberate:

- **No EventRegistration on the Handles edge.** In C# a `+=` without `-=` is a typical leak, and the **Event Registration** analyzer reports it. In Qt, a missing `disconnect` is the normal case: a connection ends when its sender or receiver is destroyed. Qt connections are therefore not reported by that analyzer.
- **A connected slot is not called.** `&Display::showValue` inside `connect` hands the slot over — the connecting method gets a **Uses**, not a **Calls**, like a C# method group.

Not visible to the importer: automatic connections by name (`on_<object>_<signal>`, `QMetaObject::connectSlotsByName`), connections made in QML (`Connections { }`), and connections set up from values only known at run time.

### Dart and Flutter

Dart projects are not imported via doxygen — doxygen does not support the language at all. Instead
they are analyzed with Dart's own tooling (the `analyzer` package), which gives fully resolved
types, calls and constructor invocations, including into the Flutter SDK.

You need a **Dart or Flutter SDK** in your search path, and the project must already be resolved
with `flutter pub get` (or `dart pub get`) — otherwise `package:` imports do not resolve and the
graph stays almost empty. The import dialog tells you when that is the case.

Use the "Import Dart/Flutter project" menu and select the directory containing `pubspec.yaml`.
There is nothing else to configure: assembly names come from the package names, and the hierarchy
below them follows the directory layout inside the package, with the library file as the last
level. So `package:app/features/auth/login_page.dart` becomes `app` → `features` → `auth` →
`login_page`.

The Dart/Flutter SDK and pub packages appear as separate assemblies marked as external, so you can
see that a widget derives from `StatelessWidget` without pulling all of Flutter into your view.

> The first import prepares the bundled extractor tool (a one-time `dart pub get`), which needs an
> internet connection and takes a few seconds. Note that calls inside closures are recorded as
> `Uses` rather than `Calls` — a builder callback is not executed where it is written. This matches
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