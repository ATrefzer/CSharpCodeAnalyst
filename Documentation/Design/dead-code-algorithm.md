# Dead-Code-Analyse

Dieses Tutorial erklärt Schritt für Schritt, wie die Dead-Code-Analyse in `DeadCodeAnalysis.cs` arbeitet – von der Grundidee über Polymorphie, Tests und Sonderfälle bis zur Confidence-Bewertung.

> **Die Kernidee in einem Satz:**
> Ein Element ist tot, wenn **keine Beziehung aus dem Produktivcode von außen in seinen Teilbaum hineinführt**.

Alles andere im Algorithmus sind gezielte Antworten auf die Frage: *Wo würde diese einfache Regel in echtem C#-Code falsche Ergebnisse liefern?*

---

## 1. Das große Bild: Ablauf auf einen Blick

Die Analyse (`DeadCodeAnalysis.Calculate(graph, externalContracts)`) bekommt zwei Eingaben:

1. **`CodeGraph`** – alle Code-Elemente als Baum (Assembly → Namespace → Typ → Member → Property-Accessor) plus alle gerichteten Beziehungen (`Calls`, `Uses`, `Creates`, `Implements`, `Overrides`, …).
2. **`ExternalContractStore`** *(optional, vom Roslyn-Parser gefüllt)* – zwei Fakten, die im Graph allein unsichtbar wären:
   - Welche Member einen **externen Contract** implementieren/überschreiben (z. B. `IDisposable.Dispose`, `object.ToString`, `ICommand.Execute`).
   - Welche **geerbten Member** das Interface einer abgeleiteten Klasse erfüllen, ohne dass ihre eigene Klasse es kennt (`InheritedImplementations`, siehe Abschnitt 3).

Daraus läuft eine feste, **einstufige** Pipeline ab:

```mermaid
flowchart TD
    G["CodeGraph + ExternalContractStore"] --> S1["1. Kanten sortieren (CollectEdges)\nVerweise vs. Polymorphie vs. verworfen"]
    S1 --> S2["2. Kontext ermitteln\nTest-Typen (FindTestTypes)\nSerializer-Typen (FindSerializableTypes)"]
    S2 --> S3["3. Zweimal markieren (ComputeReferenced)\nFarbe A: All (alle Kanten)\nFarbe B: FromProduction (ohne Testcode)\ninkl. Polymorphie-Propagation"]
    S3 --> S4["4. Filtern & Roll-up (Report)\nKandidaten -> Serializer-Ausnahme -> oberster toter Knoten"]
    S4 --> S5["5. Bewerten (CreateFinding + RateConfidence)\nNotizen (DeadCodeHint) + Confidence (High / Medium / Low)"]
```

---

## 2. Die Kernregel: „Von außen in den Teilbaum“

### Welche Kanten zählen überhaupt? (`CollectEdges`)

Bevor irgendetwas markiert wird, landet jede Beziehung im Graphen in genau einem von drei Töpfen:

| Beziehung | Topf | Warum |
|---|---|---|
| `Calls`, `Uses`, `Creates`, `Invokes`, `UsesAttribute`, `Inherits` | **Verweis** | Echte Benutzung |
| `Implements` / `Overrides`, **ausgehend von einem Member** | **Polymorphie** | Wird umgedreht (siehe Abschnitt 3) |
| `Containment`, `Bundled`, `Handles` | **Verworfen** | Keine Benutzung |

**Zwei wichtige Details dabei:**
- **Warum `Handles` verworfen wird:** `Handles` zeigt vom Event-Handler zum Event. Die eigentliche Registrierung `button.Click += OnClick` erzeugt zusätzlich eine normale `Uses`-Kante zum Handler – genau die hält den Handler am Leben.
- **Warum bei Polymorphie die Quelle entscheidet:** `class Service : IService` erzeugt eine `Implements`-Kante **vom Typ** `Service` zum Interface `IService`. Das ist eine normale Erwähnung von `IService` im Code (also ein **Verweis**). Nur wenn ein **Member** implementiert oder überschreibt (`Service.Run → IService.Run`), ist es Polymorphie.

---

### Wie „lebt“ berechnet wird (`MarkReferenced`)

Das Ergebnis dieses Schritts ist ein einziges `HashSet<string>` namens **`referenced`** – die Menge aller Element-IDs, die mindestens einmal **von außen benutzt** wurden. Am Ende lautet die Frage *„Lebt dieses Element?“* schlicht: **Steht seine ID in `referenced`?**

Jedes Code-Element hängt im `CodeGraph` über `.Parent` in verschachtelten **Containern**:

```text
Assembly (MyApp.dll)
 └── Namespace (MyApp)
      ├── Klasse Program
      │    └── Methode Main()
      ├── Klasse Billing
      │    └── Methode Calculate()
      └── Klasse DeadHelper
           ├── Methode Foo()
           └── Methode Bar()
```

Schau dir zwei Aufrufe im selben Namespace `MyApp` an:

```mermaid
flowchart LR
    subgraph NS["Namespace MyApp"]
        subgraph Prog["class Program"]
            Main["Main()"]
        end
        subgraph Bill["class Billing"]
            Calc["Calculate()"]
        end
        subgraph Dead["class DeadHelper"]
            Foo["Foo()"]
            Bar["Bar()"]
        end
    end

    Main -- "Calls (von aussen in Billing!)" --> Calc
    Foo -- "Calls (bleibt innerhalb DeadHelper)" --> Bar
```

Wenn eine Verweiskante von einer **Quelle** zu einem **Ziel** zeigt, will der Algorithmus genau die Container markieren, in die diese Kante **von außen** eintritt. Das rechnet `MarkReferenced` in zwei einfachen Schritten über `.Parent` aus:

1. **Alle Container der Quelle sammeln (`sourceChain`):**
   Man läuft von der Quelle über `.Parent` bis zur Assembly nach oben. Das sind alle Container, in denen die Quelle liegt:
   - Bei `Program.Main()`: `{ Main, Program, MyApp, MyApp.dll }`
   - Bei `DeadHelper.Foo()`: `{ Foo, DeadHelper, MyApp, MyApp.dll }`

2. **Vom Ziel über `.Parent` nach oben laufen und markieren – bis man einen gemeinsamen Container trifft:**
   Auf jeder Stufe prüft der Code schlicht: **`sourceChain.Contains(current.Id)`** *(also: liegt dieser Container schon in `sourceChain` – d. h. sitzt die Quelle auch schon darin?)*.
   - **Nein** → der Aufruf kam von außen herein → `referenced.Add(current.Id)` und weiter zu `current.Parent`.
   - **Ja** → gemeinsamer Container erreicht → **Stopp!**

```text
Beispiel 1: Program.Main() -> Billing.Calculate()
  Schritt 1 (Quelle):  sourceChain = { Main, Program, MyApp, MyApp.dll }

  Schritt 2 (vom Ziel nach oben):
    Calculate  -> in sourceChain?  Nein -> referenced.Add(Calculate) ✅
    Billing    -> in sourceChain?  Nein -> referenced.Add(Billing)   ✅
    MyApp      -> in sourceChain?  JA!  -> STOPP!                    ❌

Beispiel 2: DeadHelper.Foo() -> DeadHelper.Bar()
  Schritt 1 (Quelle):  sourceChain = { Foo, DeadHelper, MyApp, MyApp.dll }

  Schritt 2 (vom Ziel nach oben):
    Bar        -> in sourceChain?  Nein -> referenced.Add(Bar)       ✅
    DeadHelper -> in sourceChain?  JA!  -> STOPP!                    ❌
```

**Was genau dabei herauskommt:**
- **`Billing` steht in `referenced`** → die Klasse lebt, obwohl nur `Billing.Calculate()` aufgerufen wurde und niemand `Billing` direkt als Typ genannt hat.
- **`DeadHelper` steht *nicht* in `referenced`** → die Klasse ist tot! Dass `DeadHelper.Bar` trotzdem in `referenced` steht, stört nicht: Beim Roll-up (Abschnitt 5) gewinnt immer der äußerste tote Container (`DeadHelper`), und alles darin verschwindet mit ihm.
- **Warum stört es nicht, dass `MyApp` ❌ bekommt?** `MyApp` ist ein Namespace – Namespaces und Assemblies werden in Filter 1 (`IsCandidate`) ohnehin nie als Dead Code gemeldet. Aber derselbe Stopp am gemeinsamen Container ist entscheidend, sobald der gemeinsame Container eine **äußere Klasse** ist (z. B. `Outer.A` ruft `Outer.B` auf): Weil der Aufstieg an `Outer` stoppt, hält sich eine unbenutzte Klasse mit verschachtelten Hilfsklassen nicht selbst am Leben.

**Merksatz:**
- **Eine Klasse lebt**, sobald irgendeines ihrer Member von außen benutzt wird.
- **Eine Klasse kann sich nicht selbst am Leben halten** – Aufrufe zwischen Geschwister-Methoden (oder verschachtelten Klassen) treffen auf die eigene Klasse als gemeinsamen Container, und der Aufstieg stoppt sofort.

---

## 3. Polymorphie: Warum `Implements`/`Overrides` umgedreht wird

### Das Problem

In C# zeigt eine `Implements`- oder `Overrides`-Kante immer von der Implementierung **zum Contract**:

```mermaid
flowchart LR
    Impl["ServiceA.Run"] -- "Implements" --> Contract["IService.Run"]
```

Würde man diese Kante wie einen normalen Verweis behandeln, wäre **beides** falsch:
1. `IService.Run` sähe *immer* lebendig aus (weil `ServiceA.Run` darauf zeigt), selbst wenn niemand jemals `Run()` aufruft.
2. `ServiceA.Run` sähe *immer* tot aus (weil niemand direkt auf `ServiceA.Run` zeigt, sondern alle über `IService.Run` gehen).

### Die Lösung: Lebendigkeit in Gegenrichtung schieben

Deshalb ignoriert die Analyse `Implements`/`Overrides` als Verweis und dreht die Logik um:

> **Ein Aufruf von `IService.Run` zählt als Aufruf jeder Implementierung von `IService.Run` – vom selben Aufrufer aus.**

Technisch baut `ImplementationClosure` die **transitive** Hülle nach unten (weil ein `override` selbst wieder überschrieben werden kann). Betritt eine Verweiskante in `MarkReferenced` ein Contract-Member, wird dieselbe Regel mit derselben `sourceChain` auf jede Implementierung darunter angewendet.

### Ein konkretes Beispiel in drei Varianten

Gegeben sei immer derselbe Code – nur der Aufrufer wechselt:

```csharp
public interface IService { void Run(); }

public class ServiceA : IService { public void Run() { } }
public class ServiceB : IService { public void Run() { } }

public class Factory                  // hält ServiceA und ServiceB als Klassen am Leben,
{                                     // ruft Run() aber nie auf
    public object MakeA() => new ServiceA();
    public object MakeB() => new ServiceB();
}
```

**Variante 1 – niemand ruft `Run()`:**

| Gemeldetes Element | Notiz |
|---|---|
| `IService.Run` | `Implemented but never called: ServiceA.Run, ServiceB.Run` |
| `ServiceA.Run` | `Implements unused contract: IService.Run` |
| `ServiceB.Run` | `Implements unused contract: IService.Run` |

Der Contract stirbt gemeinsam mit seinen Implementierungen – genau das will man sehen.

**Variante 2 – jemand ruft direkt `b.Run()` auf `ServiceB`:**

```csharp
public class Caller { public void Go(ServiceB b) => b.Run(); }
```

| Gemeldetes Element | Notiz |
|---|---|
| `IService.Run` | `Implemented but never called: ServiceA.Run, ServiceB.Run` |
| `ServiceA.Run` | `Implements unused contract: IService.Run` |

`ServiceB.Run` hat eine direkte eingehende Kante und verschwindet. `IService.Run` bleibt gemeldet (niemand ruft *über das Interface*) und listet weiterhin **beide** Implementierungen – die Liste sagt *„wer mich implementiert“*, nicht *„wer mit mir stirbt“*.

**Variante 3 – jemand ruft `s.Run()` über das Interface `IService`:**

```csharp
public class Caller { public void Go(IService s) => s.Run(); }
```

Ergebnis: **(nichts gemeldet)**. Die Propagation von `IService.Run` macht automatisch `ServiceA.Run` und `ServiceB.Run` lebendig.

---

### Der Decorator-Trick: Warum die Quelle erhalten bleibt

Warum propagiert `MarkReferenced` die **ursprüngliche Quelle** mit, statt Implementierungen einfach pauschal als „referenziert“ zu markieren? Schau dir einen unbenutzten Decorator an:

```csharp
public interface IRepo { void Save(); }

class LoggingRepo : IRepo
{
    private readonly IRepo _inner;
    public void Save() => _inner.Save();   // ruft IRepo.Save auf!
}

class SqlRepo : IRepo
{
    public void Save() { }
}
```

Niemand außerhalb benutzt `IRepo`, `LoggingRepo` oder `SqlRepo`. Was passiert an der Kante `LoggingRepo.Save → IRepo.Save`?

1. Die Kante betritt `IRepo.Save` von außen (`LoggingRepo.Save` liegt nicht in `IRepo`).
2. `IRepo.Save` propagiert mit **derselben Quelle** (`LoggingRepo.Save`) zu beiden Implementierungen:
   - Nach `SqlRepo.Save`: `LoggingRepo.Save` liegt außerhalb von `SqlRepo` → `SqlRepo.Save` und `SqlRepo` werden markiert.
   - Nach `LoggingRepo.Save`: `LoggingRepo.Save` **ist** die Quelle selbst → der Aufstieg stoppt sofort! `LoggingRepo` bleibt unmarkiert und wird als tot gemeldet.

In einer früheren Version wurden Implementierungen pauschal „von außen“ markiert – dadurch hielt sich jede unbenutzte Decorator- oder Composite-Familie selbst am Leben und war für die Analyse komplett unsichtbar.

*(Nebeneffekt: Weil `IRepo.Save` in diesem Fall durch `LoggingRepo.Save` selbst als referenziert gilt, fehlt bei `LoggingRepo.Save` die Notiz `Implements unused contract` – es sieht für die Analyse genau wie eine rekursive Methode aus.)*

---

### Externe Contracts (`IDisposable.Dispose`, `object.ToString`, …)

Zeigt `Implements`/`Overrides` auf etwas **außerhalb** des analysierten Codes (z. B. ein Framework-Interface oder eine Basisklasse aus einer NuGet-Bibliothek – oder der Parser-Fallback auf den Basistyp bei generischen Basismethoden):

- Wir können den Aufrufer nicht sehen (das Framework ruft es auf).
- Das Element wird **nicht** stillschweigend als lebendig versteckt, sondern gemeldet mit:
  - Notiz: `Implements external contract: IDisposable.Dispose`
  - Confidence: **Low**
- **Auch für Overrides weiter unten (`SpreadExternalContracts`):** Bei `abstract class CommandBase : ICommand` mit `abstract void Execute(…)` ruft das Framework zwar `ICommand.Execute` auf, ausgeführt wird aber der Override in der abgeleiteten Klasse. Der zeigt nur auf `CommandBase.Execute`. Der externe Contract wird deshalb über dieselbe `ImplementationClosure` nach unten weitergereicht.
- **Nur am Member, nie an der Klasse:** Wenn eine ganze Klasse nirgends benutzt wird, nützt es ihr nichts, dass sie `IDisposable` implementiert – die Klasse bleibt ein normaler toter Fund ohne diese Notiz.

---

### Geerbte Member, die ein fremdes Interface erfüllen

```csharp
interface IRun { void Run(); }
class Base { public void Run() { } }        // kennt IRun nicht
class Derived : Base, IRun { }              // erfüllt IRun mit Base.Run
```

Ein Aufruf von `IRun.Run` landet in `Base.Run`. Im Graphen steht dazu bewusst **keine** `Implements`-Kante, denn `Base` hängt nicht von `IRun` ab; die Kante würde eine falsche Abhängigkeit (bis hin zu Zyklen zwischen Assemblies) erfinden. Der Parser legt das Paar stattdessen neben dem Graphen ab, zusammen mit der verbindenden Klasse `Derived` (`ExternalContractStore.InheritedImplementations`). Für die Lebendigkeit zählt es wie jede andere Implementierung: Wird `IRun.Run` gerufen, lebt `Base.Run`; wird es nie gerufen, steht an `Base.Run` die Notiz `Implements unused contract: IRun.Run`.

### Contracts von Properties

Der Parser modelliert `Implements` und `Overrides` bei Properties an den **Accessoren** (`get_Message` überschreibt `Exception.get_Message`). Sind alle Accessoren tot, ist aber die **Property** der Fund. `CreateFinding` fragt deshalb bei einer Property auch ihre Accessoren nach Contracts (`MemberAndAccessors`) und nennt die Gegenstücke wieder als Property (`IHas.Value`, nicht Getter und Setter einzeln).

---

## 4. Produktivcode vs. Tests: Die „zwei Farben“ (`ComputeReferenced`)

### Das Problem

Analysierst du deine Solution inklusive Testprojekten, passiert etwas Ärgerliches: Eine alte Produktionsklasse wird nirgends mehr benutzt – aber es gibt noch einen Unit-Test für sie. Ohne Sonderregel hält der Test die Klasse am Leben und versteckt den toten Code.

### Die Lösung: Zweimal markieren

Schritt 2 und 3 laufen zweimal über exakt dieselben Kanten:

1. **`All`** – alle Kanten (Produktivcode **und** Tests).
2. **`FromProduction`** – nur Kanten, deren **Quelle** kein Testcode ist.

Daraus entstehen genau drei Zustände:

| in `All` | in `FromProduction` | Bedeutung |
|---|---|---|
| ja | ja | **Lebendig** (wird produktiv genutzt) |
| ja | nein | **Tot für Produktion – nur von Tests benutzt** (`Used only by tests: …`) |
| nein | nein | **Komplett unreferenziert** |

Weil die Polymorphie-Propagation Teil jedes einzelnen Kanten-Durchlaufs ist, funktioniert sie automatisch **pro Farbe**:
- Ruft die UI `IService.Run()` → `ServiceA.Run` ist in `FromProduction` → lebendig.
- Ruft nur ein Unit-Test `IService.Run()` → `ServiceA.Run` ist nur in `All` → gemeldet mit `Used only by tests: MyTests.ShouldRun` (der Test wird in `CollectTestReferences` direkt für jede Implementierung mitgesammelt).

---

### Was genau als „Testcode“ zählt (`FindTestTypes`)

Testcode wird **pro Typ** entschieden, **nicht** pro Assembly:

1. **Test-Attribute im Teilbaum:** Trägt ein Typ oder eines seiner Member ein bekanntes Test-Attribut (case-sensitive: NUnit `[Test]`, `[TestCase]`, `[TestFixture]`, `[SetUp]`, …; xUnit `[Fact]`, `[Theory]`; MSTest `[TestMethod]`, `[TestClass]`, …; `[Benchmark]`), ist der umschließende Typ – sowie alle umschließenden äußeren Typen bei verschachtelten Klassen – ein Test-Typ.
   *(Warum der ganze Teilbaum? Weil xUnit kein Klassen-Attribut hat, sondern nur `[Fact]` an Methoden.)*
2. **Vererbte Fixtures:** Erbt eine Klasse über `Inherits` von einem Test-Typ (auch über mehrere Ebenen), ist sie automatisch **ebenfalls** ein Test-Typ – selbst wenn sie kein einziges eigenes Attribut trägt.
   *(Das Muster „abstrakte Contract-Tests“: Die Basisklasse hält die `[Test]`-Methoden, jede abgeleitete Klasse überschreibt nur eine Factory-Methode `CreateRepo() => new SqlRepo()`. Ohne diese Regel sähe `new SqlRepo()` wie eine Produktionsreferenz aus!)*
3. **Test-Typen selbst werden nie gemeldet:** Der Test-Runner ruft sie auf. Eine Test-Fixture (inkl. ihrer privaten Helper und verschachtelten Fakes) gilt per Definition als lebendig.

> **Warum pro Typ und nicht pro Assembly?**
> Früher galt jede Assembly mit mindestens einem Test als Test-Assembly. Sobald irgendwo eine eingebettete Testklasse in einer Produktions-Assembly lag, vergiftete das die gesamte Assembly in beide Richtungen: produktive Aufrufe nach außen wirkten wie Test-Aufrufe, und toter Produktionscode in derselben Assembly wurde nicht mehr gefunden.
>
> **Bewusster Preis der Typ-Granularität:** Eine unannotierte Helper-Klasse (z. B. ein `TestDataBuilder` außerhalb einer Fixture) zählt für die Analyse als normaler Typ und taucht als `Used only by tests` auf. Fachlich stimmt diese Aussage auch: Wenn die Tests wegfallen, fällt auch der Builder weg.

---

## 5. Filtern & Roll-up: Was überhaupt in der Tabelle landet (`Report`)

Nachdem `All` und `FromProduction` berechnet sind, laufen alle Knoten des Graphen durch **vier Filter in fester Reihenfolge**:

### Filter 1: Überhaupt ein Kandidat? (`IsReported`)
Raus fliegen:
- **Container & Externes:** Assemblies, Namespaces, externe Elemente.
- **Runtime-only-Member (`IsRuntimeInvoked`):**
  - **Statische Konstruktoren** (`.cctor`) – ruft nur die CLR vor der ersten Typ-Nutzung.
  - **Finalizer / Destruktoren** (`~MyClass()`) – ruft nur der Garbage Collector (C# kann sie syntaktisch nicht einmal aufrufen).
  - *Hinweis:* Normale **Instanz-Konstruktoren** bleiben drin! Wenn niemand eine Klasse konstruiert, ist das ein echter Fund.
- **Test-Typen** und alles innerhalb davon.
- **Alles in `FromProduction`** (produktiv lebendig).

### Filter 2: Vom Serializer per Reflection erreicht? (`IsReachedBySerializer`)
Trägt ein Typ ein Serialisierungs-Attribut (`[Serializable]`, `[DataContract]`, `[JsonObject]`, `[JsonConverter]`, `[XmlRoot]`, `[XmlType]`, `[ProtoContract]`, `[MessagePackObject]`, Groß-/Kleinschreibung egal), werden folgende Member **still fallengelassen**:
- jede **`public` Property** (und deren **`public` Accessoren** – ein `private set` fällt *nicht* darunter!),
- jeder **`public` Konstruktor**.

**Zwei wichtige Grenzen:**
- Das greift **nur auf einem lebendigen Typ**. Wird das ganze DTO nirgends benutzt, wird das DTO selbst als toter Typ gemeldet.
- **Reine Attribut-Prüfung:** `System.Text.Json` braucht keine Attribute. Ein normales POCO-DTO ohne Attribut, das an `JsonSerializer.Deserialize<MyDto>(...)` übergeben wird, wird *nicht* erkannt – seine Properties tauchen als Fund auf. Eine frühere Version brachte dem Parser Serializer-Aufrufe bei und wurde bewusst wieder entfernt: *Der Codegraph soll ein Codegraph bleiben.*

### Filter 3: Roll-up – nur der oberste tote Knoten (`HasUnreferencedAncestor`)
Ist eine ganze Klasse tot, willst du **eine** Zeile für die Klasse – nicht 15 Zeilen für jede Methode und jedes Feld darin.

> **Subtiles Detail: Alle äußeren Container prüfen, nicht nur das direkte `Parent`!**
> Schau dir diese tote Klasse an:
> ```csharp
> class DeadReport
> {
>     public string Title { get; set; }   // get_Title + set_Title
>     public void Print() => Console.WriteLine(Title); // ruft get_Title auf!
> }
> ```
> - `DeadReport` ist tot (niemand von außen ruft sie).
> - Innerhalb von `DeadReport` liest `Print()` den Getter `get_Title` → der Aufruf betritt `Title` von außen, also landen `get_Title` **und sein `Parent` `Title`** in `referenced`!
> - Der unbenutzte Setter `set_Title` fehlt in `referenced`, hat aber ein „lebendiges“ `Parent` (`Title`) und einen toten übergeordneten Container (`DeadReport`).
>
> Würde Roll-up nur `element.Parent` prüfen, erschiene `set_Title` als zweite, völlig unsinnige Zeile neben `DeadReport`. Weil stattdessen die gesamte `Parent`-Kette nach oben geprüft wird, verschwindet `set_Title` sauber in `DeadReport`.

**Einzelne Property-Accessoren auf lebendigen Klassen:**
Lebt eine Klasse dagegen, und eine Property wird nur geschrieben (`set_Prop`), aber nirgends gelesen (`get_Prop`), dann wird **`get_Prop` bewusst als einzelner Fund gemeldet**. Das beantwortet die praktisch sehr wertvolle Frage: *„Wird dieser Wert überhaupt jemals wieder gelesen?“*

### Filter 4: Notizen & Confidence berechnen (`CreateFinding`)
Für jeden verbliebenen Knoten entsteht ein `DeadCodeFinding`.

---

## 6. Die Notizen (`DeadCodeHint`) – Zweifel vs. Erklärung

Die Notizen in der Tabelle fallen in genau zwei Kategorien:

### A) Zweifel / Warnungen (*„Es könnte einen unsichtbaren Aufrufer geben“*)

| UI-Notiz | Flag | Woher | Drückt Confidence auf `Low`? |
|---|---|---|---|
| `Entry point` | `EntryPoint` | Methode `Main` oder synthetische `GlobalStatements`-Klasse für Top-Level-Statements | **Ja** |
| `Attributes: …` | `Attributed` | Attribut im Teilbaum – **außer** reinen `ToolingAttributes` (siehe unten) | **Ja** |
| `Implements external contract: …` | `ImplementsExternalContract` | `ExternalContractStore` oder externe/Typ-Fallback-Kante (nur Member-Ebene) | **Ja** |
| `Generated code` | `Generated` | `CodeElement.IsGenerated == true` (siehe Abschnitt 9) | **Nein** (rein informativ) |

**Drei wichtige Details zu `EntryPoint` und `Attributes`:**
1. **Über den ganzen Teilbaum gesammelt:** Gemeldet wird oft eine tote Klasse, aber `Main()` oder `[HttpGet]` hängt an einer Methode darin. Deshalb durchsucht `CreateFinding` `element.GetSubtreeIncludingSelf()`.
2. **Beim einzelnen Accessor zählt auch die Property:** `[JsonPropertyName("x")]` steht an der Property, gemeint sind aber ihre Accessoren – wer die Property per Reflection findet, ruft genau diese auf.
3. **`ToolingAttributes` lösen keine Warnung aus:** Attribute für Compiler, Debugger oder Analyzer (`[Obsolete]`, `[Flags]`, `[AttributeUsage]`, `[Conditional]`, `[MethodImpl]`, `[CLSCompliant]`, `[DebuggerDisplay]`, `[DebuggerStepThrough]`, `[DebuggerHidden]`, `[DebuggerNonUserCode]`, `[DebuggerBrowsable]`, `[DebuggerTypeProxy]`, `[ExcludeFromCodeCoverage]`, `[SuppressMessage]`, `[EditorBrowsable]`, `[GeneratedCode]`) sagen nichts über einen Runtime-Aufrufer aus. Besonders `[Obsolete]` spricht *für* das Löschen, nicht dagegen – es darf die Confidence nicht auf `Low` drücken. Jedes **andere** Attribut (`[Export]`, `[HttpGet]`, `[JsonProperty]`, …) setzt dagegen `Attributed`.

### B) Erklärungen (*„Der Fund ist verstanden – das hängt mit dran“*)

| UI-Notiz | Flag | Bedeutung |
|---|---|---|
| `Implemented but never called: …` | `ContractNeverCalled` | Steht am **Contract**: Diese Implementierungen existieren, aber niemand ruft über den Contract auf. |
| `Implements unused contract: …` | `ImplementsDeadContract` | Steht an der **Implementierung**: Der interne Contract ist selbst tot (fehlt beim Decorator, siehe Abschnitt 3). |
| `Used only by tests: …` | `UsedOnlyByTests` | Nur die genannten Tests referenzieren das Element (inkl. Tests, die über den Contract rufen). |

*(In der UI zeigt `DeadCodeRowViewModel` bis zu 3 Namen direkt an; bei mehr als 3 Elementen steht stattdessen die Anzahl, damit die Tabelle lesbar bleibt.)*

---

## 7. Die Confidence (`High` / `Medium` / `Low`)

### Was die drei Stufen dem Benutzer versprechen
- 🟢 **High:** Innerhalb der Solution ruft es niemand auf – **und von außen kann es niemand aufrufen**. Sicher zu löschen.
- 🟠 **Medium:** Innerhalb der Solution ruft es niemand auf – aber es **könnte** einen Aufrufer geben, den die Analyse nicht kennt (z. B. fremde Assembly bei `public`/`protected`, XAML-`{Binding}`, oder noch vorhandene Tests).
- 🔴 **Low:** Eine konkrete Warn-Notiz sagt bereits, dass der Fund wahrscheinlich falsch ist (Entry Point, Framework-Attribut, externer Contract).

### Die exakten Regeln in `RateConfidence` (in dieser Reihenfolge!)

```mermaid
flowchart TD
    Start["Finding bewerten"] --> Q1{"EntryPoint, Attributed oder\nImplementsExternalContract?"}
    Q1 -- "Ja" --> Low["🔴 Low"]
    Q1 -- "Nein" --> Q2{"IsConfinedToAnalyzedCode?\n(Element oder ein Container ist\nprivate / internal / private protected)"}
    Q2 -- "Nein\n(public, protected,\nprotected internal, Unknown)" --> Med["🟠 Medium"]
    Q2 -- "Ja" --> Q3{"IsPublicProperty?\n(public Property oder\npublic Accessor)"}
    Q3 -- "Ja" --> Med
    Q3 -- "Nein" --> Q4{"UsedOnlyByTests?"}
    Q4 -- "Ja" --> Med
    Q4 -- "Nein" --> High["🟢 High"]
```

**Die drei Feinheiten dabei:**
1. **`IsConfinedToAnalyzedCode` prüft die ganze Container-Kette:** Eine `public` Methode in einer `internal` Klasse ist nach außen abgeschottet → gilt für sich genommen als confined. `AccessLevel.Unknown` (z. B. aus anderen Importern) zählt **nie** als confined – „keine Information“ darf nie `High` ergeben. `InternalsVisibleTo` wird bewusst ignoriert (Friend-Assemblies innerhalb der Solution zeigen ihre Kanten ohnehin; externe Friends sind die seltene Ausnahme).
2. **`IsPublicProperty` schlägt `Confined`:** Eine `public` Property erreicht nie `High`, auch nicht in einer `internal` Klasse. Ein Serializer oder ein XAML-`{Binding}` liest sie per Reflection – der Aufruf sitzt *innerhalb* derselben Assembly, ist für den Graphen aber unsichtbar.
   - Gilt für Properties **und** einzelne `public` Property-Accessoren (`get_Prop` / `set_Prop`).
   - Ein eingeschränkter Accessor wie `public string Name { get; private set; }` ist für beide unerreichbar → der unbenutzte `private set` bleibt `High`!
   - **Warum unabhängig vom Typ:** Früher galt die Deckelung nur für Typen mit `INotifyPropertyChanged`. `System.Text.Json` braucht aber gar kein Merkmal am Typ, und ein Binding funktioniert auch ohne Änderungsbenachrichtigung. Der größte Teil der `High`-Funde waren deshalb Properties gewöhnlicher DTOs. Der Preis: Auch eine wirklich tote `public` Property einer `internal` Klasse ist nur noch `Medium`.
3. **`UsedOnlyByTests` ist eine Deckelung, kein fester Wert:** Es verhindert `High` (etwas referenziert das Element ja nachweislich – ob der Test weg kann, ist eine Entscheidung, keine Messung), aber ein Attribut oder externer Contract drückt es trotzdem weiterhin auf `Low`.

---

## 8. Was der Algorithmus bewusst *nicht* tut

Diese drei Dinge wurden alle aktiv durchdacht – und **bewusst weggelassen**:

### 1. Keine Kaskaden (bewusst einstufig)
Sitzt der einzige Aufrufer von `Formatter` in einer toten Klasse `DeadReport`, dann wird **`Formatter` nicht gemeldet** – er ist im aktuellen Code noch referenziert (wenn auch von totem Code). Lösche `DeadReport` und lass die Analyse erneut laufen, dann taucht `Formatter` in der nächsten Runde sauber auf.

**Warum:** Eine frühere Version kaskadierte mehrstufig (`Level 1, 2, …`). Das funktionierte technisch, **multiplizierte aber jeden Fehlalarm**: Ein einziges unsichtbares XAML-`{Binding}` oder eine per DI gerufene Klasse riss sofort sieben weitere Elemente mit und machte die Liste schwer benutzbar.

### 2. Keine toten Zyklen (`A ↔ B`)
Rufen sich zwei Klassen `A` und `B` gegenseitig auf, und sonst niemand in der Solution benutzt sie, halten sie sich gegenseitig am Leben: `A` betritt `B` von außen, und `B` betritt `A` von außen.

**Warum:** Tote Zyklen zu finden bräuchte Erreichbarkeit ab einer expliziten Menge von Einstiegspunkten (was in Libraries, WPF-Apps oder DI-Codebasen extrem viele Fehlalarme erzeugt).
*(Wichtig zur Abgrenzung: Eine einzelne Methode oder Klasse, die nur **sich selbst** aufruft – auch über ihr eigenes Interface wie ein Decorator –, ist kein Zyklus zwischen zwei Elementen und wird sehr wohl gefunden.)*

### 3. Keine Instanziierungs-Prüfung bei Polymorphie (CHA statt RTA)
Wird `IService.Run()` aufgerufen, hält das **jede** Implementierung am Leben – auch wenn für eine davon nirgends ein `new SqlService()` sichtbar ist (**Class Hierarchy Analysis**, nicht Rapid Type Analysis).

**Warum:** Implementierungen von Interfaces sind in C# genau die Klassen, die von einem Dependency-Injection-Container instanziiert werden. Eine DI-Registrierung (und erst recht Assembly-Scanning) erzeugt keine `Creates`-Kante. Eine Instanziierungs-Prüfung würde also zielsicher genau die Klassen als tot melden, deren Erzeugung sie nicht sehen kann.

---

## 9. Hintergrund: Wie „Generierter Code“ markiert wird (Parser)

Die Dead-Code-Analyse zeigt für generierte Elemente die Notiz `Generated code` (`CodeElement.IsGenerated`). Da diese Markierung bereits im Roslyn-Parser entsteht, hier der komplette Weg dorthin in Kürze.

### Zwei Türen in den Graph

Generierter Code kommt über genau **zwei Türen** in Phase 1 (`HierarchyAnalyzer`) – danach werden beide identisch behandelt:

| Beispiel-Datei | Wer schreibt sie | Tür | Elemente daraus |
|---|---|---|---|
| `obj\…\MainWindow.g.cs` | WPF-Markup-Compiler | **A** (Platte) | `Connect`, `x:Name`-Felder |
| `obj\…\GeneratedInternalTypeHelper.g.cs` | WPF-Markup-Compiler | **A** (Platte) | Hilfsklasse |
| `Resources\Strings.Designer.cs` | resx-Designer | **A** (Platte) | `ResourceManager`, String-Getter |
| `obj\…\AssemblyInfo.cs`, `GlobalUsings.g.cs` | .NET SDK | **A** (Platte) | keine (nur Attribute/Usings) |
| `[ObservableProperty]`, `[RelayCommand]`, `[GeneratedRegex]` | Roslyn Source Generators | **B** (Compile-Zeit) | generierte Properties / Commands |
| `MainWindow.xaml` selbst | du | *(separater XAML-Linker)* | keine C#-Elemente |

- **Tür A – Dateien auf der Platte:** Normale `Compile`-Items aus `project.Documents`. Erkannt über `GeneratedCode.IsGeneratedFile(syntaxTree)` anhand des Dateinamens (`.g.cs`, `.g.i.cs`, `.designer.cs`, `.generated.cs`, `.AssemblyAttributes.cs`, `TemporaryGeneratedFile_*`) **oder** eines `<auto-generated>`-Kommentars vor dem ersten Token.
- **Tür B – Source-Generatoren:** Geholt über `project.GetSourceGeneratedDocumentsAsync()`. Jedes Dokument daraus ist per Definition generiert.

### Die „Alle Locations“-Regel am Ende von Phase 1 (`MarkGeneratedElements`)

Während Phase 1 merkt sich der Parser alle generierten Dateipfade in `_generatedFilePaths`, markiert aber noch nichts. Erst ganz am Ende von Phase 1 läuft `MarkGeneratedElements()` über alle Knoten:

> **Ein Element bekommt `IsGenerated = true`, wenn es mindestens eine `SourceLocation` hat und *alle* davon in generierten Dateien liegen.**

**Warum erst am Ende und warum „alle“?**
Eine WPF-Code-Behind-Klasse ist `partial` und hat zwei Deklarationen: deine in `MainWindow.xaml.cs` und die des Markup-Compilers in `MainWindow.g.cs`.

```text
IsGenerated = false   MainWindow              (2 Deklarationen: .xaml.cs + .g.cs) -> deine Klasse
IsGenerated = true    MainWindow.Connect      (1 Deklaration: nur .g.cs)          -> generiert
IsGenerated = true    MainWindow.TreeControl  (1 Deklaration: nur .g.cs)          -> generiert
```

Deine handgeschriebene Hälfte bleibt also unmarkiert; nur was ausschließlich im generierten Teil existiert, bekommt das Flag.

### Phase 2, Nutzung und bekannte Grenzen
- **Phase 2 (`RelationshipAnalyzer`) braucht keine Sonderregel:** Sie analysiert alle in Phase 1 angelegten Elemente ohne Dateifilter. Deshalb hält das generierte `Connect()` deine Event-Handler am Leben, und eine generierte `[ObservableProperty]` hält ihr Backing-Field am Leben.
- **Wer das Flag nutzt:** Aktuell ausschließlich die Dead-Code-Analyse für die Notiz `Generated code` (reine Beschriftung, keine Verhaltensänderung – Metriken, Zyklen, DSM und XAML-Linker ignorieren es).
- **Grenzen:**
  - Ausgeschlossene Projekte (`ShouldAnalyzeProject`) bringen auch keinen generierten Code mit.
  - Eine `.cs`-Datei, die ein externes Tool (z. B. T4) ohne bekanntes Namensmuster und ohne `<auto-generated>`-Header schreibt, wird nicht erkannt (dieselbe Grenze wie bei Roslyns eigenen Analyzern).
  - Ein einzelnes generiertes Member in einer handgeschriebenen Klasse wird markiert, die Klasse selbst nicht – genau wie gewollt.
