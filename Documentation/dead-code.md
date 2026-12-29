# Dead Code

Finds code that nothing in your solution references anymore.

Run it from **Analyzers → Dead Code**.

## Reading the results

You get a sortable table:

| Column | What it tells you |
|---|---|
| **Element** | The unreferenced class, method, property, etc. |
| **Kind** | Class, Interface, Method, Field, Property... |
| **Access** | Public, private, internal, etc. |
| **Confidence** | How much you can trust the finding (see below) |
| **Notes** | Anything worth knowing (see below) |

- **One class, one row.** If a whole class is dead, you get a single row for the class, not one per method. If only some of its methods are dead, you get rows for just those methods.
- **Getters and setters count separately.** If a property is read but never written, you get a row for its setter, e.g. `Customer.Name.set_Name` with the kind `PropertyAccessor`.

**Tips:**
- Right-click a row for *Jump to code* or *Show in Code Explorer* to inspect a finding before acting on it.
- Use the filter box to cut down noise on large codebases, e.g. `-Strings. -Tests` excludes anything matching those terms.

### Confidence levels

| Confidence | Meaning |
|---|---|
| 🟢 **High** | The element, or a class around it, is private or internal, so no code outside your solution can call it. Only reflection or dependency injection could still use it. |
| 🟠 **Medium** | Everything else, mostly public and protected code. Probably dead, but a caller outside the analyzed solution could exist. Public properties and code used only by tests never get more than Medium. |
| 🔴 **Low** | A note says that something the analysis cannot see may use the element. Check before deleting. |

### What the notes mean

Some notes raise a doubt and set the confidence to Low. The others only explain the finding.

| Note | Sets Low? | Meaning |
|---|---|---|
| `Entry point` | Yes | This is `Main` or a top-level statement. The runtime calls it. |
| `Attributes: ...` | Yes | The element or one of its members has attributes, so a framework may call it. For a single getter or setter, the attributes of its property count as well. Attributes that only address the compiler, debugger or code analysis, such as `[Obsolete]` or `[DebuggerDisplay]`, do not cause this note. |
| `Implements external contract: ...` | Yes | This implements or overrides something from outside your codebase (like `IDisposable.Dispose` or `object.ToString`), directly or through a base class of yours. The framework is the real caller, so it is almost certainly still needed. |
| `Implemented but never called: ...` | No | An interface or base class member that is implemented or overridden, but nothing calls it. The note lists the implementations. |
| `Implements unused contract: ...` | No | This implements an interface or base class member that is itself dead. Both can likely go together. |
| `Used only by tests: ...` | No | Only the listed tests use this, no production code does. Whether to keep it is your call. |
| `Generated code` | No | A tool wrote this, not a person. Deleting it is pointless, because the next build creates it again. |

## Limits of the analysis

### Looks dead, but may be in use

- **Reflection and dependency injection.** A class that is only found at runtime looks dead, for example with assembly scanning. If you register a class by name, as in `AddScoped<IMail, Mail>()`, the class counts as used, but its constructor is still reported.
- **XAML bindings.** `{Binding}` and `{StaticResource}` are not seen. Element tags, `{x:Static}`, `{x:Type}` and event handlers are.
- **Public properties.** Serializers and bindings read them by reflection. This is why they never reach High, not even in an internal class. A `private set` is out of reach for both and can still be High.
- **Serialized types.** If a type carries a serialization attribute (`[DataContract]`, `[Serializable]`, `[JsonObject]`, ...), its public properties and constructors are not reported. A plain class without such an attribute, the normal case with `System.Text.Json`, is not recognized, so its properties can show up. Use the filter box to hide such types.
- **Callers in other solutions.** If you build a library, its public API looks dead here even if other solutions use it.

### Is dead, but is not reported

- **Circular dead code.** Two classes that only reference each other keep each other alive.
- **Code used only by dead code.** It shows up after you delete its caller and run the analysis again.
- **Test classes.** A test runner calls them, so they and everything inside them are never reported. This includes classes that inherit from a test class. Helper classes outside of test classes are reported like any other code.

## Before you delete

1. Start with High findings that have no note, and keep reflection and dependency injection in mind.
2. For all other findings, check the notes and the callers the analysis cannot see.
3. Use *Jump to code* to confirm you are looking at the right element. Overloads such as `Foo(int)` and `Foo(string)` show up with the same name.
4. Run the analysis again after each round. Deleting code can reveal more dead code.
