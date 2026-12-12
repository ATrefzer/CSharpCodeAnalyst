# Ideen Visualisierung

[TOC]

Das ist eine richtig spannende Frage – gerade weil du mit `CSharpCodeAnalyst` schon eine sehr starke Datenbasis hast (kompletter Hierarchie-Graph, SCC-Zyklen, Metriken, Architectural Rules, Git-History) und durch WebView2 ([WebGraph](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst/Features/WebGraph)) sowie [TreeMap](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst.TreeMap) technisch kaum eingeschränkt bist.

Bevor wir Alternativen suchen, lohnt ein kurzer Blick darauf, **warum** die ExplorerView so gut funktioniert – und warum man mit einer DSM oft nicht warm wird:

* **Warum DSM oft sperrig bleibt:** Man muss permanent im Kopf übersetzen (*„Zeile = Provider, Spalte = Consumer – oder umgekehrt?“*), jedes Element existiert doppelt (Zeile + Spalte), 90 % der Fläche sind leer, und echte Aufruf-/Abhängigkeitsketten (`A → B → C`) lassen sich nur mühsam ablesen.
* **Was die ExplorerView im Kern stark macht:**
  1. **Stabile Geometrie:** Hierarchie und Abhängigkeiten kämpfen nicht um denselben 2D-Raum (kein herumspringendes Force-Layout wie bei Node-Link-Graphen).
  2. **Klare Leserichtung (Levelization):** Top-down-Abhängigkeiten sind „normal“, Rückwärtskanten stechen sofort als Zyklen oder Layer-Verstöße heraus.
  3. **Progressive Disclosure:** Man klappt Ebenen auf/zu und Kanten aggregieren automatisch mit.

Wenn man genau diese *Wirkprinzipien* mitnimmt, ohne die ExplorerView nachzubauen, ergeben sich einige sehr eigenständige Konzepte:

---

### 1. Die „3-Spalten Dependency Lens“ (Fokus-Kontext-Fluss)
Statt zu versuchen, das *gesamte* System gleichzeitig mit allen Kanten zu zeichnen, nutzt diese View das **Miller-Columns / Alluvial-Prinzip**:

```text
  INCOMING (Wer nutzt mich?)        FOKUS (Hierarchie-Baum)         OUTGOING (Was nutze ich?)
 ┌─────────────────────────┐      ┌─────────────────────────┐      ┌─────────────────────────┐
 │ App.Controllers     (8) │──┐   │ ▾ OrderService          │   ┌──│ Domain.Order       (12) │
 │ App.BackgroundJobs  (2) │──┼──►│   ├─ ProcessOrder()     │───┼─►│ Infra.PaymentApi    (4) │
 │ ⟳ Domain.Order      (1) │──┘   │   └─ Validate()         │   └──│ Common.Logging      (9) │
 └─────────────────────────┘      └─────────────────────────┘      └─────────────────────────┘
```

* **Wie es funktioniert:**
  * In der **Mitte** steht dein stabiler, aufklappbarer Code-Baum (Assembly → Namespace → Typ → Member) mit dezenten Inline-Indikatoren (Fan-In/Fan-Out-Balken, Zyklus-Marker).
  * **Links** erscheinen alle *Incoming*-Abhängigkeiten des selektierten Elements (oder seiner aufgeklappten Kinder), **rechts** alle *Outgoing*-Abhängigkeiten – verbunden durch sanfte, gewichtete Bézier-Bänder.
  * Klick auf ein Element links oder rechts „surft“ es sanft in die Mitte (mit Breadcrumb-Verlauf).
* **Warum das stark ist:**
  * **Zyklen springen ins Auge:** Wenn `Domain.Order` gleichzeitig links *und* rechts auftaucht, sieht man den Zyklus sofort ohne eine einzige Matrix-Zelle zu entschlüsseln (man kann gegenseitige Abhängigkeiten farblich markieren).
  * Skaliert mühelos auf 10.000+ Typen, komplett ohne Spaghetti und ohne Einarbeitungszeit.
  * Ideal für die tägliche Frage: *„Wer hängt an mir, wovon hänge ich ab, und was passiert, wenn ich hier aufräume?“*
* **Grenze:** Eher eine **Navigations- und Analyse-View** als eine „Vogelperspektive über die Gesamtarchitektur“.

---

### 2. Hierarchical Edge Bundling (Architektur-Ring / Chord-Hybride)
Eine der schönsten und untergenutzten Visualisierungen für Software-Architektur (klassisches Holten-Verfahren):

* **Wie es funktioniert:**
  * Die gesamte Code-Hierarchie (Assemblies → Namespaces → Typen) liegt als mehrschichtiger **Ring** außen herum (wie ein Sunburst-Rand).
  * Alle Abhängigkeiten laufen als **gebündelte Bézier-Kurven** durch die Mitte des Kreises. Kanten zwischen denselben Namespaces/Assemblies schmiegen sich zu dicken „Autobahnen“ zusammen.
  * **Richtung:** Durch einen Farbverlauf entlang der Linie (z.B. Cyan = Consumer → Orange = Provider) oder eine klare Asymmetrie (Startpunkt vs. Pfeilspitze). Zyklen oder Regelverletzungen glühen rot.
  * **Interaktion:** Im Ruhezustand sieht man die „Makro-Anatomie“ des Systems (saubere Bündel vs. chaotisches Wollknäuel). Beim Hover/Klick auf ein Segment dimmt alles andere auf 10 % weg und nur die eigenen Ein-/Ausgänge leuchten auf.
* **Warum das stark ist:**
  * Echte **Vogelperspektive** auf sehr große Systeme auf einem einzigen Bildschirm.
  * Ungewollte Querverbindungen (*„Warum funkt das UI-Projekt quer durch den Kreis in die DB-Schicht?“*) sind visuell sofort offensichtlich.
  * Sieht unverwechselbar aus und ist in WebView2 (SVG/Canvas + D3) relativ dankbar umzusetzen.
* **Grenze:** Schichten (Layering oben/unten) sind im Kreis schwerer ablesbar als in einer linearen Anordnung; bei sehr vielen Blättern werden die Labels am Rand eng (lässt sich durch Drill-Down / Zoom in einzelne Sektoren lösen).

---

### 3. Levelized Architecture Flow (Schichten-Sankey mit Rücklauf-Schleifen)
Wenn dir das **Layering-Gefühl** der ExplorerView wichtig ist, aber in einem ganz anderen visuellen Paradigma:

```text
  Layer 0 (Top)        Layer 1 (App)         Layer 2 (Domain)       Layer 3 (Core)
 ┌────────────┐       ┌──────────────┐       ┌──────────────┐       ┌────────────┐
 │    CLI     │══════►│ Orchestrator │══════►│   Services   │══════►│   Common   │
 └────────────┘       └──────┬───────┘       └──────┬───────┘       └────────────┘
                             │                      │
                             └◄══════ Zyklus ═══════┘  (rot, oben/unten zurücklaufend)
```

* **Wie es funktioniert:**
  * Du berechnest aus deinem Graphen die **topologischen Ebenen (Levelization)** auf Basis der SCC-Kondensation (also ohnehin schon nah an eurer Zyklus-Analyse).
  * Jede Ebene ist eine **vertikale Spalte** (oder horizontale Swimlane) von links (High-Level / Entry Points) nach rechts (Low-Level / Fundamente).
  * Abhängigkeiten fließen als **Sankey-Bänder** (Breite = Anzahl Referenzen). Alles, was sauber von links nach rechts fließt, ist grau/blau. **Rückwärts-Kanten** (Feedback Arcs / Zyklen) und **Architektur-Regelverletzungen** laufen als rote Bögen oberhalb/unterhalb gegen den Strom.
  * Doppelklick auf einen Knoten klappt ihn in seine Kinder (z.B. Assembly → Namespaces) auf und berechnet den Fluss live neu.
* **Warum das stark ist:**
  * Macht **Architektur-Schichten und Layer-Verstöße** sofort fühlbar – viel intuitiver als eine DSM, aber mit derselben analytischen Schärfe.
  * Verbindet sich hervorragend mit euren [ArchitecturalRules](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst.ArchitecturalRules): Man sieht buchstäblich, wo der Fluss die erlaubte Richtung bricht.
* **Grenze:** Wenn eine Codebase einen riesigen „Big Ball of Mud“ (eine SCC mit 80 % aller Klassen) hat, kollabiert die Levelization erst einmal in eine einzige fette Spalte – dort braucht man dann ein Minimum-Feedback-Arc-Set oder manuelles Gruppieren nach Namespace/Assembly.

---

### 4. Heatmap-Icicle / Treemap mit „Blast-Radius“-Modus (Graph ohne Linien-Salat!)
Ein radikal anderer Ansatz: **Was, wenn man Kanten gar nicht immer als Linien zeichnet, sondern über Farbe codiert?**

* **Wie es funktioniert:**
  * Du zeigst die gesamte Codebase als **Icicle Plot** (wie ein Flamegraph von oben nach unten: Assembly → Namespace → Klasse) oder **Treemap** (ihr habt ja bereits [CSharpCodeAnalyst.TreeMap](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst.TreeMap)!). Fläche = LOC oder Anzahl Typen.
  * **Ohne Selektion:** Farbcodierung nach Metrik (z.B. Zyklizität, Instabilität, oder Git-Hotspots aus [History](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst.History)).
  * **Bei Klick auf ein Element X („Radar / Blast-Radius“):**
    * Alle **direkten Consumer** (Abstand 1) leuchten dunkelblau, **transitive Consumer** (Abstand 2, 3...) werden stufenweise heller.
    * Alle **Provider** leuchten in Grüntönen.
    * Alles im **selben Zyklus** leuchtet rot/orange.
    * Unbeteiligter Code wird neutral grau.
  * Optional werden *nur* für den gerade gehoverten Block dezente Verbindungslinien eingeblendet.
* **Warum das stark ist:**
  * Löst das Kanten-Überkreuzungs-Problem **vollständig**, egal wie riesig die Codebase ist.
  * Beantwortet sofort eine Frage, die fast kein anderes Tool gut zeigt: **„Welcher *Anteil* meiner Codebase ist betroffen, wenn ich dieses Modul ändere?“** (Transitiver Blast Radius inkl. Größenverhältnis!).
  * Passt extrem gut zu deiner bestehenden `TreeMap`- und `History`-Infrastruktur.
* **Grenze:** Man sieht direkte 1:1-Pfade nicht auf einen Blick (außer man kombiniert es mit optionalen Overlay-Pfeilen beim Hover).

---

### 5. „Dependency Compass / Ego-Radar“ (Konzentrische Distanz-Ringe)
Speziell für die **Tiefenanalyse einzelner Problem-Klassen** (God Classes, zentrale Knoten in Zyklen):

* **Wie es funktioniert:**
  * Das gewählte Element sitzt im **Zentrum**.
  * Konzentrische Ringe zeigen die **Graph-Distanz** (Ring 1 = direkt verbunden, Ring 2 = 2 Hops entfernt, Ring 3 = 3 Hops ...).
  * **Linke Hälfte:** Incoming (Wer hängt davon ab?) – **Rechte Hälfte:** Outgoing (Wovon hängt es ab?) – **Sektor ganz oben/unten:** Bidirektional / Zyklus!
* **Warum das stark ist:**
  * Unglaublich klar für *„Wie tief ist diese Klasse wirklich ins System verwurzelt?“* und für Refactoring-Entscheidungen (*„Wenn ich diese 3 Kanten auf Ring 1 kappe, fallen 40 Elemente auf Ring 2+ weg“*).
  * Spielt perfekt mit eurer **Refactoring-Simulation** zusammen!

---

### Kurzer Vergleich nach Anwendungsfall

| Wenn du vor allem willst …                                 | Dann passt am besten …                                       |
| :--------------------------------------------------------- | :----------------------------------------------------------- |
| **Gesamtüberblick / Makro-Struktur** einer großen Codebase | **Hierarchical Edge Bundling** oder **Heatmap-Icicle / Treemap** |
| **Schichten, Richtung & Zyklen** sauber sehen (DSM-Ersatz) | **Levelized Architecture Flow (Sankey)**                     |
| **Schnell & stressfrei durch große Codebasen navigieren**  | **3-Spalten Dependency Lens**                                |
| **Impact / Blast Radius** vor Refactorings abschätzen      | **Heatmap-Icicle / Treemap** oder **Ego-Radar**              |

---

### Mein Favorit als „Gegenentwurf“ zur ExplorerView & DSM
Wenn ich für `CSharpCodeAnalyst` zwei Ideen kombinieren müsste, die sich **maximal eigenständig** anfühlen und die Lücke zwischen deinem Cytoscape-Canvas (Detailarbeit bis ~200 Elemente) und der DSM schließen:

1. **Die „3-Spalten Dependency Lens“** für das tägliche Arbeiten – extrem ergonomisch, Null Lernkurve, löst genau das DSM-Frust-Problem.
2. **Heatmap-Icicle / Treemap mit Blast-Radius** (oder **Levelized Sankey**) als Makro-Übersicht für die gesamte Solution.

In welche Richtung geht dein Bauchgefühl – suchst du eher den **Gesamtüberblick über eine große Solution** (Makro-Ebene, wo der Cytoscape-Graph an die 200-Elemente-Grenze stößt), oder eine **bessere tägliche Navigations-/Zyklus-Analyse-View**? Und wenn dich eine der Ideen reizt, können wir sie gerne detailliert durchdenken oder sogar einen kleinen klickbaren HTML/SVG-Prototyp bauen, um mal ein Gefühl dafür zu bekommen!



Das ändert den Blickwinkel komplett – und macht das Problem viel greifbarer!

Bei Zyklen betreibt man **Chirurgie** (man isoliert einen Knotenpunkt und schält weg – da ist dein interaktiver Cytoscape-Graph mit Fokus + Galerie tatsächlich unschlagbar).  
Bei einer **fremden Codebase ab `UI xyz`** betreibt man dagegen **Kartografie**: Man will zwei Fragen gleichzeitig beantworten, ohne von 200 Kanten erschlagen zu werden:

1. **Makro („Wo bin ich überhaupt?“):** Welchen Teil dieses fremden Systems berührt `UI xyz` eigentlich – und was kann ich komplett ignorieren?
2. **Mikro („Wie ist die Story dahinter?“):** Wenn es bei `UI xyz` losgeht, wie fließt es Schritt für Schritt durch die Anwendung (inkl. Interfaces/Implementierungen), ohne dass mir der Graph bei Hop 2 um die Ohren fliegt?

Genau für dieses Szenario gibt es drei sehr eigenständige Darstellungen, die deutlich besser passen als sowohl eine DSM als auch ein klassischer Force-Graph:

---

### 1. Der „Feature-U-Bahn-Plan“ (2D-Swimlanes: Schicht × Tiefe ab `UI xyz`)
Das Hauptproblem normaler Graphen beim Onboarding ist, dass **X und Y keine feste Bedeutung** haben. Hier bekommen beide Achsen eine glasklare Semantik:

* **Y-Achse (horizontale Bahnen / Swimlanes):** Die großen Bereiche der Codebase (Assemblies oder Top-Level-Namespaces, automatisch geordnet von „oben / Entry Points“ nach „unten / Infrastruktur“).
* **X-Achse (Spalten von links nach rechts):** Die **Entfernung (Hops) von `UI xyz`** (Hop 0 = `UI xyz`, Hop 1 = direkte Abhängigkeiten, Hop 2 = nächste Stufe ...).

```text
                Hop 0            Hop 1                 Hop 2                   Hop 3
  [UI]        ● OrderDialog ──┐
                              ▼
  [App]                       ● OrderViewModel ──┬──► ● CheckoutWorkflow ──┐
                                                 │                         ▼
  [Domain]                                       └──► ● OrderEntity        ● PricingService
                                                        │
  [Data]                                                ▼
                                                      ● OrderRepository ──► ● AppDbContext
```

* **Warum das beim Einarbeiten extrem hilft:**
  * Man liest das Feature **wie eine Geschichte von links nach rechts** – und sieht gleichzeitig an der Y-Position sofort, **in welchem Modul** man gerade ist.
  * Architektur-Ausreißer fallen sofort auf: Wenn eine Linie von `[Data]` plötzlich wieder nach `[App]` hochspringt oder `UI` direkt auf `[Data]` schießt, sieht man das visuell sofort.
  * Man steuert die Tiefe einfach per **Hop-Regler (1..N)** und kann per Klick einzelne Knoten „anpinnen“ oder „ausblenden“ (z.B. einen Zweig zuklappen, der für die Aufgabe egal ist).
  * Komplett anders als ExplorerView – aber genauso ruhig, geordnet und reproduzierbar.

---

### 2. Die „Codebase-Landkarte mit Scheinwerfer“ (Macro-Map + Hop-Welle)
Wenn man ab `UI xyz` nur blind Kanten folgt, läuft man mit der Taschenlampe durch ein dunkles Haus und verliert das Gefühl für das Ganze. Hier dreht man es um:

* **Die Basis:** Die gesamte fremde Solution liegt als **stabile, flächenproportionale Landkarte** vor dir – als **Icicle-Chart** (oben Assemblies → darunter Namespaces → darunter Typen) oder als **Treemap** (die du mit [CSharpCodeAnalyst.TreeMap](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst.TreeMap) ja schon im Haus hast!).
* **Der Scheinwerfer ab `UI xyz`:**
  * Du wählst `UI xyz` als Startpunkt. Sofort färbt sich die Karte nach **Erreichbarkeit (Hop-Distanz)**:
    * **Hop 1** = sattes Blau, **Hop 2** = mittleres Blau, **Hop 3** = hellblau, **unerreichbar** = ausgegraut.
    * Optional umschaltbar auf **Rückwärts-Scheinwerfer** (*„Wer erreicht überhaupt `UI xyz`?“*).
  * Mit einem **Tiefe-Slider** kannst du die Welle Schritt für Schritt durch die fremde Codebase fließen sehen.
* **Kanten nur auf Abruf (Null Linien-Salat):**
  * Im Ruhezustand siehst du *keine einzige Kante* – nur die erleuchteten Gebiete.
  * Fährst du mit der Maus über irgendeine beleuchtete Klasse (z.B. plötzlich etwas im Modul `Inventory`), zeichnet die View **genau den kürzesten Pfad** von `UI xyz` dorthin als einzelne klare Linie über die Karte!
* **Warum das beim Einarbeiten extrem hilft:**
  * Du erkennst in **10 Sekunden**, welche 15 % der Codebase für deine Aufgabe relevant sind und welche 85 % du komplett ignorieren kannst.
  * Du findest sofort **„Brücken-Klassen“**: Wenn bei Hop 2 plötzlich ein völlig unerwartetes Modul aufleuchtet, reicht ein Hover und du siehst sofort, über welche eine Klasse das passiert.

---

### 3. „Expanding Trace Columns“ (Miller-Columns für Graphen)
Noch nüchterner, extrem schnell und ideal, wenn eine Codebase **riesig** ist und man sich gezielt durchhangeln will (wie der macOS-Finder in Spaltenansicht, nur mit Verbindungslinien):

```text
  Start (Hop 0)         Hop 1 (aus UI xyz)         Hop 2 (aus OrderVM)        Hop 3
 ┌──────────────┐      ┌────────────────────┐     ┌────────────────────┐     ┌──────────────────┐
 │ ● UI xyz     │─────►│ ▸ OrderViewModel ◄ │────►│ ▸ IOrderService    │────►│ OrderService (*) │
 │              │   ┌─►│   OrderDto         │  ┌─►│   PriceCalculator  │     │   ├─ OrderRepo   │
 │              │   │  │ ⊞ 6 Utilities ...  │  │  │ ⊞ 4 Utilities ...  │     │   └─ Mailer      │
 └──────────────┘   │  └────────────────────┘  │  └────────────────────┘     └──────────────────┘
                    └──────────────────────────┘
```

* **Wie es funktioniert:**
  * Du startest links mit `UI xyz` (oder mehreren Einstiegspunkten).
  * Rechts daneben stehen die direkten Nachbarn – **gruppiert nach Namespace/Rolle**.
  * Klickst du einen (oder mehrere mit Strg) an, öffnet sich die nächste Spalte. Feine Linien verbinden die ausgewählten Einträge von Spalte zu Spalte.
  * Alles, was du nicht anklickst, explodiert dir nie ins Gesicht.
  * **Übergabe an deinen bestehenden Graph:** Alles, was du dir hier als „relevanten Pfad“ zusammengeklickt hast, lässt sich mit einem Button **„In Code Explorer übernehmen“** auf deinen Cytoscape-Canvas werfen und in der Galerie sichern!

---

### Zwei kleine „Geheimwaffen“, die bei fremden Codebasen den größten Unterschied machen
Egal welche der drei Views man baut – beim Erkunden ab `UI xyz` stolpert man in C# fast immer über dieselben zwei Stolpersteine, die du mit deinem `CodeGraph` direkt elegant entschärfen könntest:

1. **Automatisches „Utility-Rauschen“ wegfalten:**  
   Bei Hop 1–2 kleben fast immer `ILogger`, `Guard`, `Constants`, `Result<T>` oder Basis-Klassen dran und machen 60 % des Bildes aus. Über den **Fan-In (In-Degree)** kannst du High-Fan-In-Typen (z.B. oberste 5 % der Solution) automatisch in eine kleine einklappbare Zeile (*„+ 7 gemeinsame Utilities“*) bündeln – per Klick aufklappbar, aber standardmäßig nicht im Weg.
2. **Interface-Durchstich („Jump to Implementation“):**  
   In typischen C#-Codebasen landet man bei Hop 1 oder 2 ständig auf `IOrderService` (Sackgasse im statischen Call-Graph). Wenn eine Exploration-View an einem Interface direkt die konkrete(n) Implementierung(en) mit anbietet (als gestrichelte Brücke `IOrderService ⇢ OrderService`), reißt der rote Faden ab `UI xyz` nie ab.

---

### Mein Bauchgefühl für deinen konkreten Use Case
Die Kombination aus **Idee 2 (Landkarte + Hop-Scheinwerfer)** und **Idee 1 (U-Bahn-Plan)** oder **Idee 3 (Trace Columns)** wäre ein echtes Alleinstellungsmerkmal – denn fast kein Architektur-Tool trennt sauber zwischen *„Wo im Haus leuchtet mein Feature?“* und *„Wie fließt der Weg von Raum zu Raum?“*.

Welche der drei Richtungen (U-Bahn-Swimlanes, Landkarte mit Scheinwerfer, oder Trace Columns) spricht dich spontan am meisten an – oder fehlt dir bei deinem typischen Onboarding-Ablauf noch ein ganz bestimmter Schritt?