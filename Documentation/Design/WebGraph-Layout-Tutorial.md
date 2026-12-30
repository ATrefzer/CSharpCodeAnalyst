# WebGraph & Layout-Mechaniken – Das „Endlich verstehen“-Tutorial

Dieses Tutorial erklärt Schritt für Schritt und ohne Vorwissen in Cytoscape.js, was zwischen C# (`WebGraphControl`) und JavaScript (`app.js`) passiert, sobald du im Code Explorer klickst, aufklappst, löschst oder eine Cycle-Group öffnest.

**Ziel:** Nach dem Lesen kannst du bei jeder Aktion **vorhersagen**, was auf dem Bildschirm passiert – und weißt genau, an welcher Stellschraube du drehen müsstest, wenn dir ein Verhalten nicht gefällt.

---

## 1. Das große Bild: Wer weiß eigentlich was?

Der wichtigste Schlüssel zum Verständnis ist die strikte Aufgabenteilung zwischen C# und JavaScript:

```mermaid
flowchart LR
    subgraph CS["C# (WPF)"]
        State["GraphViewState\n(Knoten, Kanten,\nCollapsed, Selektion)"]
        Ctrl["WebGraphControl\n(Debounce, IsVisible,\nFocus/Reset-Flags)"]
    end

    subgraph JS["WebView2 (JavaScript / Cytoscape.js)"]
        Cy["Cytoscape-Instanz (cy)\n(x/y-Positionen,\nPan, Zoom, Rendering)"]
        Alg["Layout-Algorithmen\n(fcose, elk)"]
    end

    State -- "Changed-Event" --> Ctrl
    Ctrl -- "renderGraph(json, focusId, resetLayout)" --> Cy
    Cy <--> Alg
    Cy -- "postToHost (Klick, Doppelklick, Selektion)" --> Ctrl
```

* **C# kennt KEINE einzige Koordinate.** `GraphViewState` weiß nur *logisch*, welche Code-Elemente auf dem Canvas sind, welche Kanten dazwischen existieren und welche Container zugeklappt sind.
* **JavaScript (Cytoscape `cy`) kennt die komplette Geometrie:** Wo jeder Knoten in `(x, y)` liegt, wie weit gezoomt ist (`zoom`) und wohin die Kamera geschoben ist (`pan`).
* **Merksatz:** Wenn C# „den Graphen ändert“, schickt es immer die komplette aktuelle Liste `{ nodes, edges }` als JSON an `window.renderGraph(...)` in `app.js`. Alles rund um *„Wo bleibt welcher Knoten stehen?“* entscheidet sich in `app.js`.

---

## 2. Zwei mysteriöse C#-Mechaniken erklärt: „Not Visible“ & „Debounce“

Bevor ein Update überhaupt in JavaScript ankommt, passiert in `WebGraphControl.xaml.cs` etwas Wichtiges.

### 2.1 Warum nicht gerendert wird, wenn der Tab unsichtbar ist (`IsVisible == false`)

Stell dir vor, du bist gerade im **Cycles-Tab** und doppelklickst eine Cycle-Group. In dem Moment ist der **Code-Explorer-Tab (WebView)** gar nicht sichtbar.

* **Das Problem:** Ein unsichtbares WPF-Element (und damit das HTML-`<div id="cy">` darin) hat die Größe **`0 × 0 Pixel`**.
* Wenn Cytoscape in ein `0 × 0`-Fenster hineinlayoutet und `fit: true` („mach den Graphen so groß wie das Fenster“) ausführt, rechnet es gegen Breite `0` und Höhe `0` → das Ergebnis ist komplett kaputt (Zoom bricht zusammen, Minimap misst `0×0`, `fcose` weiß nicht wohin).
* **Die Lösung in `WebGraphControl.xaml.cs`:**
  * Kommt ein `Changed`-Event, während `IsVisible == false` ist, rendert C# **nicht**, sondern setzt nur ein Merk-Fähnchen: **`_pendingRender = true`**.
  * Sobald WPF auf den Code-Explorer-Tab umschaltet, feuert `OnIsVisibleChanged`. Jetzt hat das WebView seine echte Größe (z. B. `1200 × 800 px`), sieht `_pendingRender == true` und ruft **einmal** `RenderCurrentGraph()` auf.

> **Wichtige Folge für das Verständnis:**
> Wenn C# *mehrere* Änderungen macht, während der Tab unsichtbar ist – z. B. bei `ImportCycleGroup`: erst `_state.Clear()`, dann `_state.LoadSession(...)` – bekommt JavaScript das `Clear()` **nie zu sehen**. JS sieht nur den alten Graphen (der noch in `cy` liegt) und direkt danach den neuen Graphen.
> Genau deshalb schickt C# bei `Clear()` / `LoadSession()` das explizite Flag **`resetLayout = true`** mit, damit JS weiß: *„Vergiss die alten Positionen, das ist ein komplett neuer Graph!“*

### 2.2 Was macht „Debounce“ (`_renderDebounce`, 120 ms)?

Stell dir eine **Fahrstuhltür** vor:
* Person 1 drückt den Knopf → die Tür wartet 120 ms, bevor sie losfährt.
* Nach 5 ms steigt Person 2 ein → der 120 ms-Timer startet von vorn.
* Erst wenn **120 ms lang Ruhe** ist, fährt der Fahrstuhl einmal los.

**Warum brauchen wir das?**
Manche Aktionen in C# lösen kurz hintereinander mehrere `Changed`-Events aus. Beispiel `OnAddDirectChildren`:
1. `AddToGraph(selected)` → feuert `Changed` (Millisekunde 0)
2. `_state.Expand(codeElement.Id)` → feuert `Changed` (Millisekunde 1)

Ohne Debounce würde Cytoscape zweimal hintereinander den gesamten Graphen neu aufbauen und layouten (einmal mit den neuen Kindern noch versteckt, 1 ms später aufgeklappt). Mit `_renderDebounce` (120 ms) werden beide Events automatisch zu **einem einzigen** `renderGraph()`-Aufruf zusammengefasst.

*(Übrigens: Der gleiche Trick passiert in `app.js` bei `reportSelection()` mit `setTimeout(..., 0)` – wenn du per Auswahlrahmen 20 Knoten auf einmal markierst, feuert Cytoscape 20 einzelne `select`-Events, aber an C# geht genau **eine** gebündelte Nachricht raus.)*

---

## 3. Zwei Koordinatensysteme & das Geheimnis der Container

Um Kamera- und Zoom-Effekte vorherzusagen, brauchst du genau **zwei Konzepte**:

### 3.1 Modell-Koordinaten vs. Bildschirm-Koordinaten

Stell dir vor, dein Graph ist auf einer riesigen **Tischplatte** aufgezeichnet:
* **Modell-Koordinaten (`node.position()`):** Wo ein Knoten fest auf der Tischplatte liegt (z. B. `x = 200, y = 100`). Diese Zahlen ändern sich **nicht**, wenn du mit dem Mausrad zoomst oder die Karte verschiebst.
* **Kamera (`cy.zoom()` und `cy.pan()`):** Deine Lupe über der Tischplatte.
  * `zoom = 1.0` heißt 100 % Originalgröße (`font-size: 11px`).
  * `zoom = 2.0` heißt doppelt so groß.
  * `zoom = 0.5` heißt halb so groß.
  * `pan = { x, y }` ist der Versatz, um wie viele Pixel die Tischplatte verschoben ist.
* **Bildschirm-Koordinaten (`renderedPosition`):** Wo der Knoten tatsächlich auf deinem Monitor landet:
  $$\text{Bildschirm-X} = \text{Modell-X} \cdot \text{zoom} + \text{pan.x}$$

### 3.2 Blattknoten vs. Compound-Container (`:parent`)

Das ist **entscheidend** für das Verständnis von Expand/Collapse:

* **Blattknoten** (Methoden, Felder, oder **eingeklappte** Klassen/Namespaces) haben eine **echte eigene Position** `(x, y)`. Man kann sie verschieben.
* **Aufgeklappte Container (`:parent`)** haben **KEINE eigene Position!** Cytoscape malt einfach automatisch einen Rahmen um alle darin liegenden Kinder.
  * Fragst du `container.position()`, berechnet Cytoscape dir den **geometrischen Mittelpunkt** dieses Rahmens:
    $$\text{Mitte} = \left(\frac{\min X + \max X}{2},\ \frac{\min Y + \max Y}{2}\right)$$
  * Du kannst einen Container nicht unabhängig von seinen Kindern positionieren – bewegst du alle Blattknoten um `(+100, +50)`, wandert der Container automatisch genau um `(+100, +50)` mit.

---

## 4. Die 2 Layout-Algorithmen und was ihre Einstellungen bedeuten

Cytoscape ist nur der **Zeichner**. Die eigentliche Frage *„Welcher Knoten bekommt welches `(x, y)`?“* beantworten die zwei Layout-Plugins in `LAYOUTS` (`app.js`):

### 4.1 `fcose` (Fast Compound Spring Embedder – Feder-/Physik-Modell)

**Wie es denkt:**
Jeder Knoten ist ein kleiner Magnet, der andere Knoten abstößt. Jede Kante ist eine Sprungfeder, die verbundene Knoten zusammenzieht. Container (Klassen, Namespaces) sind elastische Rahmen, die ihre Kinder beisammenhalten. Der Algorithmus simuliert diese Kräfte, bis ein ruhiges Gleichgewicht entsteht.

**Die Einstellungen in `app.js`:**

| Einstellung | Voll-Layout | Inkrementell | Was es bewirkt |
| :--- | :--- | :--- | :--- |
| `randomize` | `true` | **`false`** | **Der wichtigste Schalter!** Bei `true` werden alle Knoten vor der Simulation zufällig durcheinandergewürfelt (daher drehte/spiegelte sich der Graph früher jedes Mal komplett!). Bei `false` startet die Physik **ab den aktuellen Positionen**. |
| `quality` | `"default"` | **`"proof"`** | `"default"` nutzt eine schnelle grobe Vor-Phase + kurze Verfeinerung. Für echtes inkrementelles Verfeinern (`randomize: false`) braucht `fcose` `"proof"` (langsamere Abkühlung, sauberere Konfliktauflösung ohne Überlappungen). |
| `initialEnergyOnIncremental` | *(Standard)* | **`0.25`** | Wie viel „Schwung“ (Temperatur) das Feder-System beim inkrementellen Lauf bekommt (`0.0` = fast eingefroren, `1.0` = darf sich weit bewegen). `0.25` heißt: **Bestehende Knoten weichen nur sanft aus**, während neue Knoten sich ihren Platz suchen. |
| `packComponents` | `true` | **`false`** | Packt unverbundene Teilgraphen kompakt zusammen. Funktioniert laut `fcose` nur bei `randomize: true` sinnvoll – bei inkrementellen Updates würde es isolierte Gruppen umherwerfen, daher `false`. |
| `idealEdgeLength` | `100` | `100` | Gewünschte Kantenlänge (Standard wäre `50`). Größere Werte lockern den Graphen auf. |
| `nodeSeparation` | `75` | `75` | Mindestabstand (in Modell-Pixeln) zwischen zwei Knoten. |
| `nodeDimensionsIncludeLabels` | `true` | `true` | Berücksichtigt die Textbreite der Labels, damit sich Beschriftungen nicht überlappen. |
| `fit` | `false` | `false` | Ob Cytoscape danach selbst die Kamera auf den ganzen Graphen aufzieht. `runLayout()` schaltet das immer ab: Beim Voll-Layout passt es den Graphen erst nach dem Strecken (4.3) ein, mit 30 px Rand. Bei inkrementellen Updates steuern **wir selbst** die Kamera. |

### 4.2 `elk` (`elk-down` / `elk-right` – Eclipse Layout Kernel)

**Wie es denkt:**
Wie ein Organigramm (`algorithm: "layered"`, Sugiyama-Algorithmus):
1. Kantenrichtungen festlegen (Zyklen temporär umdrehen).
2. Jeden Knoten einer Ebene (Layer) zuordnen – bei `DOWN` von oben nach unten, bei `RIGHT` von links nach rechts.
3. Knoten innerhalb jeder Ebene so sortieren, dass sich möglichst wenig Kanten kreuzen.

Dabei ist ELK **echt Container-fähig**: Namespaces, Klassen und Methoden bleiben sauber ineinander verschachtelt, während die Flussrichtung trotzdem durch alle Ebenen hindurch funktioniert.

**Die Einstellungen in `app.js`:**
* `"elk.direction"`: `"DOWN"` oder `"RIGHT"`.
* `"elk.hierarchyHandling": "INCLUDE_CHILDREN"`: Sorgt dafür, dass die gesamte Verschachtelung in *einem* gemeinsamen Schichten-Durchlauf berechnet wird (ohne das ignorieren Kanten zwischen tief verschachtelten Methoden die globale Richtung).
* `"elk.spacing.nodeNode": 50`: Abstand zwischen Knoten derselben Ebene.
* `"elk.layered.spacing.nodeNodeBetweenLayers": 60`: Abstand zwischen den Ebenen.
* `"elk.spacing.edgeNode": 60`: Platz, den ELK zwischen Kanten und Knoten freihält. Das macht den Graphen breiter, auch wenn auf jeder Ebene nur ein Knoten liegt.
* `"elk.layered.nodePlacement.strategy": "NETWORK_SIMPLEX"`: Wie ELK die Knoten innerhalb einer Ebene verteilt. Zusammen mit dem Strecken (4.3) laufen damit am wenigsten Kanten durch fremde Knoten.

**Zwei wichtige Eigenheiten von ELK:**
1. ELK kennt **keinen inkrementellen Modus** – es rechnet bei jedem Aufruf alle Positionen komplett neu.
2. **ELK läuft asynchron** (liefert ein JavaScript-`Promise`, während `fcose` sofort synchron fertig ist). Und `elk.stop()` bricht eine laufende Berechnung nicht wirklich ab!
   * **Deshalb gibt es `renderGeneration` in `app.js`:** Jedes `runLayout()` zählt `renderGeneration` um 1 hoch. Wenn eine ältere ELK-Berechnung verspätet fertig wird, stimmt ihre gespeicherte Nummer `gen` nicht mehr mit `renderGeneration` überein → ihr Ergebnis wird ignoriert.

### 4.3 Auf die Fensterform strecken (`stretchToWindow`)

Die Algorithmen kennen die Form des Fensters nicht. Hängt fast alles voneinander ab, liegt auf jeder Ebene nur ein Knoten, seitlich kaum versetzt. Es entsteht eine schmale Säule mit übereinanderliegenden Kanten.

`stretchToWindow()` vergrößert deshalb nach dem Layout die vorhandenen Abstände auf der Achse, auf der noch Platz ist, höchstens um den Faktor `MAX_STRETCH = 3`. Die Knoten behalten ihre Größe. Weil die andere Achse den Zoom bestimmt, wird dabei auf dem Bildschirm nichts kleiner.

* **Voll-Layout:** wird immer gestreckt, danach in das Fenster eingepasst.
* **Inkrementell mit `elk`:** wird ebenfalls gestreckt, weil ELK alles neu berechnet. Sonst würde der Graph beim Erkunden zwischen schmal und breit springen.
* **Inkrementell mit `fcose`:** wird nicht gestreckt, denn es startet von den schon gestreckten Positionen.

Eine reine Kette (`A → B → C`) bleibt eine Säule: Ihre Knoten liegen genau übereinander, es gibt also keinen seitlichen Abstand zu vergrößern. Das stört nicht, weil sich dort keine Kanten überdecken.

Änderst du die Fenstergröße, passt sich die Form erst beim nächsten Layout an (Taste **`L`**).

---

## 5. Was in `renderGraph()` passiert: Der komplette Entscheidungsbaum

Wenn C# `renderGraph(graph, focusId, resetLayout)` aufruft, läuft immer dieses exakte Programm ab:

```mermaid
flowchart TD
    Start["renderGraph(graph, focusId, resetLayout)"] --> Stop["Laufende Animationen & Layouts stoppen\n(laufende Gleitbewegungen ans Ziel setzen)"]
    Stop --> Empty{"graph.nodes leer?"}
    Empty -- Ja --> Clear["Alles entfernen, fertig"]
    Empty -- Nein --> Fresh{"freshStart?\n(resetLayout == true ODER\nCanvas war vorher leer)"}

    Fresh -- Ja --> RebuildFresh["cy neu befüllen\n(ohne alte Positionen)"]
    RebuildFresh --> FullLayout["Voll-Layout (ins Fenster einpassen)\n+ Zoom deckeln auf max. 3.0\n+ optional focusNode(focusId)"]

    Fresh -- Nein --> Save["Alte Positionen, Parents, Selektion\n& Anker (anchorBefore) in Map sichern"]
    Save --> RebuildMap["cy.elements().remove() + cy.add(elements)\n• Überlebende: alte Position & Selektion\n• Neue Knoten: seedNewPosition()"]

    RebuildMap --> CheckType{"Welche Art Änderung?"}
    CheckType -- "0 Knoten überlebt" --> FullLayout
    CheckType -- "Nur gelöscht, eingeklappt\noder nur Kanten ergänzt" --> NoLayout["GAR KEIN LAYOUT!\nAlles bleibt 100 % stehen."]
    CheckType -- "Neue Knoten, Parent geändert\noder Kanten umgedreht (DataFlow)" --> IncLayout["Inkrementelles Layout\n(fit: false, animate: false;\nfcose mit randomize: false)"]
    IncLayout --> Anchor["applyAnchoredTransition()\n• Alle Knoten auf Anker zurückschieben\n• 280 ms Morphing (bis 150 Knoten)\n• Neue Knoten blau aufleuchten\n• Kamera-Sicherheitsprüfung"]
```

### Warum die `Map`-Technik so gut funktioniert
Obwohl `cy.elements().remove(); cy.add(elements);` alle Elemente neu erstellt, merkt sich `renderGraph` Sekundenbruchteile vorher in `prevPositions` und `prevSelected`:
* Jeder **überlebende Blattknoten** bekommt exakt sein altes `{ x, y }` und seinen `selected`-Zustand direkt wieder mit.
* Ein **frisch eingeklappter Container** (der eben noch `:parent` war und jetzt ein Blatt ist) bekommt automatisch seinen alten Rahmen-Mittelpunkt aus `prevPositions` – und weil kein Re-Layout läuft, schrumpft er exakt an Ort und Stelle zusammen!
* Jeder **neue Knoten** bekommt per `seedNewPosition()` eine Startposition in einem kleinen Fächer (goldener Winkel `2.39996 rad`, damit nie zwei Knoten auf demselben Pixel liegen):
  1. Hat er einen **existierenden Parent** (Container wurde aufgeklappt) → startet im Zentrum dieses Containers.
  2. Sonst → startet rund um den **Ankerknoten** (`anchorBefore.pos`).
  3. Sonst → startet in der aktuellen **Viewport-Mitte**.

---

## 6. Wie das Anker-Pinning für *alle* Layouts funktioniert (`applyAnchoredTransition`)

Hier passiert der eigentliche Trick, durch den auch `elk` (obwohl es intern alles neu berechnet!) deinen Knoten nicht wegschieben:

### Schritt 1: Welcher Knoten ist der Anker?
1. Wenn C# ein `focusId` mitgibt (z. B. bei *Incoming Relationships*, *Expand*, *Collapse*, *Add Parent*) und dieser Knoten vorher schon existierte → **das ist der Anker**.
2. Sonst, wenn genau **1 Knoten selektiert** war und überlebt → **das ist der Anker**.
3. Sonst (z. B. Multi-Selektion) → **Schwerpunkt-Fallback**: Wir nehmen den Durchschnittsversatz aller überlebenden Blattknoten, damit das Gesamtbild nicht abdriftet.

### Schritt 2: Stilles Layout + Zurückschieben vor dem ersten Bild
1. Das Layout läuft mit **`fit: false, animate: false`**. Sobald `layoutstop` feuert, hat das Layout alle neuen Zielkoordinaten berechnet – der Browser hat aber **noch nichts neu gezeichnet** (JavaScript läuft bis zum Ende der Funktion am Stück durch).
2. Wir lesen die neue Position des Ankers `nowEle.position()` und rechnen den Versatz aus:
   $$\Delta x = \text{Anker}_{\text{vorher}}.x - \text{Anker}_{\text{nachher}}.x, \quad \Delta y = \text{Anker}_{\text{vorher}}.y - \text{Anker}_{\text{nachher}}.y$$
3. Wir addieren $(\Delta x, \Delta y)$ zu **jeder** Zielkoordinate aller Blattknoten.
   * **Ergebnis:** Der Anker landet auf dem **exakt gleichen Modellpunkt** – und da `pan` und `zoom` unangetastet bleiben, auf dem **exakt gleichen Bildschirmpixel direkt unter deiner Maus!**

### Schritt 3: Flackerfreies 280 ms-Morphing
* Hat der Graph **≤ 150 Knoten** (`ANIMATE_NODE_LIMIT`):
  * Noch vor dem ersten Frame setzen wir alle Blattknoten synchron auf ihre `startPositions` zurück (überlebende auf ihre alte Position, neue auf ihre Seed-Position nahe dem Anker).
  * Dann startet für jedes Blatt `n.animate({ position: target }, 280ms)`. Die alten Knoten gleiten weich an ihren neuen Platz, die neuen blühen vom Anker her auf, und Cytoscape zieht die Container-Rahmen pro Frame automatisch mit.
* Hat der Graph **> 150 Knoten**:
  * Keine Animation (zu viele gleichzeitige JS-Tweens würden ruckeln) – die verschobenen Zielpositionen werden direkt gesetzt. Der Anker bleibt trotzdem 100 % stehen.
* Alle neuen Knoten bekommen für `900 ms` den blauen Halo `newly-added`.

---

## 7. Das „Mittelpunkt-Phänomen“ beim Expandieren & die Kamera-Regeln

Das ist der wichtigste Abschnitt, um alle Zoom- und Kamera-Reaktionen wirklich **vorhersagen** zu können.

### 7.1 Warum `MAX_AUTO_FIT_ZOOM = 3` existiert
Wenn du eine Cycle-Group öffnest, sind anfangs oft nur 2–4 kleine eingeklappte Knoten da. Ein unbegrenztes Einpassen zieht diese 2 Knoten auf 500–800 % Zoom auf!
* `clampAutoFitZoom()` begrenzt jedes automatische `fit` (Voll-Layout, `L`, `F`, Tab-Wechsel) auf maximal **`3.0` (300 %)**.
* Bei 4 Knoten sieht das groß und knackig aus; bei 1–2 Knoten explodieren sie nicht mehr über den ganzen Monitor.
* **Manuelles Zoomen per Mausrad ist davon nie betroffen.** Dafür gelten eigene Grenzen, siehe 7.4.

### 7.2 Die zwei Kamera-Ausnahmeregeln nach einem inkrementellen Layout

Normalerweise gilt nach `applyAnchoredTransition`: **Kamera (`pan` & `zoom`) wird NICHT angefasst!**
Es gibt genau **zwei Ausnahmen** in [app.js](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst/Features/WebGraph/Web/app.js#L674-L702):

1. **Regel 1 – „Hineingezoomt + Überlauf“ (`cy.zoom() > 1.15` UND mindestens 1 neuer Knoten ragt aus dem Bildschirm):**
   * *Typischer Fall:* Du hast gerade eine kleine Cycle-Group geöffnet (`zoom` ist z. B. `2.5` oder `3.0`) und klappst einen Knoten auf.
   * JS berechnet die Bounding-Box aus `{ Anker + alle neuen Knoten }` und ermittelt das passende `fitZoom`, damit alles hineinpasst.
   * **Achtung – die Untergrenze:** `targetZoom = Math.max(0.8, Math.min(cy.zoom(), fitZoom))` – die Regel zoomt **niemals weiter heraus als `0.8`** und schwenkt auf die **Mitte** dieser Bounding-Box.
2. **Regel 2 – „Anker oder ALLE neuen Knoten unsichtbar“ (sonst, also bei `zoom <= 1.15`):**
   * Wenn der Anker selbst außerhalb des Bildschirms war ODER *kein einziger* der neuen Knoten im sichtbaren Bereich liegt → sanfter Schwenk auf `anchorBefore.pos` mit `Math.max(cy.zoom(), 0.75)`.

### 7.3 Warum man beim Aufklappen eines *riesigen* Knotens mitten im Kanten-Geflecht landen kann

Genau jetzt ergibt dieses Phänomen 100 % Sinn:

```
Vorher (eingeklappt):              Nachher (40 Kinder aufgeklappt):

                                       [Kind 1]  [Kind 2]  [Kind 3]     <-- außerhalb des Monitors!
                                     [Kind 4] \    |    / [Kind 5]
          ┌──────┐                              \  |  /
          │ Main │  <-- (500, 300)        ┌──────\─┼─/──────┐
          └──────┘                        │  Dein Monitor:  │  <-- Mitte (500, 300):
                                          │  nur kreuzende  │      leerer Raum + Kanten!
                                          │     Kanten!     │
                                          └──────/─┼─\──────┘
                                     [Kind 6] /    |    \ [Kind 7]
                                       [Kind 8]  [Kind 9]  [Kind 10]    <-- außerhalb des Monitors!
```

1. Vor dem Aufklappen war `Main` ein kleiner Kasten bei `(500, 300)`.
2. Nach dem Aufklappen mit 40 Kindern ist `Main` ein riesiger Container (`2000 × 1500 px`). Die Kinder sitzen außen herum, in der **Mitte** kreuzen sich nur Kanten.
3. Das Anchor-Pinning schiebt die **Mitte** des Containers wieder auf `(500, 300)`.
4. Weil Regel 1 den automatischen Zoom-Out bei **`0.8`** (und Regel 2 bei **`0.75`**) abriegelt, bleiben die 40 Knoten außerhalb deines Monitors, und du stehst bei `0.8x` Zoom genau in der leeren Mitte voller Kanten!
5. **Sofort-Vorhersage & Rettung:** Ein Druck auf **`F`** (alles ins Fenster einpassen, ohne Layout zu zerstören) oder **`L`** (komplett neu layouten + einpassen) holt sofort alle 40 Knoten ins Bild.

### 7.4 Zoomen mit Mausrad und Touchpad

`app.js` behandelt das Mausrad selbst und fängt das Ereignis ab, bevor Cytoscape es sieht. Cytoscape rät anhand der ersten vier Radbewegungen, ob eine Maus oder ein Touchpad benutzt wird. Rät es falsch, was bei fein auflösenden Rädern vorkommt, schrumpft der Graph nach wenigen Rasten zu einem Punkt.

* **Gleichmäßig:** Der Zoom hängt nur von der gescrollten Strecke ab. Eine Raste (`WHEEL_NOTCH_PX = 100`) ändert ihn um `WHEEL_ZOOM_PER_NOTCH = 1.05`, egal ob sie als ein Ereignis oder in vielen kleinen ankommt.
* **Touchpad-Pinch:** kommt als Radereignis mit gesetztem Strg und sehr kleinen Werten an. Strg + echtes Mausrad sieht genauso aus, hat aber viel größere Werte. Deshalb zählt ein Ereignis mit Strg höchstens als eine Raste (`PINCH_MAX_NOTCHES`).
* **Untergrenze:** Beim Herauszoomen ist Schluss, wenn der Graph noch etwa das halbe Fenster füllt. Kleine Graphen lassen sich bis `MIN_WHEEL_ZOOM = 0.5` verkleinern.
* **Obergrenze:** `MAX_WHEEL_ZOOM = 10`.
* **Nie aus dem Bild:** Beim Herauszoomen bleibt immer ein Teil des Graphen sichtbar (`keepGraphInView`).

---

## 8. Vorhersage-Spickzettel: „Wenn ich X tue – was passiert?“

| Aktion | Layout-Typ | Kamera / Zoom | Selektion & Feedback |
| :--- | :--- | :--- | :--- |
| **Knoten → Incoming / Outgoing** (Menü oder `↑`/`↓`/`PgUp`/`PgDn`) | Inkrementell (`fcose` sanft, `elk` neu aber auf Anker geschoben) + 280 ms Morphing | Bleibt stehen (Anker exakt unter der Maus); zoomt nur bei `zoom > 1.15` + Überlauf sanft raus | Selektion bleibt erhalten; neue Knoten leuchten 900 ms blau |
| **Doppelklick: Container aufklappen (klein/mittel)** | Inkrementell + 280 ms Morphing (Kinder blühen aus Container-Mitte auf) | Bleibt stehen (oder zoomt bei `zoom > 1.15` sanft raus bis mind. `0.8`) | Container bleibt zentriert, neue Kinder leuchten blau; landet im **Undo** |
| **Doppelklick: Container aufklappen (riesig)** | Inkrementell (ab >150 Knoten ohne Animation) | Zoom bleibt bei mind. `0.75`/`0.8` auf leerer Mitte → **`F`** zeigt alles | Landet im **Undo** |
| **Doppelklick: Container zuklappen** | **Kein Layout!** | Bleibt komplett still | Container schrumpft exakt an seinen alten Mittelpunkt; landet im **Undo** |
| **Knoten / Kante löschen (`Entf`)** | **Kein Layout!** | Bleibt komplett still | Gelöschte verschwinden aus Selektion; Rest bewegt sich 0 px |
| **Complete Relationships** (nur neue Kanten zwischen vorhandenen Knoten) | **Kein Layout!** | Bleibt komplett still | Neue Kanten erscheinen einfach zwischen den stehenden Knoten |
| **Show Data Flow** umschalten (Kanten drehen sich um) | Inkrementell (`edgesReplacedInPlace`) + Morphing | Anker (falls 1 Knoten selektiert) oder Schwerpunkt bleibt stehen | Bei `elk` dreht sich die Flussrichtung sauber um |
| **Flat ↔ Hierarchisch** umschalten | Inkrementell (`parentChanged`) + Morphing | Anker oder Schwerpunkt bleibt stehen | Verschachtelung wird aufgelöst bzw. wiederhergestellt |
| **Cycle-Group doppelklicken** (auch dieselbe nochmal!) | **Voll-Reset** (`resetLayout = true`) | `fit` mit max. `3.0` Zoom, zentriert | Alte Positionen & Selektion werden verworfen |
| **Undo (`Ctrl+Z`)** | Inkrementell (`resetLayout = false`) | Bleibt ruhig (bei Rückgängigmachen eines Add sogar **gar kein Layout!**) | Vorheriger Zustand (inkl. Expand/Collapse) wird ruhig wiederhergestellt |
| **Taste `L`** (oder Ribbon „Layout“) | **Voll-Layout** (`fcose` mit `randomize: true`) | `fit` mit max. `3.0` Zoom | Räumt alles komplett sauber neu auf |
| **Taste `F`** (oder „Recompute size“) | **Kein Layout** | `fit` mit max. `3.0` Zoom | Passt alle vorhandenen Knoten unverändert ins Fenster ein |
| **Taste `M`** | **Kein Layout** | Unverändert | Blendet die Minimap ein/aus (merkt sich Zustand in `localStorage`) |

---

## 9. Alle Stellschrauben auf einen Blick

Wenn sich etwas in der Praxis etwas anders anfühlen soll, sind genau das die Parameter:

| Parameter | Datei | Aktueller Wert | Wirkung beim Ändern |
| :--- | :--- | :--- | :--- |
| `MAX_AUTO_FIT_ZOOM` | `app.js` | `3` | Kleiner (z. B. `2.0`) = kleine Cycle-Groups starten kleiner; größer = noch größer |
| `initialEnergyOnIncremental` | `app.js` | `0.25` | Kleiner (`0.1`) = `fcose` bewegt bestehende Knoten noch weniger; größer (`0.4`) = mehr Aufräumen |
| `TRANSITION_DURATION_MS` | `app.js` | `280` | Dauer des Morphings in Millisekunden (`0` = kein Gleiten) |
| `ANIMATE_NODE_LIMIT` | `app.js` | `150` | Ab dieser Knotenanzahl wird sofort statt animiert positioniert |
| `Math.max(0.8, ...)` in `applyAnchoredTransition` | `app.js` | `0.8` | Untergrenze beim automatischen Herauszoomen; kleiner (z. B. `0.2`) würde auch Riesen-Container komplett einpassen |
| `_renderDebounce` | `WebGraphControl.xaml.cs` | `120 ms` | Wartezeit zum Zusammenfassen schneller C#-Änderungen |
