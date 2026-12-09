# Improvements

Hier ist die gesammelte Übersicht aller noch offenen Punkte — sortiert nach **Exploration-Features**, **UI/UX-Design** und **kleinen Code-/Aufräumpunkten**:

### 1. Exploration & Funktions-Features
1. **Notizen in der Gallery**
   LATER
   - Freitext-Notizen pro gespeichertem Graph-Ausschnitt (`GraphSession.Notes`, in der Projekt-JSON persistiert + mehrzeiliges Feld im `GalleryEditor`), um Architektur-Erkenntnisse oder offene Fragen direkt am jeweiligen Graph festzuhalten.
2. **Optionaler Missing-Neighbor-Indikator auf dem Canvas** *(per Option schaltbar: schnell vs. Komfort)*
   DONE
   - Dezenter Hinweis am Knoten (z. B. `+4`), wie viele direkte Nachbarn aus dem Gesamtmodell noch nicht auf dem Canvas liegen — über einen vorab gebauten Reverse-Adjazenz-Index schnell berechenbar (`< 1 ms`) und jederzeit abschaltbar.
3. **Ausbau der Advanced-Search-Queries**
   LATER
   - Perspektivisch eine kleine **Query-Sprache / eigene gespeicherte Queries** direkt auf dem neuen `ICodeGraphQuery`-Fundament.

---

### 2. UI / UX & visuelles Design
4. **Ruhige Suchfelder mit Placeholder-Text statt `LightYellow`**
   DONE
   - Die Suchfelder in *Tree View*, *Advanced Search* und der *Graph-Suche* (`WebSearchBox`) vereinheitlichen: neutraler heller Hintergrund, dezente Borders/Fokus-Rahmen und hilfreicher Placeholder-Text (z. B. *„Filter elements (e.g. Service type:class)…“*), gebündelt in einer zentralen `Theme.xaml`.
5. **Empty State / Startseite ohne geladenes Projekt**
   NO, die Seite ist nicht weiß, da stehen die shortcuts.
   - Beim Start ohne Solution statt leerem weißem Canvas eine ruhige Startansicht mit Direkt-Buttons (*Import Solution…*, *Load Project…*) und klickbarer Liste der *Recent Projects*.
6. **Visuelle Modernisierung (Vektor-Icons & .NET 10 WPF Fluent Theme)** *(größeres Design-Experiment)*
   NO, gefällt mir so
   - Gemischte Bitmap-Icons schrittweise durch HiDPI-scharfe Vektor-Icons ersetzen und ggf. das in .NET 10 eingebaute WPF-Fluent-Theme (`ThemeMode="Light"` / `"Dark"` / `"System"`) testen (dabei Zusammenspiel mit `RibbonWindow` prüfen).
7. **Canvas-Steuerung weiter straffen** *(optional)*
   LATER, guter Punkt, muss ich diskutieren.
   - Prüfen, ob häufig genutzte Canvas-Optionen (z. B. *Hide*, *Undo* oder *Layout/Highlighting*) zusätzlich direkt in der Canvas-Toolbar sinnvoll wären.

---

### 3. Kleine Aufräum- & Architektur-Punkte

LATER

8. **Hardcodierte Tab-Header in `Strings.resx` ziehen:** `Header="Tree View"` und `Header="Advanced Search"` in [MainWindow.xaml](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst/MainWindow.xaml#L504-L510).
9. **`MainViewModel` schrittweise entschlacken:** [MainViewModel.cs](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst/MainViewModel.cs) (~1.400 Zeilen) bei Gelegenheit nach dem Vorbild von `HistoryViewModel` weiter in kleinere Teil-ViewModels/Services aufteilen (z. B. Export, MCP, Snapshot).
10. *(Bewusst zurückgestellt)* **`RibbonWindow`-Überhang im Maximiert-Modus** oben am Fenstertitel.

Womit möchtest du als Nächstes weitermachen — z. B. **Notizen in der Gallery**, **Missing-Neighbor-Indikator**, **ruhige Suchfelder + Empty State**, oder etwas anderes von der Liste?







# Review - Architectural Rules





Ran list ArchitecturalRules files
Analyzed architectural-rules.md:L1-152
Analyzed Analyzer.cs:L1-384
Analyzed RuleEngine.cs:L1-371
Analyzed RuleParser.cs:L1-240
Analyzed ArchitecturalRulesDialog.xaml:L1-116
Analyzed ArchitecturalRulesDialog.xaml.cs:L1-205
Analyzed ViolationDetailsTemplate.xaml:L1-34
Analyzed PatternMatcher.cs:L1-203
Analyzed Violation.cs:L1-99
Analyzed BaselineGenerator.cs:L1-140
Analyzed RuleCleaner.cs:L1-102
Analyzed RuleBase.cs:L1-28
Analyzed RuleViolationsViewModel.cs:L1-69
Analyzed SarifFormatter.cs:L1-100

Ich habe mir das gesamte Subsystem unter `CSharpCodeAnalyst.Analyzers/ArchitecturalRules` samt [architectural-rules.md](file:///c:/Data/Projects/CSharpCodeAnalyst/Documentation/architectural-rules.md) angeschaut.

**Kurzfazit:** Fachlich und konzeptionell ist das eines der **reifesten und durchdachtesten Features der ganzen Anwendung** — besonders die Semantik, das Baseline-Konzept und die CI/SARIF-Anbindung sind richtig stark. Die eigentlichen Schwachstellen liegen bei **Typsicherheit (`Violation`)**, **Skalierung beim Pattern-Matching**, **verteiltem Regel-Dispatch** und beim **Editor-UX**.

---

### 1. Was richtig stark gelöst ist
- **Durchdachte Regel-Semantik ohne Fußangeln:**
  - Überlappende `RESTRICT`-Regeln werden über ihre aufgelösten Element-Mengen sauber zu disjunkten Partitionen zusammengeführt ([RuleEngine.cs](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst.Analyzers/ArchitecturalRules/RuleEngine.cs#L135-L177)) statt sich gegenseitig auszuhebeln.
  - Tote Patterns erzeugen explizite Warnungen (*„a silently dead rule is worse than none“*).
  - Rückwärtskompatibilität für den synthetischen `global`-Namespace und Generics (`Cache` matcht auch `Cache<T>`, [PatternMatcher.cs](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst.Analyzers/ArchitecturalRules/PatternMatcher.cs#L76-L131)).
- **Praxistauglicher Einführungs-Workflow:**
  - *Generate Rules* → *Accept Baseline* (idempotent; entspannt System-Metriken in-place, rührt Element-Metriken bewusst nicht an, um kein „Repeal“ zu erzeugen) → *Remove Unused Rules* (verhaltensbewahrend: behält `RESTRICT` mit totem Target bewusst bei!) → *Copy Command Line* → **SARIF 2.1.0** mit versioniertem Fingerprint (`codeAnalystFingerprint/v1` in [SarifFormatter.cs](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst.Analyzers/ArchitecturalRules/Sarif/SarifFormatter.cs#L28)).
- **Erweiterbarkeit bei Metrik-Regeln:** Dank `MetricRule` / `CodeElementMetricRule` + `MetricRuleFactories` ([RuleParser.cs](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst.Analyzers/ArchitecturalRules/RuleParser.cs#L72-L77)) lässt sich z. B. `MAXCOMPLEXITY` mit minimalem Aufwand ergänzen.

---

### 2. Architektur- & Code-Verbesserungspotenziale

1. **Performance-Flaschenhals in [PatternMatcher.cs](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst.Analyzers/ArchitecturalRules/PatternMatcher.cs#L76-L95) bei Baselines**
   JA, mache ich aber von Hand
   - `FindByFullName` scannt bei **jedem einzelnen Pattern** linear über alle `codeGraph.Nodes.Values` (inkl. Regex `TypeParameterLists.Replace`).
   - Bei einer realen Baseline mit 300 `ALLOW`-Zeilen (= 600 Patterns) auf einer Solution mit 20.000 Knoten sind das **12 Millionen Knoten-Prüfungen** pro Lauf.
   - **Fix-Idee:** Einmal pro `RuleEngine`-Lauf ein `Dictionary<string, List<CodeElement>>` für exakte und generikfreie `FullName`s aufbauen → $O(N + P)$ statt $O(N \cdot P)$ (leicht 100× schneller).
   
2. **`Violation` als „Fat Union“-Klasse** ([Violation.cs](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst.Analyzers/ArchitecturalRules/Violation.cs#L16-L90))
   JA, mache ich aber von Hand
   - Eine Klasse hält 4 disjunkte Nutzdaten-Felder (`ViolatingRelationships`, `CycleElements`/`CycleName`, `MetricValue`, `ViolatingElements`), von denen immer nur genau eines gefüllt ist.
   - Alle Konsumenten (`BaselineGenerator`, `RuleViolationViewModel`, `ViolationsFormatter`, `SarifFormatter`) müssen per `if`/`is`-Abfragen raten, welche Form vorliegt. Eine kleine Vererbungshierarchie (`DependencyViolation`, `CycleViolation`, `SystemMetricViolation`, `ElementMetricViolation`) wäre deutlich typsicherer.
   
3. **Wissen über Regelarten ist über 5–6 Stellen verstreut**
   JA, mache ich aber von Hand
   - Neue Regeltypen berühren aktuell `RuleParser`, `RuleEngine` (`.OfType<...>()`-Ketten in [L58-L65](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst.Analyzers/ArchitecturalRules/RuleEngine.cs#L58-L65)), `RuleCleaner` ([L68-L100](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst.Analyzers/ArchitecturalRules/RuleCleaner.cs#L68-L100)), `BaselineGenerator` und `SarifFormatter.RuleDescriptions` ([L49-L64](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst.Analyzers/ArchitecturalRules/Sarif/SarifFormatter.cs#L49-L64)).
   - Wenn Metadaten (Keyword, Beschreibung, Baseline-/Cleanup-Verhalten) näher an den Regelklassen selbst liegen, driftet bei Erweiterungen nichts auseinander.
   
4. **UI/CLI-Vermischung in [Analyzer.cs](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst.Analyzers/ArchitecturalRules/Analyzer.cs#L45)**
   DONE
   - Der CLI-Pfad instanziiert denselben WPF-`Analyzer`, weshalb im Konstruktor ein expliziter `Application.Current.CheckAccess()`-Workaround nötig ist. Ein kleiner UI-freier Runner (`RuleParser` + `RuleEngine`) für die CLI würde die beiden Pfade sauber entkoppeln.
   
5. **Parser bricht beim ersten Fehler ab** ([RuleParser.cs](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst.Analyzers/ArchitecturalRules/RuleParser.cs#L116-L119))
   EGAL, vielleicht später. Die Regeldatei ist ja nicht riesig und kann schnell geprüft werden.
   - Bei größeren Regeldateien (oder im CI) wäre es angenehmer, alle Syntaxfehler gesammelt mit Zeilennummern zu melden statt Zeile für Zeile neu starten zu müssen.

---

### 3. UX-Verbesserungspotenziale

DONE

1. **Modeless-Dialog verdeckt die eigene Ergebnistabelle** ([ArchitecturalRulesDialog.xaml](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst.Analyzers/ArchitecturalRules/Presentation/ArchitecturalRulesDialog.xaml))
   - Das `800×600`-Fenster liegt genau über dem `Architectural Rules`-Tab dahinter (deshalb brauchte es überhaupt die Inline-Statuszeile als Notbehelf). Ein integrierter Split-Tab im `WorkingArea` (oben/links Regeln, unten/rechts Violations) würde den Edit-Validate-Fix-Zyklus spürbar flüssiger machen.
2. **Nackte `TextBox` ohne Zeilennummern & ohne Drag & Drop**
   DONE
   - Fehlermeldungen nennen Zeilennummern (`line 42`), aber die `TextBox` zeigt keine Zeilennummern an.
   - Und Elemente direkt aus dem Tree/Search per **Drag & Drop** ins Regelfeld ziehen zu können (statt jedes Mal *Copy Full Path* → Einfügen) wäre ein enormer Komfortgewinn.
3. **Kleine Konsistenz-Haken im Dialog**
   DONE
   - **`Generate Rules` überschreibt alle bestehenden Regeln ohne Bestätigung** ([Analyzer.cs](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst.Analyzers/ArchitecturalRules/Analyzer.cs#L290)), während *Clear* eine Sicherheitsabfrage zeigt — ein unbedachter Klick auf *Generate* vernichtet handgeschriebene Regeln.
   - **`Save to file`** gibt aktuell gar kein Erfolgs-Feedback (die Meldung ist in [ArchitecturalRulesDialog.xaml.cs](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst.Analyzers/ArchitecturalRules/Presentation/ArchitecturalRulesDialog.xaml.cs#L162) auskommentiert).
4. **Brücke von Violations zurück in Code-Preview & Graph**
   DONE
   - In [ViolationDetailsTemplate.xaml](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst.Analyzers/ArchitecturalRules/Presentation/ViolationDetailsTemplate.xaml) öffnen Details aktuell nur den externen Editor — ein direkter **Preview-Code**-Button und **„Show in Graph“** pro verletzender Beziehung würden die Analyse sofort mit dem Code-Explorer verzahnen.

---

**Kurz gesagt:** Fachlich 9/10 — extrem gut durchdacht. Die drei lohnendsten Hebel, falls du es irgendwann weiter ausbaust, wären: **1. `PatternMatcher`-Index** (Performance bei Baselines), **2. Bestätigung bei *Generate Rules* + Zeilennummern/Split-Ansicht** (UX) und **3. typsichere `Violation`-Unterklassen**.



# Mental Map Preservation

DONE

Ein Blick in den aktuellen Code zeigt sehr klar, **warum** es sich im Moment so extrem „verloren“ anfühlt – und dass eure bestehenden Bibliotheken (Cytoscape.js, `fcose`, `elk`) bereits erstaunlich viele Werkzeuge dafür mitbringen.

---

### Warum es aktuell jedes Mal komplett springt

In [app.js](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst/Features/WebGraph/Web/app.js#L509-L559) passiert bei jeder strukturellen Änderung Folgendes:

1. **Kompletter Abriss (`cy.elements().remove()` → `cy.add(elements)`):** Alle bestehenden Knotenpositionen (auch manuell verschobene) und die Selektion ([WebGraphControl.xaml.cs](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst/Features/WebGraph/WebGraphControl.xaml.cs#L824)) werden verworfen.
2. **Zufälliger Neustart bei `fcose`:** In [app.js](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst/Features/WebGraph/Web/app.js#L38-L49) ist für das Standard-Layout `fcose` **`randomize: true`** gesetzt. Schon ein einzelner neuer Knoten würfelt die Startpositionen neu aus → der gesamte Graph dreht, spiegelt oder zerwürfelt sich.
3. **Kamera-Doppelsprung:** Alle Layouts laufen mit `fit: true` und `animate: false`. Selbst wenn bereits ein `focusId` übergeben wird ([focusNode](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst/Features/WebGraph/Web/app.js#L563-L579)), passiert erst ein harter Schnitt auf das komplett neue Gesamtbild und erst *danach* ein Zoom auf den Ankerknoten – da hat das Auge den Knoten längst verloren.

---

### Lösungsansätze (auf 3 kombinierbaren Ebenen)

Man kann das Problem sauber in drei Schichten zerlegen – sie ergänzen sich sehr gut:

#### Ebene 1: Diffing statt Total-Reset *(Grundvoraussetzung für fast alles Weitere)*
Statt `cy.elements().remove()` + `cy.add(elements)` patcht `renderGraph` den bestehenden Cytoscape-Graphen:
* Nur wirklich entfernte Knoten/Kanten löschen.
* Bestehende Knoten behalten ihre **Position**, ihren **Zoom/Pan** und ihre **Selektion** (nur `data`, `parent` und `classes` werden aktualisiert).
* **Neue Knoten** werden nicht bei `(0, 0)` abgesetzt, sondern direkt **in der Nähe des Ankerknotens** (oder ihrer bereits sichtbaren Nachbarn) vorpositioniert – z. B. bei „Incoming“ leicht links/oberhalb, bei „Outgoing“ rechts/unterhalb.
* **Sofortiger Nebeneffekt:** Wenn man nur Elemente *löscht*, braucht man gar kein Re-Layout mehr – die übrigen Knoten bleiben einfach stehen.

---

#### Ebene 2: Layout-Strategie (Wie stark darf sich der Graph überhaupt bewegen?)

Hier gibt es je nach Geschmack und Layout-Algorithmus drei grundsätzlich verschiedene Philosophien:

1. **Inkrementelles Layout (Sanftes Nachjustieren)**
   * **`fcose` kann das bereits von Haus aus!** Im gebündelten `cytoscape-fcose.js` gibt es:
     * `randomize: false` (+ `quality: "proof"`) → startet ab den bestehenden Positionen statt zufällig.
     * `initialEnergyOnIncremental` (z. B. `0.2–0.3`) → begrenzt, wie stark bestehende Knoten „wegschwimmen“.
     * `fixedNodeConstraint` → damit lässt sich der **Ankerknoten** (oder sogar alle manuell verschobenen Knoten) beim Re-Layout festpinnen!
   * **Einschränkung:** Bei **Dagre** und **ELK** (hierarchische/layered Layouts) funktioniert echtes inkrementelles Force-Layout nicht genauso. ELK unterstützt zwar stabilisierende Optionen (z. B. Model-Order / Semi-Interactive Crossing Minimization, und `cytoscape-elk` übergibt die bisherigen `x/y`-Positionen bereits), trotzdem können neue Ebenen oder Kanten bei einem hierarchischen Layout größere Umbauten auslösen.

2. **„Einfrieren“ bestehender Knoten (nur neue Knoten platzieren)**
   * Alle bereits vorhandenen Knoten bleiben **exakt** da, wo sie sind (quasi `locked`).
   * Nur die neu hinzugekommenen Knoten werden um den Ankerknoten herum angeordnet (z. B. in einem kleinen Bogen/Raster links für Incoming, rechts für Outgoing, oder ein lokales Mini-Layout nur auf den neuen Knoten).
   * Wenn der Graph nach 5–6 Explorationsschritten unordentlich wird, drückt der Nutzer bewusst auf den vorhandenen **Layout-Button** (`relayoutGraph`).
   * *Vorteil:* 100 % stabile Mental Map, funktioniert mit *jedem* Layout-Algorithmus gleich, super schnell.
   * *Nachteil:* Bei verschachtelten Compound-Nodes (wenn ein neuer Knoten in eine bestehende Klasse/Namespace fällt) muss der Container trotzdem wachsen, was Nachbarn überlappen kann.

3. **Hybrid (Best of both worlds?)**
   * Für `fcose`: inkrementelles Layout (`randomize: false`) mit fixiertem Ankerknoten.
   * Für Dagre/ELK (oder optional per Toggle „Auto-Layout“): Entweder komplettes Re-Layout mit **Ebene 3** (s. u.) oder „Freeze + lokal platzieren“.

---

#### Ebene 3: Kamera-Anker & Morphing *(wirkt sofort bei ALLEN Layouts – auch Dagre & ELK!)*

Selbst wenn ein Layout (wie ELK/Dagre) den Graphen deutlich umordnet, gibt es zwei UX-Tricks, die verhindern, dass man das Element suchen muss:

1. **Screen-Position des Ankerknotens einfrieren (Viewport-Anchoring):**
   * Vor dem Layout merkt man sich die **Bildschirmposition** `anchor.renderedPosition()` und den aktuellen `zoom`.
   * Das Layout läuft mit **`fit: false`**.
   * Nach dem Layout berechnet man den Versatz des Ankerknotens und setzt `cy.pan(...)` so, dass der angeklickte Knoten an **exakt derselben Stelle auf dem Bildschirm** bleibt (direkt unter dem Mauszeiger / dem Blick des Nutzers!).
   * Der Graph „wächst“ also um den angeklickten Knoten herum, statt ihn wegzuschieben. (Bei Bedarf kann man nur sanft herauszoomen, wenn die neuen Nachbarn komplett außerhalb des Viewports liegen.)

2. **Kurze Positions-Animation (Morphing, ca. 250–350 ms):**
   * Durch das Diffing aus Ebene 1 behalten bestehende Knoten ihre alte Position.
   * Wenn `animate: true` beim Layout aktiv ist, gleiten bestehende Knoten sichtbar an ihren neuen Platz, während der Ankerknoten stehen bleibt. Das menschliche Auge verfolgt eine 300 ms-Bewegung mühelos – nur der harte „Teleport“ zerstört die Orientierung.
   * Zusammen mit erhaltener Selektion (und evtl. einem kurzen Highlight auf den *neu hinzugekommenen* Knoten statt nur auf dem Anker) sieht man sofort: *„Hier bin ich noch, und diese 4 neuen Knoten kamen gerade rein.“*

---

### Mein Bauchgefühl für die Diskussion

Wenn ich eine pragmatische Reihenfolge vorschlagen müsste, wäre meine Favoriten-Kombination:
1. **Diffing + Selektion erhalten + kein Re-Layout beim Löschen** (sauberes Fundament).
2. **Viewport-Anchoring** (Ankerknoten bleibt auf derselben Screen-Position, kein `fit: true` bei Exploration) **+ kurze Animation** – das löst das „Wo ist mein Knoten hin?!“-Problem sofort für *alle* Layouts (fcose, dagre, elk).
3. **`fcose` inkrementell machen** (`randomize: false` bei Updates, `randomize: true` nur bei Initial-Render oder explizitem Klick auf „Layout“).

Spannende Fragen für die Entscheidung:
* **Welches Layout nutzt du in der Praxis am häufigsten** – eher `fcose` oder eher die hierarchischen (`dagre` / `elk`)?
* **Was fühlte sich für dich natürlicher an:**
  * **(A)** Der Graph räumt sich weiter automatisch auf (aber sanft/animiert und der angeklickte Knoten bleibt unter deiner Maus stehen), oder
  * **(B)** Bestehende Knoten bewegen sich beim Explorieren *gar nicht* mehr von allein (nur neue Knoten werden daneben platziert, und aufgeräumt wird nur auf Knopfdruck)?



## Experiment Teil 1

Ich habe die Quick Wins auf dem neuen Branch **`webgraph-stable-layout`** umgesetzt, gebaut und alle 1.306 Unit-Tests laufen lassen (alle grün).

### Was geändert wurde

1. **Inkrementelles Diffing statt Abriss & Neuaufbau** ([app.js](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst/Features/WebGraph/Web/app.js#L853-L1083))
   * `renderGraph()` löscht nicht mehr blind den ganzen Graphen, sondern patcht nur hinzugekommene/entfernte Knoten, Kanten und Parent-Änderungen.
   * **Selektion bleibt erhalten** ([WebGraphControl.xaml.cs](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst/Features/WebGraph/WebGraphControl.xaml.cs#L823-L853)) – du kannst also z. B. per `ArrowDown` / `ArrowUp` mehrfach hintereinander explorieren, ohne den Knoten neu anklicken zu müssen.
   * **Kein Re-Layout bei reinem Löschen, Einklappen oder „Complete Relationships“:** Bestehende Knoten bleiben einfach stehen; ein eingeklappter Container bleibt exakt an seinem bisherigen Mittelpunkt.

2. **Viewport-Anchoring + kurzes Morphing für *alle* Layouts (`fcose`, `dagre`, `elk`)** ([app.js](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst/Features/WebGraph/Web/app.js#L694-L846))
   * Nach dem Layout wird das gesamte Ergebnis so verschoben, dass der **Ankerknoten an exakt derselben Bildschirmposition** bleibt (ohne `fit: true`-Kamerasprung). Nur falls der Anker oder alle neuen Knoten komplett außerhalb des Viewports liegen, schwenkt die Kamera sanft hin.
   * Bis 150 Knoten gleiten die Knoten in 280 ms weich an ihre neue Position (darüber sofort ohne Animation, damit große Graphen flott bleiben).
   * **Neu hinzugekommene Knoten** leuchten kurz blau auf (`newly-added`), damit das Auge sofort sieht, was dazugekommen ist.

3. **Inkrementelles `fcose` + zusätzliche Anker-Hints**
   * Bei Updates läuft `fcose` jetzt inkrementell (`randomize: false`, `quality: "proof"`, `initialEnergyOnIncremental: 0.25`) ab den bisherigen Positionen statt zufällig neu zu würfeln ([app.js](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst/Features/WebGraph/Web/app.js#L118-L137)). Der **Layout**-Button und der Layout-Wechsel machen weiterhin ein vollständiges Neu-Layout mit `fit: true`.
   * Einzelnes `Collapse`/`Expand` ([GraphViewState.cs](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst/Features/Graph/GraphViewState.cs#L206-L219)) und `AddParent` ([GraphViewModel.cs](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst/Features/Graph/GraphViewModel.cs#L772-L776)) setzen nun ebenfalls einen Focus-Anker.

### Zum Ausprobieren
Probier gern in allen drei Layouts (`fcose`, `dagre`, `elk`) mal diese Abläufe aus:
* Knoten anklicken → **Incoming / Outgoing Relationships** (Kontextmenü oder Pfeiltasten)
* Container per **Doppelklick auf- und zuklappen**
* Einzelne Knoten oder Kanten **löschen** (`Entf`)
* **Layout**-Button im Ribbon zum anschließenden kompletten Aufräumen

Sag gern Bescheid, wie sich das anfühlt – z. B. ob dir die Animation (280 ms) zu schnell/langsam ist, ob `fcose` noch zu viel/zu wenig nachgibt (`initialEnergyOnIncremental`), oder ob dir bei Dagre/ELK etwas auffällt.



## Erklärung

Hier ist der genaue Ablauf und die Überlegungen hinter jedem Baustein – am besten nachvollziehbar entlang eines typischen Klicks (z. B. du klickst eine Methode an und wählst *„All Incoming Relationships“*).

---

### 1. Die Grundidee: Warum es in 3 Schichten getrennt ist

Das alte Verhalten hatte drei verschiedene Ursachen für den Orientierungsverlust:
1. **Zustandsverlust:** `cy.elements().remove()` hat bei jeder Änderung alle Positionen und die Selektion gelöscht.
2. **Layout-Instabilität:** `fcose` lief immer mit `randomize: true`, und `dagre`/`elk` bauen ihre Koordinaten bei jedem Lauf neu um `(0, 0)` auf.
3. **Kamerasprung:** Jedes Layout lief mit `fit: true` und `animate: false` – erst harter Schnitt auf das gesamte neue Bild, dann erst Zoom zurück zum Knoten.

Die Lösung greift genau diese drei Stellen nacheinander an, ohne an der C#-Architektur oder am `WebGraphBuilder` etwas umzubauen.

---

### 2. C#-Seite: Anker mitgeben & Selektion nicht wegwerfen

* **Mehr Aktionen liefern jetzt einen Anker (`focusId`):**
  * Explorations-Befehle (`FindIncomingRelationships`, `FindIncomingCalls`, …) setzten bereits `_state.SetFocusHint(focusId)`.
  * In [GraphViewState.cs](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst/Features/Graph/GraphViewState.cs#L206-L219) setzen nun auch einzelnes `Collapse(id)` und `Expand(id)` per `_focusHint ??= id` den Anker (Bulk-Operationen wie *Expand Everything* laufen über `LoadSession` und bleiben davon unberührt).
  * In [GraphViewModel.cs](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst/Features/Graph/GraphViewModel.cs#L772-L776) setzt `AddParents` bei genau einem Knoten ebenfalls `focusId`.
* **Selektion nicht mehr pauschal löschen:**
  * In [WebGraphControl.xaml.cs](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst/Features/WebGraph/WebGraphControl.xaml.cs#L823-L853) stand bisher vor jedem Render `_state.SetSelection([])`, weil JS ohnehin alle Elemente gelöscht hat.
  * Jetzt wird die Selektion in C# nur noch geleert, wenn der Graph wirklich leer ist oder die „Large Graph“-Warnung abgebrochen wird. Ansonsten behält Cytoscape die Selektion auf überlebenden Knoten und meldet per `reportSelection()` nur dann eine Änderung zurück, wenn tatsächlich ein selektierter Knoten verschwunden ist.

---

### 3. JS-Seite: Inkrementelles Diffing statt Abriss ([app.js](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst/Features/WebGraph/Web/app.js#L853-L1055))

Wenn `renderGraph(graph, focusId)` ankommt und bereits Knoten auf der Zeichenfläche liegen, werden zuerst drei Dinge **vor** jeder Mutation gesichert:
1. Alle bisherigen Knotenpositionen (`prevPositions`).
2. Die bisherigen selektierten IDs (`prevSelectedIds`).
3. Der **Ankerknoten** (`anchorBefore`): primär `focusId`, falls dieser Knoten schon existiert; alternativ (wenn kein `focusId` kam) ein einzelner aktuell selektierter, überlebender Knoten.

Danach wird der Graph innerhalb eines `cy.batch(...)` in einer **genau festgelegten Reihenfolge** gepatcht. Diese Reihenfolge ist wegen **Compound-Nodes** (Namespace → Klasse → Methode) entscheidend:

1. **Obsolete Kanten entfernen:** Alle Kanten, deren ID wegfällt oder deren Endpunkte sich geändert haben.
2. **Umzuhängende Kinder zuerst aushängen (`move({ parent: null })`):**
   * *Überlegung:* Wenn in Cytoscape ein Container gelöscht wird (z. B. *„Remove without children“* oder Umschalten auf *Flat View*), reißt `parent.remove()` alle noch darin hängenden Kinder mit weg. Deshalb werden alle überlebenden Knoten, deren `parent` sich ändert, **vorher** gesammelt und auf `parent: null` gesetzt.
3. **Obsolete Knoten löschen:** Jetzt sind alle zu löschenden Container garantiert leer von überlebenden Kindern.
4. **Neue Knoten (erstmal ohne Parent) einfügen und vorpositionieren:** Siehe Abschnitt 4 (`computeSeedPosition`).
5. **Neue Parents top-down zuweisen:** Alle Knoten aus Schritt 2 & 4, die einen neuen `parent` bekommen, werden per `computeNodeDepth()` nach Verschachtelungstiefe sortiert (erst äußerer Namespace, dann Klasse, dann Methode) und via `ele.move({ parent })` eingehängt.
6. **Bestehende Knoten aktualisieren (`updateNodeData`):**
   * *Überlegung:* Cytoscape behandelt `id` und `parent` besonders und mag es nicht, wenn man sie über `.data({...})` überschreibt. Deshalb werden gezielt nur die veränderlichen Felder (`label`, `color`, `collapsed`, `flagged`, Badges, …) aktualisiert.
   * **Sonderfall Einklappen:** Wenn ein bisheriger Container zu einem Blatt (`collapsed: true`) wird, verliert er seine Kinder und Cytoscape hätte keine sinnvolle Position mehr. Wir setzen ihn direkt auf `prevPositions.get(id)` – also exakt in die Mitte seines bisherigen Rahmens.
7. **Kanten ergänzen/aktualisieren (`updateEdgeData`):** Fügt neue Kanten hinzu und fängt gleichzeitig defensiv ab, falls Cytoscape beim `move()` eines Knotens eine Kante intern gelöst haben sollte.
8. **Selektion wiederherstellen:** Falls ein selektierter Knoten umgehängt wurde (`move()`), wird er wieder selektiert; anschließend gleicht `reportSelection()` mit C# ab.

---

### 4. Intelligente Startposition neuer Knoten (`computeSeedPosition`, [app.js](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst/Features/WebGraph/Web/app.js#L649-L689))

Neue Knoten dürfen nicht bei `(0, 0)` entstehen – aus zwei Gründen:
* Das inkrementelle `fcose` nutzt die Startpositionen als Ausgangspunkt; starten neue Knoten bei `(0, 0)` weit weg vom aktuellen Bildausschnitt, ziehen sie den Graphen weg oder verknoten sich.
* Bei der 280 ms-Animation würden neue Knoten quer über den ganzen Bildschirm eingeflogen kommen statt aus dem angeklickten Element herauszuwachsen.

Deshalb wählt `computeSeedPosition` den Startpunkt nach dieser Priorität:
1. **Existierender Parent:** Beim Aufklappen eines Containers starten die Kinder genau im Zentrum dieses Containers und „blühen“ beim Animieren daraus hervor.
2. **Existierender Nachbar über eine Kante + Richtung:**
   * Kante `neu → alt` (Incoming): startet leicht **oberhalb** des bestehenden Nachbarn.
   * Kante `alt → neu` (Outgoing): startet leicht **unterhalb**.
3. **Fallback:** Ankerposition oder aktuelle Viewport-Mitte.

Zusätzlich werden mehrere neue Knoten leicht aufgefächert und mit einem kleinen deterministischen Versatz (goldener Winkel) versehen, damit niemals zwei Knoten auf exakt demselben Pixel liegen (vermeidet numerische Singularitäten im Force-Layout).

---

### 5. Wann überhaupt neu gelayoutet wird ([app.js](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst/Features/WebGraph/Web/app.js#L1056-L1079))

Nach dem Patching gibt es genau drei Fälle:

| Fall                      | Bedingung                                                    | Verhalten                                                    |
| :------------------------ | :----------------------------------------------------------- | :----------------------------------------------------------- |
| **Voll-Reset**            | Graph war leer oder kein Knoten hat überlebt (z. B. neue Session) | Normales Voll-Layout (`fit: true`, `fcose` mit `randomize: true`) |
| **Kein Re-Layout**        | Keine neuen Knoten, kein Parent-Wechsel und keine in-place ersetzten Kanten (also: **Löschen, Einklappen, Hide-Filter, Complete Relationships**) | **Gar kein Layout!** Alles Überlebende bewegt sich 0 Pixel.  |
| **Inkrementelles Layout** | Neue Knoten kamen dazu, Verschachtelung änderte sich (z. B. *Flat ↔ Hierarchisch*), oder Kanten wurden umgedreht (*Show Data Flow*) | `getIncrementalLayout()` + `applyAnchoredTransition()`       |

---

### 6. Layout-Konfiguration & Race-Condition-Schutz ([app.js](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst/Features/WebGraph/Web/app.js#L107-L185))

* **`getIncrementalLayout()`:**
  * Für **alle drei** Layouts (`fcose`, `dagre`, `elk`) werden `fit: false` und `animate: false` gesetzt. Warum `animate: false`? Weil wir die Layout-Ergebnisse erst noch auf den Anker verschieben müssen, *bevor* die Animation startet (siehe Abschnitt 7).
  * Speziell für **`fcose`** wird umgestellt auf `randomize: false`, `quality: "proof"`, `packComponents: false` und `initialEnergyOnIncremental: 0.25`. Damit startet `fcose` aus den bestehenden Koordinaten und gibt dem Feder-System nur noch wenig Anfangsenergie – bestehende Strukturen bleiben weitgehend erhalten, während neue Knoten sich konfliktfrei einsortieren.
  * Der **Layout**-Button im Ribbon (`relayoutGraph`) und der Layout-Wechsel (`setLayout`) nutzen weiterhin das normale `getLayout()` mit `fit: true` und `randomize: true` als „Sauber-Aufräumen“-Funktion.
* **`renderGeneration` & Animation-Stopp:**
  * `elk` rechnet asynchron als Promise, und `cytoscape-elk`'s `stop()` ist ein No-op. Durch einen monoton steigenden Zähler `renderGeneration` werden verspätete Callbacks veralteter ELK-Läufe verworfen.
  * Vor jedem neuen Render ruft `cy.elements().stop(true, true)` die laufenden Positions-Animationen mit `jumpToEnd = true` ab, damit bei schnellem Doppel-Klick / wiederholtem `ArrowDown` die Koordinaten aus dem vorherigen Schritt sauber abgeschlossen sind.

---

### 7. Der eigentliche UX-Trick: Anchor-Pinning + Morphing ([app.js](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst/Features/WebGraph/Web/app.js#L694-L846))

Das ist der Teil, der dafür sorgt, dass sich auch **Dagre** und **ELK** (die intern immer ein komplettes hierarchisches Layout rechnen) plötzlich ruhig und nachvollziehbar anfühlen:

1. **Layout rechnet im Hintergrund mit `fit: false, animate: false`:** Sobald `layoutstop` feuert, hat Cytoscape alle neuen Zielkoordinaten berechnet – der Browser hat aber noch keinen einzigen Frame gemalt (JavaScript läuft bis zum Ende des Callbacks durch).
2. **Versatz des Ankers berechnen:**
   * Wir lesen die neue Position des Ankers `nowPos = anchor.position()` (das funktioniert in Cytoscape **sowohl für Blattknoten als auch für Compound-Container**, weil Cytoscape deren Bounding-Box-Mitte bereits aktualisiert hat).
   * Differenz: `dx = anchorBefore.pos.x - nowPos.x`, `dy = anchorBefore.pos.y - nowPos.y`.
   * *Fallback ohne einzelnen Anker* (z. B. Multi-Selektion): Wir berechnen den mittleren Versatz (Centroid) aller überlebenden Blattknoten, damit das Gesamtbild zumindest im selben Bereich bleibt.
3. **Alle Zielpositionen um `(dx, dy)` verschieben:**
   * Dadurch landet der Ankerknoten **exakt auf seiner alten Modellposition** – und da weder `pan` noch `zoom` verändert werden, auch auf **exakt demselben Bildschirmpixel** (direkt unter deinem Mauszeiger!).
4. **Flackerfreies Morphing (bis 150 Knoten):**
   * Synchron (noch vor dem ersten Paint!) setzen wir alle Blattknoten auf `startPositions` zurück (überlebende Knoten an ihre alte Position, neue Knoten an ihre Seed-Position nahe dem Anker).
   * Dann gleiten alle Blätter, die sich mehr als `0.5 px` bewegen, über `280 ms` (`ease-out-cubic`) an ihre verschobenen Zielpositionen.
   * Cytoscape aktualisiert die Rahmen aller Compound-Parents automatisch pro Frame mit.
   * Bei mehr als `150` Knoten (`ANIMATE_NODE_LIMIT`) werden die Zielpositionen direkt gesetzt – kein Ruckeln, und der Anker bleibt trotzdem 100 % stehen.
5. **Visuelles Feedback & Edge-Case Kamera:**
   * Alle neu hinzugekommenen Knoten bekommen kurz den blauen Halo `newly-added` (900 ms), damit dein Blick sofort sieht, was dazugekommen ist.
   * Die Kamera bleibt grundsätzlich **komplett unbewegt**. Nur wenn der Anker selbst außerhalb des sichtbaren Bereichs lag oder *kein einziger* neuer Knoten im Viewport sichtbar wäre (z. B. weil der Anker ganz am oberen Bildschirmrand lag und alle Incoming-Knoten darüber entstanden sind), schwenkt `panToModelPoint()` sanft auf den Anker.

---

### Bewusste Grenzen dieses ersten Schnitts
* Bei **Dagre** und **ELK** können sich bei größeren strukturellen Änderungen (z. B. neuer Zyklus oder neue Ebene) weiterhin die *relativen* Positionen der Nachbarn um den Anker herum umordnen – der Anker selbst bleibt aber fest unter deiner Maus und das Morphing macht die Umordnung verfolgbar.
* **Manuell verschobene Knoten** bleiben bei *Löschen/Einklappen* stehen und werden bei inkrementellem `fcose` nur leicht verschoben; bei Dagre/ELK ordnet das hierarchische Layout sie bei neuen Knoten wieder ins Raster ein. (Falls das irgendwann stört, wäre der nächste Schritt optionales Pinning / „Auto-Layout“-Toggle.)



## Code Details

Guter Punkt – ~530 neue Zeilen in [app.js](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst/Features/WebGraph/Web/app.js) wirken erst mal wie eine Wand. Schaut man genau hin, steckt dahinter keine komplizierte Magie, sondern vor allem **viel kleinteiliger „Klempner-Code“** (Mapping, Cytoscape-Eigenheiten bei Compound-Nodes und Sonderfälle).

Hier die komplette Aufschlüsselung, wo die Zeilen stecken:

### Die Landkarte der neuen Zeilen in `app.js`

| Bereich                                       | Zeilen                                                       | Umfang        | Was es macht                                                 |
| :-------------------------------------------- | :----------------------------------------------------------- | :------------ | :----------------------------------------------------------- |
| **1. Layout-Config & Race-Schutz**            | [L110–L185](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst/Features/WebGraph/Web/app.js#L110-L185) | ~55 Z.        | `getIncrementalLayout()` (stellt `fcose` auf `randomize: false` und alle Layouts auf `fit: false`) + `renderGeneration`-Zähler gegen verspätete asynchrone ELK-Ergebnisse. |
| **2. Kleine Hilfsfunktionen**                 | [L552–L645](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst/Features/WebGraph/Web/app.js#L552-L645) | ~90 Z.        | Reine Boilerplate: 3 Einzeiler für Bildschirm-/Modellkoordinaten (`modelToRendered` usw.), 4 Feld-Kopierfunktionen (`makeNodeData`, `updateNodeData`, `makeEdgeData`, `updateEdgeData`, weil man beim Updaten `id`/`parent` nicht mit übergeben darf) + 15 Zeilen `computeNodeDepth` zum Sortieren von Parents vor Kindern. |
| **3. Startposition neuer Knoten**             | [L649–L689](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst/Features/WebGraph/Web/app.js#L649-L689) | ~40 Z.        | `computeSeedPosition`: sucht für jeden neuen Knoten den passenden Startpunkt (Parent → Nachbar → Anker) + fächert mehrere neue Knoten leicht auf, damit sie nicht auf demselben Pixel landen. |
| **4. Anker-Verschiebung, Animation & Kamera** | [L694–L846](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst/Features/WebGraph/Web/app.js#L694-L846) | ~150 Z.       | `applyAnchoredTransition` + `panToModelPoint`:<br>• Versatz `(dx, dy)` vom Anker (bzw. Schwerpunkt-Fallback ohne Anker) ausrechnen (~40 Z.)<br>• Knoten für 280 ms animieren oder ab >150 Knoten direkt setzen (~35 Z.)<br>• Blaue Markierung für neue Knoten (~8 Z.)<br>• Sicherheits-Check: Kamera nur schwenken, falls Anker oder alle neuen Knoten außerhalb des Bildschirms liegen (~45 Z.) |
| **5. Diffing in `renderGraph`**               | [L853–L1083](file:///c:/Data/Projects/CSharpCodeAnalyst/CSharpCodeAnalyst/Features/WebGraph/Web/app.js#L853-L1083) | ~180 Z. netto | Der eigentliche Ersatz für die alten 3 Zeilen `remove()`/`add()`/`runLayout()`:<br>• Laufende Animationen stoppen & alte Positionen/Selektion sichern (~55 Z.)<br>• 8-stufiger Graph-Diff in `cy.batch` wegen Compound-Nodes (~115 Z.)<br>• Entscheidung: Voll-Layout / gar kein Layout / inkrementelles Layout (~25 Z.) |

---

### Warum ist das so viel geworden? (Ehrliche Einschätzung)

Es sind im Wesentlichen **zwei Kostentreiber**:

1. **Cytoscape-Compound-Nodes machen echtes Diffing umständlich (~180 Zeilen):**
   Bei einem flachen Graphen wären Diff + Update ~25 Zeilen. Weil eure Knoten aber ineinander verschachtelt sind (Namespace → Klasse → Methode), muss man Kinder vor dem Löschen eines Parents aushängen, beim Einhängen top-down sortieren, `id`/`parent` beim Daten-Update aussparen und eingeklappte Container manuell auf ihren alten Mittelpunkt zurücksetzen.
2. **Komfort-Extras & Sonderfälle (~160 Zeilen):**
   Centroid-Fallback für Multi-Select, 280 ms-Animation + 150-Knoten-Limit, Edge-of-Screen-Kamera-Check (`panToModelPoint`), blauer `newly-added`-Halo, und das Auslassen des Layouts bei Löschen/Einklappen.

---

### Falls du es deutlich schlanker haben willst

Man könnte das leicht drastisch reduzieren, je nachdem, was dir beim Ausprobieren überhaupt auffällt/wichtig ist:

* **Variante „Minimal“ (~80–100 Zeilen JS statt ~530):**
  * Gar kein komplexes Compound-Diffing, sondern beim alten `remove()` + `add()` bleiben – **aber** vorher alle alten `(x, y)`-Positionen und die Selektion in einer `Map` merken und beim `cy.add()` direkt wieder mitgeben!
  * *Vorteil:* Spart sofort ~200 Zeilen Compound-Diff-Code (`move`, `computeNodeDepth`, `updateNodeData` usw. fallen komplett weg!), und `fcose` (`randomize: false`) + Anker-Verschiebung `(dx, dy)` + Animation funktionieren **trotzdem genauso**!
  * *Kleiner Haken:* Beim reinen Löschen müsste man ggf. trotzdem die alten Positionen einfach ohne Layout wiederherstellen (was ebenfalls ein 5-Zeiler ist!).
* **Variante „Sauber modularisiert“:**
  * Wenn dir das Verhalten gefällt, nur `app.js` zu groß geworden ist, kann man die Diff-/Layout-Logik einfach in eine eigene Datei neben `app.js` auslagern.

Wenn du magst, teste das Verhalten erstmal kurz in der App – und wenn du sagst *„funktioniert gut, aber mach den JS-Code mal radikal kürzer“*, können wir es z. B. genau auf die **`Map`-Positionen-Variante** eindampfen (das spart locker 60–70 % des Codes bei fast identischem Verhalten).