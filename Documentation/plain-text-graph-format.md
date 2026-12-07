# The Plain Text Graph Format

C# Code Analyst can export and import a graph as a simple, human-readable text file (**File → Export → Plain text** / **File → Import → Import plain text**). You can paste an exported subgraph straight into an LLM for structural analysis, or write and generate your own files from scratch.

Because almost every field is optional and element types like Other or relationships like Uses are completely generic, the format is not limited to C# or even software development. You can model any hierarchical or directed dependency graph — such as business processes or organizational dependencies. Load it into the app for cycle detection, DSM, metrics, or rule checks.

## Non-code example

For domains outside software development, `Other` and `Uses` work well as generic building blocks:

```text
# Process dependencies across teams
Other Operations
Other Billing      parent=Operations
Other Fulfillment  parent=Operations
Other Invoicing    parent=Billing
Other Shipping     parent=Fulfillment

Invoicing Uses Shipping
Shipping Uses Invoicing
```
Loading this file lets you visualize the structure, detect the circular dependency between Invoicing and Shipping.

## Element lines

```text
ElementType Id [name=Name] [full=FullName] [parent=ParentId] [external] [attr=A,B]
[loc=File:Line,Column]
```

| Field      | Meaning                                                                                        |
| ---------- | ---------------------------------------------------------------------------------------------- |
| ElementType| One of the types below (case-insensitive). Required.                                           |
| Id         | Unique identifier of the element, referenced by `parent=` and by relationship lines. Required. |
| name=      | Display name. Defaults to the Id.                                                              |
| full=      | Fully qualified name (used in tooltips, search, architectural rules). Defaults to the name.    |
| parent=    | Id of the containing element. Omit for roots (typically the assembly).                         |
| external   | Marks code outside the solution (framework, packages).                                         |
| attr=      | Comma-separated element attributes (e.g. `static`). Rarely needed.                             |
| loc=       | Optional source locations, one per line *directly below* the element: `File:Line,Column`.      |

Element types: `Assembly`, `Namespace`, `Class`, `Interface`, `Struct`, `Record`, `Enum`,
`Method`, `Property`, `PropertyAccessor`, `Field`, `Event`, `Delegate`, `Other`.

## Relationship lines

```text
SourceId RelationshipType TargetId [Attr1,Attr2]
[loc=File:Line,Column]
```

Relationship types: `Calls`, `Creates`, `Uses`, `Inherits`, `Implements`, `Overrides`, `Invokes` (event invocation), `Handles` (event handler registration), `UsesAttribute`.
(`Containment` and `Bundled` exist internally — do not use them in hand-written files; the hierarchy is expressed with `parent=`, not with relationships.)

The optional attributes are flags such as `IsStaticCall`, `IsThisCall`, `IsInstanceCall`, `IsBaseCall`, `IsExtensionMethodCall`, `IsMethodGroup`, `EventRegistration`,
`EventUnregistration`. For custom or hand-written graphs you can ignore them.

## Rules and pitfalls

- **No spaces inside values.** Lines are split at whitespace, so Ids, names, full names and attribute lists must not contain spaces. `name=My Class` will not do what you want.
- **Elements first, then relationships.** A relationship line is only recognized when both of its endpoints are already defined. `parent=` may point forward, but keep the simple order
  anyway: all elements, then all relationships (this is also what the exporter writes).
- Keywords are case-insensitive (`class a` works), but the Ids are case-sensitive.
- Ids are free-form strings. Dots are fine (`core.A.Help`) and make files easier to read, but they carry no meaning — the hierarchy comes from `parent=` only. Avoid Ids that equal an
  element type name (like an element with Id `Class`); the line auto-detection could then misread a later line.
- One quirk to be aware of: an element referencing a `parent=` that does not exist loads without a parent (it becomes a root) — there is no error for a typo in a parent Id.

## Tip

To see a full-featured example, load any solution, put something on the canvas, and use **File → Export → Plain text**. The export is a faithful round trip of the canvas — including
locations and attributes — and shows every field in context.
