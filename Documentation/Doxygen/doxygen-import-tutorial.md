# Der doxygen-Import für C++ – ein Rundgang durch den Code

Dieses Dokument erklärt, wie aus einem C++-Verzeichnis ein Code-Graph wird: welche Klasse was tut,
in welcher Reihenfolge, und vor allem *warum* der Code so aussieht, wie er aussieht. Fast jede
Stelle, die auf den ersten Blick umständlich wirkt, existiert wegen eines konkreten Falls – die
Beispiele zeigen jeweils, was ohne sie schiefginge.

Für Python und Java läuft derselbe Code; die Unterschiede sind am Ende kurz zusammengefasst. Was der
Import für *Anwender* bedeutet, steht in [other-languages.md](../other-languages.md).

## Inhalt

1. [Das große Bild](#1-das-große-bild)
2. [Schritt 1: doxygen starten](#2-schritt-1-doxygen-starten)
3. [Was doxygen liefert](#3-was-doxygen-liefert)
4. [Schritt 2: die Konvertierung, Durchgang für Durchgang](#4-schritt-2-die-konvertierung-durchgang-für-durchgang)
5. [Die zwei Hierarchie-Modi](#5-die-zwei-hierarchie-modi)
6. [Wo wir Quelltext nachlesen: Qt Signals und Slots](#6-wo-wir-quelltext-nachlesen-qt-signals-und-slots)
7. [Was doxygen grundsätzlich nicht liefert](#7-was-doxygen-grundsätzlich-nicht-liefert)
8. [Der Weg über Linux](#8-der-weg-über-linux)
9. [Tests](#9-tests)
10. [Wo ändere ich was?](#10-wo-ändere-ich-was)

---

## 1. Das große Bild

```
 C++-Quellen
     │
     ▼
 DoxygenRunner ── schreibt Doxyfile, startet doxygen (über ProcessRunner)
     │
     ▼
 xml/index.xml + eine XML-Datei pro Klasse/Namespace/Datei
     │
     ▼
 DoxygenXmlConverter ── baut daraus CodeElements und Relationships
     │                  (liest für Qt-Bodies zusätzlich den Quelltext)
     ▼
 CodeGraph
     ├── in der Anwendung: ParseResult → wird angezeigt
     └── unter Linux:      Plain-Text-Datei → später unter Windows "Import > Plain text"
```

Die Arbeit ist auf vier Projekte verteilt. Die Aufteilung ist nicht zufällig – sie hängt daran, was
unter Linux laufen muss:

| Projekt | Inhalt | Warum dort |
| --- | --- | --- |
| `CSharpCodeAnalyst.Importers.Doxygen` | `DoxygenRunner`, `DoxygenXmlConverter`, `QtSignalSlotScanner`, die zwei Enums | Reines `net10.0`, kein WPF – damit es das Linux-Tool benutzen kann |
| `CSharpCodeAnalyst.Importers/Doxygen` | `DoxygenImporter` (das `IImporter`), Dialog und dessen ViewModel | Braucht WPF für den Dialog |
| `CSharpCodeAnalyst.Linux` | `DoxygenExportCommand` | Konsolenprogramm ohne WPF und ohne Roslyn, deshalb als eine Datei auslieferbar |
| `CSharpCodeAnalyst.Common` | `ProcessRunner` | Prozessstart, den auch der Dart-Import und der KI-Berater nutzen |

`DoxygenImporter.ImportAsync` ist der Einstieg in der Anwendung. Er zeigt den Dialog, und dann läuft
alles Weitere in `Task.Run`:

```csharp
var xmlDirectory = await DoxygenRunner.RunAsync(sourceDirectory, context.WorkingDirectory, projectName, language, ...);
var graph = new DoxygenXmlConverter(hierarchyMode, sourceDirectory).Convert(xmlDirectory, projectName);
```

`Task.Run` ist nötig, weil `ImportAsync` auf dem UI-Thread aufgerufen wird. Die Konvertierung eines
großen Projekts dauert Sekunden bis Minuten – ohne den Worker-Thread friert das Fenster ein, und auch
die Fortschrittsanzeige bewegt sich nicht mehr.

Doxygen liefert keine Metriken (Zeilen, Komplexität), deshalb ist der `MetricStore` leer.

---

## 2. Schritt 1: doxygen starten

`DoxygenRunner.CreateDoxyfile` schreibt eine Konfiguration in das Arbeitsverzeichnis. Jede Zeile
dort hat einen Grund:

| Option | Warum |
| --- | --- |
| `EXTRACT_ALL = YES` | Ohne sie nimmt doxygen nur *dokumentierten* Code auf. Ein typisches Projekt mit wenigen Doku-Kommentaren ergäbe einen fast leeren Graphen. |
| `EXTRACT_PRIVATE = YES` | Private Methoden sind für Abhängigkeiten genauso wichtig wie öffentliche. |
| `EXTRACT_STATIC = YES` | `static`-Funktionen in `.cpp`-Dateien (dateilokale Helfer) fehlen sonst. |
| `EXTRACT_ANON_NSPACES = YES` | Dasselbe für `namespace { ... }`. |
| `REFERENCES_RELATION = YES` | **Die wichtigste Zeile.** Erst damit schreibt doxygen pro Funktion die Liste der Dinge, auf die ihr Rumpf verweist – daraus werden alle `Calls`- und `Uses`-Kanten. |
| `REFERENCED_BY_RELATION = YES` | Die Gegenrichtung (`<referencedby>`). Der Converter liest sie nicht – jede Kante ergibt sich schon aus `<references>` der Quelle. |
| `XML_PROGRAMLISTING = NO` | Sonst bettet doxygen den kompletten Quelltext in jede Datei-XML ein. Bei großen Projekten sind das Gigabytes, die wir nicht lesen. |
| `GENERATE_HTML/LATEX = NO` | Wir wollen nur XML. |
| `FILE_PATTERNS` | Für C++: `*.h *.hh *.hpp *.hxx *.c *.cc *.cpp *.cxx`. |

Für Python und Java kommen `EXCLUDE_PATTERNS` dazu (virtuelle Umgebungen bzw. Build-Ausgaben). Für
C++ gibt es bisher keine – ein `3rd_party`- oder Build-Cache-Verzeichnis im Quellbaum landet daher im
Graphen.

Gestartet wird doxygen über `ProcessRunner.RunAsync`. Der liest stdout und stderr *gleichzeitig*.
Würde man erst stdout bis zum Ende lesen, könnte doxygen hängen, sobald der stderr-Puffer voll ist
(viele Warnungen bei großen Projekten) – beide Seiten würden aufeinander warten. Ein Abbruch durch
den Benutzer beendet den doxygen-Prozess wirklich, statt ihn im Hintergrund weiterlaufen zu lassen.

---

## 3. Was doxygen liefert

Im Verzeichnis `xml/` liegen:

- **`index.xml`** – das Inhaltsverzeichnis: ein `<compound>` pro Klasse, Struct, Namespace, Datei,
  Verzeichnis …, jeweils mit `refid` und `kind`.
- **Eine Datei pro Compound** – `classSensor.xml`, `namespaceutil.xml`, `sensor_8cpp.xml`. Darin
  ein `<compounddef>` mit allen Membern.

Ein gekürztes Beispiel für eine Klasse:

```xml
<compounddef id="class_sensor" kind="class">
  <compoundname>app::Sensor</compoundname>
  <basecompoundref refid="class_device" prot="public">Device</basecompoundref>
  <basecompoundref prot="public">QObject</basecompoundref>          <!-- extern: keine refid -->

  <sectiondef kind="public-func">
    <memberdef kind="function" id="class_sensor_1a01" virt="virtual">
      <type>double</type>
      <name>read</name>
      <param><type>const <ref refid="class_config">Config</ref> &amp;</type></param>
      <reimplements refid="class_device_1a07">read</reimplements>
      <location file="/src/app/sensor.h" line="12" column="12"
                bodyfile="/src/app/sensor.cpp" bodystart="20" bodyend="31"/>
      <references refid="class_sensor_1a02">calibrate</references>
      <references refid="class_sensor_1a05">m_offset</references>
    </memberdef>
  </sectiondef>

  <sectiondef kind="signal">
    <memberdef kind="signal" id="class_sensor_1a03"> <name>valueChanged</name> ... </memberdef>
  </sectiondef>
  <location file="/src/app/sensor.h" line="8" column="1"/>
</compounddef>
```

Die Bausteine, auf die der Converter achtet:

| XML | Bedeutung | Wird zu |
| --- | --- | --- |
| `id` / `refid` | doxygens eindeutige Kennung | **direkt die Id des CodeElements** |
| `compoundname` | voll qualifizierter Name, `::`-getrennt | Hierarchie (Namespace → Klasse → innere Klasse) |
| `memberdef kind=…` | Funktion, Variable, Enum, Signal, Slot … | Method, Field, Enum, Event … |
| `basecompoundref refid` | Basisklasse | `Inherits` / `Implements` |
| `references refid` | Rumpf verweist auf Member | `Calls` / `Uses` |
| `reimplements refid` | überschreibt virtuelle Methode | `Overrides` / `Implements` |
| `type` / `param/type` mit `ref` | Typ in der Signatur | `Uses` |
| `location` | Deklaration; `bodyfile/bodystart/bodyend` = Rumpf | SourceLocation; Qt-Scan |

Zwei Eigenschaften dieser Daten prägen den ganzen Converter:

**Die `refid` als Element-Id.** Weil wir doxygens Kennung unverändert übernehmen, ist das Auflösen
einer Referenz ein einziger Dictionary-Zugriff: `_elementsById.TryGetValue(refId, ...)`. Findet sich
die Id nicht, zeigt die Referenz auf etwas außerhalb unseres Codes (`std::vector`, `QObject`) – sie
wird übersprungen und in `SkippedUnresolvedReferences` gezählt. So bleibt der Graph in sich
geschlossen.

**`references` sagt nur *dass*, nicht *wie*.** Ein `<references>` heißt „der Rumpf erwähnt dieses
Member“. Ob es aufgerufen, gelesen, als Funktionszeiger übergeben oder in einem `connect` genannt
wird, steht nicht da. Die Positionsangaben, die doxygen an `<references>` hängen kann, beschreiben
das *Ziel*, nicht die Stelle im Rumpf. Das ist der Grund für Abschnitt 6.

---

## 4. Schritt 2: die Konvertierung, Durchgang für Durchgang

`DoxygenXmlConverter.Convert` läuft in festen Durchgängen. **Die Reihenfolge ist tragend** – jeder
Durchgang braucht, was der vorige angelegt hat.

```
LoadCompounds            index.xml + Compound-Dateien lesen
Assembly anlegen         eine künstliche Wurzel für alles
Namespaces               (nur Declared-Modus) flach nach Tiefe sortiert
Typen                    Klassen, Structs, Unions, Interfaces, (Java-)Enums
Member von Typen         Methoden, Felder, Signale ...
Member von Namespaces    freie Funktionen und Variablen
Member von Dateien       was jetzt noch übrig ist = globaler Scope
Vererbung                basecompoundref
Member-Beziehungen       references, reimplements, Signatur-Typen, Qt
Leere Namespaces löschen
```

### 4.1 Lesen und Namen säubern

`LoadCompounds` liest nur die Compound-Arten, die wir brauchen (Typen, `namespace`, `file`), und
entfernt vor dem Parsen eine eventuelle BOM am Dateianfang, die sonst als ungültiges Zeichen
gemeldet wird.

Jeder Name geht durch `Sanitize`, das **alle Leerzeichen entfernt**:

```
"operator =="   → "operator=="
"Box< int >"    → "Box<int>"
```

Warum? Das Plain-Text-Format, mit dem das Linux-Tool den Graphen transportiert, trennt seine Zeilen
an Leerzeichen. `name=Box< int >` käme als `name=Box<` zurück, und jeder volle Name darunter wäre
abgeschnitten.

### 4.2 Namespaces – und warum ein zweites Dictionary nötig ist

Im Declared-Modus wird für jeden Namespace-Compound die Kette angelegt (`EnsureNamespaceChain`):
`a::b::c` ergibt `a` → `b` → `c`, bereits vorhandene Glieder werden wiederverwendet. Sortiert wird
nach Tiefe, damit `a` existiert, bevor `a::b` darunter gehängt wird.

Das letzte Glied bekommt die `refid` des Compounds als Id, die Zwischenglieder eine künstliche
(`ns_1`, `ns_2`, …) – sie haben in doxygen keinen eigenen Compound, wenn sie nur als Präfix
vorkommen.

**Beispiel, warum `_namespacesByCompoundId` existiert.** In echtem Code meldet doxygen gelegentlich
zwei Compounds für denselben Namespace, etwa wenn hinter dem Namen ein Makro steht:

```
refid="namespace_foo"     name="Foo"
refid="namespace_foo_01"  name="Foo "      ← _01 kodiert das Leerzeichen
```

Nach `Sanitize` heißen beide `Foo` und landen auf demselben Pfad. Der zweite Aufruf von
`EnsureNamespaceChain` findet das bestehende Element und legt *keines* mit der Id `namespace_foo_01`
an. Später wollte der Durchgang „Member von Namespaces“ aber genau über diese Id das Element
nachschlagen – und stürzte mit `KeyNotFoundException` ab. Deshalb merkt sich der Converter pro
Compound-Id, auf welches Element sie *tatsächlich* abgebildet wurde, und schlägt dort nach.
(Test: `DoxygenNamespaceCollisionTests`.)

### 4.3 Typen

`CreateType` zerlegt den qualifizierten Namen mit `SplitQualifiedName` und sucht den Parent. Die
Zerlegung muss Template-Argumente respektieren:

```
"app::Box<std::string>::Iterator"
  naiv an "::" getrennt:   app | Box<std | string> | Iterator     ✗
  SplitQualifiedName:      app | Box<std::string> | Iterator      ✓
```

Deshalb zählt die Funktion die Tiefe der spitzen Klammern mit und trennt nur auf Tiefe 0.

Der Parent wird in dieser Reihenfolge bestimmt:

1. **Äußerer Typ**, wenn der Präfix ein bekannter Typ ist – `Outer::Inner` hängt unter `Outer`, in
   beiden Hierarchie-Modi. Eine innere Klasse ist Teil ihrer äußeren, nicht eines Ordners. Weil die
   Typen nach Tiefe sortiert sind, existiert der äußere Typ schon.
2. **Verzeichnis-Namespace** im Directories-Modus (Abschnitt 5).
3. **Globaler Namespace**, wenn kein Präfix da ist.
4. **Namespace** aus dem Präfix.

`interface` wird zu Interface, `struct` und `union` zu Struct, alles andere zu Class. (Ein
`enum`-Compound gibt es nur in Java; ein C++-Enum ist ein Member seines Scopes.)

### 4.4 Member – und warum Dateien zuletzt kommen

`CreateMembers` legt für jedes `memberdef` ein Element an, sofern seine Art in `MemberKindMap`
steht:

| doxygen `kind` | Element | Bemerkung |
| --- | --- | --- |
| `function` | Method | |
| `variable` | Field | |
| `enum` | Enum | |
| `property` | Property | |
| `event` | Event | |
| `signal` | Event | Qt `signals:` – siehe Abschnitt 6 |
| `slot` | Method | Qt `slots:` – eine normale Methode, die zusätzlich verbunden werden kann |
| `typedef`, `define`, `friend` … | – | übersprungen |

**Beispiel, warum Dateien zuletzt kommen.** doxygen wiederholt Member in mehreren Compounds unter
*derselben* Id:

```cpp
// util.h
namespace util {
    int clamp(int v);     // steht in namespaceutil.xml UND in util_8h.xml
}
int globalHelper();       // steht nur in util_8h.xml
```

`CreateMembers` überspringt jede Id, die schon existiert. Kommen die Namespaces zuerst, landet
`clamp` korrekt unter `util`; beim Durchgang über die Datei ist es schon vergeben. Übrig bleibt
genau `globalHelper` – und das ist tatsächlich der globale Scope. Andersherum würde `clamp` im
künstlichen `global`-Namespace landen. (Test: `DeduplicatesMembersRepeatedInFileCompounds`.)

Zwei Dinge merkt sich `CreateMembers` nebenbei:

- **`MemberRole`** (Konstruktor/Destruktor). doxygen hat dafür kein Flag, also gilt die
  Namensregel: Ein Member, das heißt wie sein Typ, ist ein Konstruktor, `~Typ` ein Destruktor. Bei
  einem Klassen-Template heißt der Compound `Box<T>`, der Konstruktor aber nur `Box` – daher
  `StripTemplateArguments`. Die Rolle wird bewusst gegen den *besitzenden Compound* geprüft, nicht
  gegen den Parent im Graphen: Im Directories-Modus wäre der Parent einer freien Funktion ein
  Ordner-Namespace, und eine freie Funktion namens `Box` neben einer Klasse `Box` ist kein
  Konstruktor. Gebraucht wird die Rolle von der Kohäsions- und der Dead-Code-Analyse.
- **Rein virtuelle Member** (`virt="pure-virtual"`) – für 4.6.

### 4.5 Vererbung

`<basecompoundref refid=…>` wird zu `Inherits`, bei einem Interface als Basis zu `Implements`. Eine
Basis ohne `refid` oder mit unbekannter `refid` (`QObject`, `std::exception`) wird übersprungen.

### 4.6 Member-Beziehungen

`AddMemberRelationships` geht ein zweites Mal über alle Member, jetzt wo jedes Element existiert. Pro
Member entstehen drei Arten von Kanten.

**a) Aus `<references>`.** Grundregel (`ClassifyReference`): Zeigt die Referenz auf eine Methode,
wird sie zu `Calls`, sonst zu `Uses`. Bei Qt wird sie verfeinert (Abschnitt 6).

**b) Aus `<reimplements>`.** Ein Member überschreibt eine virtuelle Methode einer Basisklasse. Ist die
Basis-Methode rein virtuell (oder gehört sie zu einem Java-Interface), wird daraus `Implements`, sonst
`Overrides`. C++ kennt keine Interfaces, eine Klasse aus `= 0`-Methoden *ist* eines – so nennt es auch
der C#-Parser.

*Warum das wichtig ist:*

```cpp
struct Handler_I { virtual void Handle(const Msg&) = 0; };
struct ConfigHandler : Handler_I { void Handle(const Msg&) override { Reload(); } };

void Bus::Send(const Msg& m) { for (auto* h : m_handlers) h->Handle(m); }
```

doxygen sieht in `Send` nur `Handler_I::Handle` – den statischen Typ. Fragt man „wer ruft `Reload`
auf?“, endet die Suche ohne die neue Kante bei `ConfigHandler::Handle`, das scheinbar niemand
aufruft. Mit `ConfigHandler::Handle Implements Handler_I::Handle` folgt die heuristische Aufrufsuche
(`CodeGraphExplorer.FollowIncomingCallsHeuristically`) der Kante zur Basis-Methode und findet dort
`Bus::Send`. (Test: `IncomingCallTracing_CrossesTheVirtualCalls`.)

**c) Aus der Signatur.** Jeder `<ref>` in `<type>` (Rückgabe- oder Feldtyp) und in `<param><type>`
wird zu `Uses`, sofern das Ziel ein Typ ist. Eine Methode `void Load(const Config&)` benutzt also
`Config`, auch wenn der Rumpf `Config` nie erwähnt.

`AddRelationship` verhindert doppelte Kanten über ein Set aus `(Quelle, Ziel, Typ)`. Kommt dieselbe
Kante ein zweites Mal mit einem anderen Attribut, werden die Attribute vereinigt (wichtig für Qt,
siehe 6.4). Selbstkanten (rekursive Aufrufe) werden verworfen.

### 4.7 Leere Namespaces löschen

Am Ende fliegen Namespaces ohne Kinder und ohne Kanten raus, die tiefsten zuerst – so verschwindet
ein Eltern-Namespace im selben Durchgang, wenn er nur leere Kinder hatte. Woher sie kommen:

- doxygen legt Namespace-Compounds für Scopes an, die es nur in einer Referenz gesehen hat. Java-Code,
  der `java.util.List` benutzt, ergibt einen leeren `java::util`.
- Der künstliche `global`-Namespace wird im Declared-Modus für den Durchgang über die
  Datei-Compounds immer angelegt – auch wenn keine Datei ein globales Member hat.

---

## 5. Die zwei Hierarchie-Modi

Viele C++-Projekte haben keine oder nur eine einzige Namespace-Ebene und drücken ihre Struktur über
Verzeichnisse aus. Im Declared-Modus läge dann alles in einem einzigen Knoten. Deshalb gibt es
`DoxygenHierarchyMode`:

| Modus | Namespaces kommen aus | Beispiel `src/core/widgets/widget.h` mit `namespace ui` |
| --- | --- | --- |
| `Declared` | dem qualifizierten Namen | `ui` → `Widget` |
| `Directories` | dem Verzeichnis der Datei, relativ zum importierten Ordner | `src` → `core` → `widgets` → `Widget` |

Im Directories-Modus wird für Namespace-Compounds **kein** Element angelegt (deshalb wird im Code
`null` als Parent übergeben); jedes Element bestimmt seinen Namespace über
`ResolveDirectoryNamespace` aus seiner eigenen `location`. Regeln:

- Der **Dateiname** ist keine Ebene – Header und Implementierung landen im selben Namespace.
- Innere Typen bleiben unter ihrem äußeren Typ, Member unter ihrem Typ (4.3).
- Eine Datei direkt im importierten Ordner oder außerhalb davon (`..` im relativen Pfad, anderes
  Laufwerk) geht nach `global`.
- `SourceLocations` bleiben absolut, damit „Im Editor öffnen“ funktioniert.

Die Kanten sind in beiden Modi identisch (Test: `CreatesTheSameRelationshipsAsInNamespaceMode`); nur
die Baumstruktur unterscheidet sich.

---

## 6. Wo wir Quelltext nachlesen: Qt Signals und Slots

Das ist die einzige Stelle, an der der Converter mehr tut als XML zu übersetzen.

### 6.1 Das Problem

```cpp
// sensor.cpp
void Sensor::poll()
{
    emit valueChanged(read());
}

// controller.cpp
void Controller::wire()
{
    connect(m_sensor, &Sensor::valueChanged, m_display, &Display::showValue);
}
```

Was doxygen liefert (es erkennt `signals:`/`slots:` und vergibt `kind="signal"`/`"slot"`):

```
poll    references  valueChanged, read
wire    references  valueChanged, showValue
```

Mit der Grundregel aus 4.6 käme heraus:

| Kante | richtig? |
| --- | --- |
| `poll Uses valueChanged` | ✗ – `poll` *löst* das Signal aus |
| `wire Uses valueChanged` | halb – es fehlt, dass hier etwas *verbunden* wird |
| `wire Calls showValue` | ✗ – `wire` ruft `showValue` nie auf |
| `showValue` ← ? | ✗ – niemand scheint den Slot aufzurufen |

Und genau die Frage, die man bei Qt stellt – „wer löst aus, dass `showValue` läuft?“ – bleibt
unbeantwortet. In C# hätte der Parser das als Event modelliert:

| C# | Qt | Kante |
| --- | --- | --- |
| `Changed?.Invoke()` | `emit valueChanged()` | Auslöser `Invokes` Event |
| `x.Changed += OnChanged` | `connect(x, &X::valueChanged, y, &Y::onChanged)` | registrierende Funktion `Uses` Event *[EventRegistration]*; Handler `Handles` Event |
| `x.Changed -= OnChanged` | `disconnect(...)` | `Uses` *[EventUnregistration]* |

Die Information, *wie* ein Name benutzt wird, steht nur im Quelltext. Also lesen wir ihn.

### 6.2 Wann überhaupt gelesen wird

```csharp
var bodyFacts = targets.Any(t => t.ElementType == CodeElementType.Event) ? ScanBody(memberDef) : null;
```

Nur ein Rumpf, der auf ein Signal verweist, wird gelesen. Bei einem Projekt ohne Qt kostet das keine
einzige zusätzliche Datei-Operation; bei einem Qt-Projekt nur die Funktionen, die mit Signalen zu tun
haben.

`ScanBody` holt `bodyfile`, `bodystart` und `bodyend` aus der `location`, liest die Datei (jede Datei
nur einmal, `_sourceLinesByFile` ist der Cache) und übergibt die Zeilen des Rumpfs an
`QtSignalSlotScanner.Scan`. Ist die Datei nicht lesbar, kommt `null` zurück, und es gilt die
Grundregel – der Import bricht nicht ab, er wird nur ungenauer.

> **Wichtig:** Die Pfade in `bodyfile` sind die absoluten Pfade des Rechners, auf dem doxygen lief.
> Konvertiert man XML von einem anderen Rechner, findet `ScanBody` nichts. Das Linux-Tool hat das
> Problem nicht, weil doxygen und Converter dort auf demselben Rechner laufen.

### 6.3 Der Scanner

`QtSignalSlotScanner` ist absichtlich klein und rein textuell. Er **benennt** nur, er **löst nie
auf**. Die Schritte in `Scan`:

**1. Kommentare und String-Literale ausblenden** (`BlankCommentsAndLiterals`). Sie werden durch
Leerzeichen ersetzt, Zeilenumbrüche und Positionen bleiben erhalten.

```cpp
// connect(a, &A::sig, b, &B::slot);          ← auskommentiert, darf nicht zählen
qDebug() << "connect(failed)";                ← String, darf nicht zählen
```

**2. Aufgerufene Namen sammeln.** Jedes `name(` ist ein Aufruf – damit auch `emit valueChanged(...)`
(`emit` ist in Qt ein leeres Makro) und `Q_EMIT valueChanged(...)`. Ausgenommen ist das Innere von
`SIGNAL(...)`/`SLOT(...)`:

```cpp
connect(timer, SIGNAL(timeout()), this, SLOT(onTimeout()));
//                    ^^^^^^^^^ das ist eine Signatur, kein Aufruf
```

**3. `connect`/`disconnect` finden.** Für jedes `connect(` sucht `FindClosingParenthesis` die
passende schließende Klammer – ein connect darf über mehrere Zeilen gehen und `qOverload<int>(...)`
enthalten. Dann:

- `BlankBraceContents` blendet alles in `{ }` aus. Ein Lambda als Slot ist kein Name, und was im
  Lambda steht, gehört zum Lambda – ein `connect` *im* Lambda wird als eigener Aufruf gefunden.
- `ReadTokens` sammelt in Quelltext-Reihenfolge die Member-Zeiger (`&Sensor::valueChanged`, mit
  Qualifier `Sensor`) und die `SIGNAL(x)`/`SLOT(y)`-Makros.

Das Ergebnis, `BodyFacts`, enthält die aufgerufenen Namen und pro Verbindung die Liste der Tokens.

### 6.4 Was der Converter daraus macht

**Referenzen neu einordnen** (`ClassifyReference`):

| Ziel | Im Rumpf aufgerufen? | Ergebnis |
| --- | --- | --- |
| Signal | ja (`emit sig()`) | `Invokes` |
| Signal | nein (nur im `connect`) | `Uses` – die Registrierung kommt gleich |
| Methode | nein, aber in einem `connect` genannt | `Uses` – wie eine C#-Method-Group (`+= OnChanged`) |
| Methode | ja | `Calls` (bleibt, auch wenn sie zusätzlich verbunden wird) |

**Verbindungen** (`AddSignalSlotRelationships`): Pro `connect` ist der erste Token, der sich zu einem
Signal auflösen lässt, das Signal. Der nächste Token, der sich zu einer Methode auflösen lässt, ist
der Slot (oder ein Signal – das ist Signal-Weiterleitung).

```
wire  Uses     valueChanged   [EventRegistration]
showValue  Handles  valueChanged
```

Bei `disconnect` entsteht nur das `Uses` mit `EventUnregistration`. Ruft dieselbe Funktion `connect`
*und* `disconnect` auf dasselbe Signal, ist das dieselbe Kante – `AddRelationship` vereinigt dann die
Attribute zu `EventRegistration, EventUnregistration`, genau wie der C#-Parser.

**Auflösen nur gegen das, was doxygen schon aufgelöst hat** (`ResolveToken`). Das ist die zentrale
Sicherheitsregel. Ein Token-Name wird **nur unter den Referenz-Zielen genau dieses Rumpfs** gesucht,
nie im ganzen Graphen:

```cpp
connect(m_reply, SIGNAL(finished()), this, SLOT(onFinished()));
```

`SIGNAL(finished())` nennt keine Klasse. Im ganzen Graphen gäbe es vielleicht zwanzig `finished`.
doxygen hat für *diesen* Rumpf aber schon aufgelöst, welches gemeint ist – also ist die Antwort
eindeutig. Gibt es auch unter den Zielen des Rumpfs mehrere Kandidaten, entscheidet der Qualifier
des Member-Zeigers (`&Sensor::…`). Bleibt es mehrdeutig, entsteht **keine** Kante.

Dadurch gilt: Ein Fehler des Scanners kann eine Kante *verlieren*, aber nie eine zu einem
unbeteiligten Element *erfinden*.

**Warum `Handles` ohne Attribut.** Der C#-Parser markiert `Handles` mit Registrierung/Abmeldung, und
die Event-Registration-Analyse meldet Handler, bei denen ein `-=` fehlt – in C# ein Speicherleck. In
Qt ist ein fehlendes `disconnect` der Normalfall, weil eine Verbindung mit Sender oder Empfänger
endet. Deshalb tragen Qt-`Handles` kein Attribut, und die Analyse betrachtet nur Kanten, die eins
tragen. Sonst wäre jede Qt-Verbindung ein Fehlalarm.

### 6.5 Grenzen

- Raw-String-Literale (`R"(...)"`) werden nicht erkannt; enthält eines ein `"`, ist der Rest dieses
  Rumpfs verschoben.
- Überladene Signale in der alten `SIGNAL()`-Syntax lassen sich nicht eindeutig auflösen → keine
  `Handles`-Kante.
- Ein `connect` hinter einer eigenen Hilfsfunktion oder einem Makro (`MY_CONNECT(a, b)`) wird nicht
  als `connect` erkannt.
- Signale externer Klassen (`QTimer::timeout`) sind keine Elemente im Graphen und können darum nicht
  Ziel einer Kante sein.

---

## 7. Was doxygen grundsätzlich nicht liefert

doxygen ist ein Dokumentations-Werkzeug, kein Compiler. Es liest den Code ohne Include-Pfade und ohne
Präprozessor-Kontext und löst Namen so gut auf, wie es ohne Typprüfung geht. Daraus folgen Lücken,
die wir bewusst **nicht** nachbauen – jede einzelne würde ein Stück C++-Compiler erfordern:

| Konstrukt | Was fehlt |
| --- | --- |
| `template<class T> void Notify(T* t) { t->Handle(); }` | Der Aufruf `Handle` – der Typ von `t` ist ein Template-Parameter. |
| `auto p = std::make_unique<Widget>();` | Die Abhängigkeit auf `Widget` – Typen im Rumpf meldet doxygen nicht, nur Member. |
| `static_cast<Widget*>(x)`, `Foo<Bar>` im Rumpf | dito |
| Überladungen `Handle(int)` / `Handle(Msg)` | doxygen wählt nach Name, nicht nach Argumenttyp; manchmal die falsche Überladung. |
| Funktionszeiger, `std::function`, Registrierung über Lambdas | Wer am Ende aufgerufen wird. |
| Makros, die Code erzeugen | Was das Makro erzeugt. |
| Gleichnamige Funktionen | doxygen ordnet einen Aufruf manchmal einer völlig fremden Funktion gleichen Namens zu. Eine solche Funktion sammelt dann zehntausende eingehende `Calls` – ein „Hub“, den man beim Erkunden ausblendet. |

Wer das exakt braucht, braucht ein echtes Compiler-Frontend (Clang mit `compile_commands.json`). Das
wäre ein eigener Importer, analog zum Dart-Import – kein Ausbau dieses Codes.

---

## 8. Der Weg über Linux

`CSharpCodeAnalyst.Linux` (`DoxygenExportCommand`) ruft **dieselben** zwei Klassen auf wie die
Anwendung – `DoxygenRunner` und `DoxygenXmlConverter` – und schreibt den Graphen mit
`CodeGraphSerializer` im Plain-Text-Format. Es gibt also keinen zweiten Converter, der auseinanderlaufen
könnte.

Die einzige Besonderheit: Der Projektname wird unverändert übernommen, ist aber der Name der Wurzel.
Ein Verzeichnis „My Project“ käme über das Plain-Text-Format als „My“ zurück. Deshalb entfernt
`ToPlainTextName` die Leerzeichen – mit derselben Regel wie `Sanitize`.

Das Tool referenziert weder Roslyn noch WPF. Das ist die Voraussetzung dafür, dass es als eine
einzige, selbstenthaltene Datei ausgeliefert werden kann (Roslyns `MSBuildWorkspace` sucht Dateien
neben seinen DLLs und funktioniert in einem Single-File-Bundle nicht).

---

## 9. Tests

Fast alle Tests brauchen **kein doxygen**: Sie schreiben handgekürzte XML-Dateien – Kopien dessen,
was doxygen wirklich ausgibt – in ein temporäres Verzeichnis und konvertieren sie. So laufen sie auf
dem Build-Server, und man sieht im Test genau, welches XML zu welcher Kante führt.

| Test (in `Tests/UnitTests/`) | Was er festhält |
| --- | --- |
| `Import/DoxygenXmlConverterTests` | Hierarchie, `global`-Namespace, `Sanitize`, Deduplizierung über Datei-Compounds, Grundregel der Kanten, Zählung externer Referenzen |
| `Import/DoxygenDirectoryHierarchyTests` | Directories-Modus: Ordner als Namespaces, innere Typen, `global`, absolute Pfade, gleiche Kanten wie im Declared-Modus |
| `Import/DoxygenNamespaceCollisionTests` | Zwei Compounds auf demselben Pfad (4.2) |
| `Import/DoxygenMemberRoleTests` | Konstruktor/Destruktor-Erkennung, Templates, freie Funktion gleichen Namens |
| `Import/DoxygenOverrideTests` | `Overrides` vs. `Implements`, externe Basis, Aufrufsuche über virtuelle Aufrufe |
| `Import/DoxygenQtSignalSlotTests` | `emit`, `connect`, `disconnect`, Slot ohne `Calls`, Fallback ohne Quelltext; dazu Scanner-Tests (Kommentare, Makros, mehrzeiliges `connect`, Lambdas) |
| `Import/DoxygenJavaXmlConverterTests` | Java-Pakete, Java-Enums, leere Pakete |
| `Import/DoxygenRunnerTests` | `[Explicit]` – der einzige Test mit echtem doxygen (Doxyfile, Prozessstart, Exit-Code) |
| `Linux/LinuxDoxygenCommandTests` | Das Linux-Tool mit vorbereitetem XML statt doxygen |

Die Qt-Tests schreiben zusätzlich eine `.cpp`-Datei und zeigen mit `bodyfile`/`bodystart`/`bodyend`
darauf – so wird auch das Nachlesen des Quelltexts getestet.

**Neues Verhalten testen:** doxygen einmal von Hand über ein winziges Beispiel laufen lassen
(`-work-dir:` beim Linux-Tool behält die XML), die relevanten Ausschnitte in einen Test kopieren,
kürzen, Erwartung als Kanten-Set formulieren.

---

## 10. Wo ändere ich was?

| Ich will … | Stelle |
| --- | --- |
| eine doxygen-Option ändern, Dateien ausschließen | `DoxygenRunner.CreateDoxyfile` |
| eine weitere `memberdef`-Art abbilden | `MemberKindMap` |
| eine neue Kantenart aus dem XML ableiten | `AddMemberRelationships` |
| die Grundregel Calls/Uses ändern | `ClassifyReference` |
| die Hierarchie anders bilden | `CreateType`, `ResolveDirectoryNamespace`, `EnsureNamespaceChain` |
| Konstruktoren anders erkennen | `DetermineMemberRole` |
| weitere Qt-Konstrukte im Text erkennen | `QtSignalSlotScanner` (nur *benennen*) + `AddSignalSlotRelationships` (*auflösen*) |
| den Ablauf in der Anwendung ändern (Dialog, Fortschritt) | `CSharpCodeAnalyst.Importers/Doxygen/DoxygenImporter` |
| das Linux-Tool ändern | `CSharpCodeAnalyst.Linux/DoxygenExportCommand` |

Bei jeder Änderung der Abbildung: Abschnitt in [other-languages.md](../other-languages.md)
aktualisieren und dieses Dokument nachziehen. Und eine Regel, die sich bewährt hat: **Quelltext darf
nur benennen, auflösen tut doxygen.** Solange jeder aus dem Text gelesene Name gegen die Referenzen
desselben Rumpfs aufgelöst wird, kann eine Erweiterung den Graphen nur unvollständiger, nie falsch
machen.

---

## Anhang: Python und Java

Derselbe Converter, mit drei Unterschieden:

- `DoxygenRunner` setzt andere `FILE_PATTERNS` und `EXCLUDE_PATTERNS` (virtuelle Umgebungen bzw.
  Build-Verzeichnisse).
- Java-Pakete und Python-Module kommen als `::`-getrennte Namespace-Compounds – dieselbe Logik wie
  C++-Namespaces.
- Ein Java-`enum` ist ein eigener Compound (`kind="enum"`) mit Membern, deshalb steht `enum` in
  `TypeKinds`. In C++ ist ein Enum ein Member seines Scopes.

Die Konstruktor-Regel kennt zusätzlich Pythons `__init__`/`__del__`. Die Qt-Logik greift nur, wenn
ein Signal im Spiel ist, also in Python und Java nie.
