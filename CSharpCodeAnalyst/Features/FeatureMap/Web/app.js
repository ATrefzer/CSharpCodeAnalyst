(() => {
    'use strict';

    const SVG_NS = 'http://www.w3.org/2000/svg';
    const MAX_CARDS_PER_CELL = 7;

    // Color palettes
    const OUT_COLORS = ['#f59e0b', '#1d4ed8', '#3b82f6', '#60a5fa', '#93c5fd', '#bfdbfe'];
    const IN_COLORS = ['#f59e0b', '#047857', '#10b981', '#34d399', '#6ee7b7', '#a7f3d0'];
    const NEUTRAL_PALETTE = [
        '#dbeafe', '#e0e7ff', '#ede9fe', '#fce7f3', '#ffedd5',
        '#fef3c7', '#dcfce7', '#d1fae5', '#ccfbf1', '#e0f2fe'
    ];
    const TYPE_BADGE_LETTER = {
        Class: 'C',
        Interface: 'I',
        Struct: 'S',
        Record: 'R',
        Enum: 'E',
        Delegate: 'D',
        Other: 'T'
    };

    // ==================== Application State ====================
    const state = {
        model: null,
        typesById: new Map(),
        assemblies: [], // [{ id, name, namespaces: [{ id, name, types: [] }] }]
        assemblyColor: new Map(),
        outAdj: new Map(), // id -> [{ targetId, weight, kinds, isBridge: false }]
        inAdj: new Map(),  // id -> [{ targetId, weight, kinds, isBridge: false }]
        bridgeOut: new Map(), // interfaceId -> [implId]
        bridgeIn: new Map(),  // implId -> [interfaceId]

        // Exploration parameters
        startTypeId: null,
        selectedTypeId: null,
        hoveredTypeId: null,
        direction: 'outgoing', // 'outgoing' | 'incoming' | 'both'
        maxHops: 3,
        unlimitedHops: false,
        useInterfaceBridge: true,
        foldUtilities: true,
        mutedIds: new Set(),

        // Navigation history
        history: [],
        historyIndex: -1,

        // View options
        layout: 'split', // 'split' | 'map' | 'flow'
        mapStyle: 'icicle', // 'icicle' | 'treemap'
        weightMode: 'loc', // 'loc' | 'members' | 'equal'
        zoomScope: { level: 'root', id: null },
        flowMode: 'subway', // 'subway' | 'trace'
        laneBy: 'assembly', // 'assembly' | 'namespace'
        showBackEdges: true,
        focusSelectedOnly: false,
        expandedCells: new Set(), // "laneId::hop"
        utilitiesDrawerOpen: false,

        // Computed spotlight data
        spotlight: null,
        // Computed map hit geometry for shortest-path overlay
        mapTypeRects: new Map(), // typeId -> { x, y, w, h, cx, cy }
        // Trace columns state
        traceColumns: [] // [{ selectedIds: string[], expandedUtilities: boolean }]
    };

    // ==================== DOM References ====================
    const el = {
        workspace: document.getElementById('workspace'),
        mapPane: document.getElementById('map-pane'),
        flowPane: document.getElementById('flow-pane'),
        splitter: document.getElementById('pane-splitter'),

        btnBack: document.getElementById('btn-back'),
        btnForward: document.getElementById('btn-forward'),
        startSearch: document.getElementById('start-search'),
        btnClearStart: document.getElementById('btn-clear-start'),
        searchDropdown: document.getElementById('search-dropdown'),

        hopSlider: document.getElementById('hop-slider'),
        hopValue: document.getElementById('hop-value'),
        hopUnlimited: document.getElementById('hop-unlimited'),
        btnBridge: document.getElementById('btn-bridge'),
        btnUtilities: document.getElementById('btn-utilities'),
        utilCount: document.getElementById('util-count'),

        mutedBar: document.getElementById('muted-bar'),
        mutedChips: document.getElementById('muted-chips'),
        btnClearMuted: document.getElementById('btn-clear-muted'),

        mapBreadcrumbs: document.getElementById('map-breadcrumbs'),
        kpiSummary: document.getElementById('kpi-summary'),
        btnWeightLoc: document.getElementById('btn-weight-loc'),
        mapStage: document.getElementById('map-stage'),
        mapSvg: document.getElementById('map-svg'),
        mapEmpty: document.getElementById('map-empty'),
        mapLegend: document.getElementById('map-legend'),
        pathStory: document.getElementById('path-story'),
        pathStorySteps: document.getElementById('path-story-steps'),
        pathStoryActions: document.getElementById('path-story-actions'),

        subwayControls: document.getElementById('subway-controls'),
        traceControls: document.getElementById('trace-controls'),
        traceSummary: document.getElementById('trace-summary'),
        btnTraceReset: document.getElementById('btn-trace-reset'),
        chkBackEdges: document.getElementById('chk-back-edges'),
        chkFocusSelected: document.getElementById('chk-focus-selected'),
        btnSendExplorer: document.getElementById('btn-send-explorer'),

        subwayStage: document.getElementById('subway-stage'),
        subwayPrompt: document.getElementById('subway-prompt'),
        subwayScroll: document.getElementById('subway-scroll'),
        subwaySvg: document.getElementById('subway-svg'),
        subwayUtilDrawer: document.getElementById('subway-utilities-drawer'),

        traceStage: document.getElementById('trace-stage'),
        tracePrompt: document.getElementById('trace-prompt'),
        traceScroll: document.getElementById('trace-scroll'),
        traceConnectors: document.getElementById('trace-connectors'),
        traceColumns: document.getElementById('trace-columns'),

        tooltip: document.getElementById('tooltip'),
        contextMenu: document.getElementById('context-menu')
    };

    // ==================== Host Bridge ====================
    function postToHost(payload) {
        if (window.chrome && window.chrome.webview) {
            window.chrome.webview.postMessage(payload);
        }
    }

    function selectTypeInHost(typeId) {
        if (typeId) {
            postToHost({ type: 'selectElement', id: typeId });
        }
    }

    function sendIdsToExplorer(ids) {
        const unique = [...new Set(ids.filter(Boolean))];
        if (unique.length === 0) {
            return;
        }
        postToHost({ type: 'sendToExplorer', ids: unique });
    }

    // ==================== Data Loading & Indexing ====================
    function loadData(payload) {
        const model = payload && payload.model ? payload.model : null;
        state.model = model;
        state.typesById.clear();
        state.outAdj.clear();
        state.inAdj.clear();
        state.bridgeOut.clear();
        state.bridgeIn.clear();
        state.assemblyColor.clear();
        state.assemblies = [];
        state.mutedIds.clear();
        state.expandedCells.clear();
        state.zoomScope = { level: 'root', id: null };
        state.history = [];
        state.historyIndex = -1;
        state.selectedTypeId = null;
        state.hoveredTypeId = null;
        state.startTypeId = null;

        if (!model || !Array.isArray(model.types) || model.types.length === 0) {
            el.mapEmpty.classList.remove('hidden');
            renderAll();
            return;
        }

        el.mapEmpty.classList.add('hidden');

        // Default weight mode: LOC when metrics exist, else members.
        state.weightMode = model.hasLocMetrics ? 'loc' : 'members';
        el.btnWeightLoc.disabled = !model.hasLocMetrics;
        el.btnWeightLoc.title = model.hasLocMetrics
            ? 'Fläche nach Lines of Code'
            : 'Keine LOC-Metriken im Modell vorhanden';
        syncSegmented('[data-weight]', 'weight', state.weightMode);

        // Index types and build hierarchy
        const asmMap = new Map();
        let utilCount = 0;

        for (const t of model.types) {
            state.typesById.set(t.id, t);
            state.outAdj.set(t.id, []);
            state.inAdj.set(t.id, []);
            if (t.isUtility) {
                utilCount++;
            }

            let asm = asmMap.get(t.assemblyId);
            if (!asm) {
                asm = { id: t.assemblyId, name: t.assemblyName, nsMap: new Map(), namespaces: [] };
                asmMap.set(t.assemblyId, asm);
            }
            let ns = asm.nsMap.get(t.namespaceId);
            if (!ns) {
                ns = { id: t.namespaceId, name: t.namespaceName, assemblyId: t.assemblyId, types: [] };
                asm.nsMap.set(t.namespaceId, ns);
            }
            ns.types.push(t);
        }

        state.assemblies = [...asmMap.values()]
            .sort((a, b) => a.name.localeCompare(b.name));
        state.assemblies.forEach((asm, idx) => {
            state.assemblyColor.set(asm.id, NEUTRAL_PALETTE[idx % NEUTRAL_PALETTE.length]);
            asm.namespaces = [...asm.nsMap.values()]
                .sort((a, b) => a.name.localeCompare(b.name));
            for (const ns of asm.namespaces) {
                ns.types.sort((a, b) => a.name.localeCompare(b.name));
            }
            delete asm.nsMap;
        });

        // Index edges
        for (const edge of model.edges || []) {
            const outList = state.outAdj.get(edge.sourceId);
            const inList = state.inAdj.get(edge.targetId);
            if (outList && inList) {
                outList.push({ targetId: edge.targetId, weight: edge.weight, kinds: edge.kinds || [], isBridge: false });
                inList.push({ targetId: edge.sourceId, weight: edge.weight, kinds: edge.kinds || [], isBridge: false });
            }
        }

        // Index interface bridges
        for (const b of model.interfaceBridges || []) {
            if (!state.typesById.has(b.interfaceId) || !state.typesById.has(b.implementationId)) {
                continue;
            }
            if (!state.bridgeOut.has(b.interfaceId)) {
                state.bridgeOut.set(b.interfaceId, []);
            }
            state.bridgeOut.get(b.interfaceId).push(b.implementationId);

            if (!state.bridgeIn.has(b.implementationId)) {
                state.bridgeIn.set(b.implementationId, []);
            }
            state.bridgeIn.get(b.implementationId).push(b.interfaceId);
        }

        el.utilCount.textContent = String(utilCount);
        const threshold = model.defaultUtilityFanInThreshold;
        el.btnUtilities.title = utilCount > 0
            ? `Utility-Rauschen wegfalten (${utilCount} Typen mit Fan-In ≥ ${threshold})`
            : 'Keine hoch-gekoppelten Utilities im Modell erkannt';

        if (payload.startTypeId && state.typesById.has(payload.startTypeId)) {
            setStartType(payload.startTypeId, true);
        } else {
            el.startSearch.value = '';
            el.btnClearStart.classList.add('hidden');
            recomputeAndRender();
        }
    }

    function setStartType(typeId, pushHistory = true) {
        if (!typeId || !state.typesById.has(typeId)) {
            clearStartType();
            return;
        }

        const t = state.typesById.get(typeId);
        state.startTypeId = typeId;
        state.selectedTypeId = typeId;
        state.hoveredTypeId = null;
        state.mutedIds.delete(typeId); // Start node can never be muted
        state.expandedCells.clear();

        if (pushHistory) {
            if (state.history[state.historyIndex] !== typeId) {
                state.history = state.history.slice(0, state.historyIndex + 1);
                state.history.push(typeId);
                state.historyIndex = state.history.length - 1;
            }
        }

        // Reset trace columns to new start
        state.traceColumns = [{ selectedIds: [typeId], expandedUtilities: false }];

        el.startSearch.value = t.name;
        el.btnClearStart.classList.remove('hidden');
        updateHistoryButtons();
        selectTypeInHost(typeId);
        recomputeAndRender();
    }

    function clearStartType() {
        state.startTypeId = null;
        state.selectedTypeId = null;
        state.hoveredTypeId = null;
        state.traceColumns = [];
        el.startSearch.value = '';
        el.btnClearStart.classList.add('hidden');
        recomputeAndRender();
    }

    function updateHistoryButtons() {
        el.btnBack.disabled = state.historyIndex <= 0;
        el.btnForward.disabled = state.historyIndex < 0 || state.historyIndex >= state.history.length - 1;
    }

    // ==================== Weight & Adjacency Helpers ====================
    function getTypeWeight(t) {
        if (state.weightMode === 'equal') {
            return 1;
        }
        if (state.weightMode === 'loc' && state.model && state.model.hasLocMetrics) {
            return Math.max(t.linesOfCode || 0, 5);
        }
        return Math.max(t.memberCount || 0, 1);
    }

    function isFoldedUtility(typeId) {
        if (!state.foldUtilities) {
            return false;
        }
        if (typeId === state.startTypeId) {
            return false;
        }
        const t = state.typesById.get(typeId);
        return Boolean(t && t.isUtility);
    }

    function getNeighbors(nodeId, dir) {
        const result = [];
        const seen = new Set();

        const addEdge = (targetId, weight, kinds, isBridge) => {
            const key = `${targetId}::${isBridge ? 'b' : 'e'}`;
            if (seen.has(key) || targetId === nodeId) {
                return;
            }
            seen.add(key);
            result.push({ targetId, weight, kinds, isBridge });
        };

        if (dir === 'outgoing') {
            for (const e of state.outAdj.get(nodeId) || []) {
                addEdge(e.targetId, e.weight, e.kinds, false);
            }
            if (state.useInterfaceBridge) {
                for (const implId of state.bridgeOut.get(nodeId) || []) {
                    addEdge(implId, 1, ['Implements'], true);
                }
            }
        } else if (dir === 'incoming') {
            for (const e of state.inAdj.get(nodeId) || []) {
                addEdge(e.targetId, e.weight, e.kinds, false);
            }
            if (state.useInterfaceBridge) {
                // Reverse of Interface -> Impl is Impl -> Interface (which is already an Implements edge in outAdj,
                // so incoming to Impl via Interface means: whoever calls Interface also reaches Impl!)
                for (const ifaceId of state.bridgeIn.get(nodeId) || []) {
                    addEdge(ifaceId, 1, ['Implements'], true);
                }
            }
        }
        return result;
    }

    // ==================== BFS / Hop-Wave Spotlight Engine ====================
    function runBfs(startId, dir, maxHops) {
        const dist = new Map();
        const parent = new Map(); // nodeId -> { fromId, isBridge, kinds, weight }
        const foldedUtilities = new Map(); // utilityId -> { count, fromIds: Set }
        const limit = state.unlimitedHops ? Infinity : maxHops;

        dist.set(startId, 0);
        const queue = [startId];
        let head = 0;

        while (head < queue.length) {
            const current = queue[head++];
            const d = dist.get(current);
            if (d >= limit) {
                continue;
            }

            const neighbors = getNeighbors(current, dir);
            for (const edge of neighbors) {
                const next = edge.targetId;
                if (state.mutedIds.has(next)) {
                    continue;
                }
                if (isFoldedUtility(next)) {
                    let hit = foldedUtilities.get(next);
                    if (!hit) {
                        hit = { id: next, fromIds: new Set() };
                        foldedUtilities.set(next, hit);
                    }
                    hit.fromIds.add(current);
                    continue;
                }
                if (!dist.has(next)) {
                    dist.set(next, d + 1);
                    parent.set(next, {
                        fromId: current,
                        isBridge: edge.isBridge,
                        kinds: edge.kinds,
                        weight: edge.weight
                    });
                    queue.push(next);
                }
            }
        }

        return { dist, parent, foldedUtilities };
    }

    function recomputeSpotlight() {
        if (!state.startTypeId || !state.typesById.has(state.startTypeId)) {
            state.spotlight = null;
            return;
        }

        const startId = state.startTypeId;
        const outRes = runBfs(startId, 'outgoing', state.maxHops);
        const inRes = runBfs(startId, 'incoming', state.maxHops);

        // Mutual reachability = cycle with start within the active hop window
        const cycleIds = new Set();
        for (const id of outRes.dist.keys()) {
            if (id !== startId && inRes.dist.has(id)) {
                cycleIds.add(id);
            }
        }

        let primaryDist;
        let primaryParent;
        let foldedUtilities;
        const activeIds = new Set();

        if (state.direction === 'outgoing') {
            primaryDist = outRes.dist;
            primaryParent = outRes.parent;
            foldedUtilities = outRes.foldedUtilities;
            for (const id of outRes.dist.keys()) activeIds.add(id);
        } else if (state.direction === 'incoming') {
            primaryDist = inRes.dist;
            primaryParent = inRes.parent;
            foldedUtilities = inRes.foldedUtilities;
            for (const id of inRes.dist.keys()) activeIds.add(id);
        } else {
            // 'both': combine distances (minimum hop in either direction)
            primaryDist = new Map();
            primaryParent = new Map();
            foldedUtilities = new Map([...outRes.foldedUtilities, ...inRes.foldedUtilities]);

            for (const [id, d] of outRes.dist) {
                primaryDist.set(id, d);
                if (outRes.parent.has(id)) {
                    primaryParent.set(id, { ...outRes.parent.get(id), dir: 'outgoing' });
                }
                activeIds.add(id);
            }
            for (const [id, d] of inRes.dist) {
                if (!primaryDist.has(id) || d < primaryDist.get(id)) {
                    primaryDist.set(id, d);
                    if (inRes.parent.has(id)) {
                        primaryParent.set(id, { ...inRes.parent.get(id), dir: 'incoming' });
                    }
                }
                activeIds.add(id);
            }
        }

        // Touched assemblies
        const touchedAssemblies = new Set();
        for (const id of activeIds) {
            const t = state.typesById.get(id);
            if (t) touchedAssemblies.add(t.assemblyId);
        }

        state.spotlight = {
            startId,
            outDist: outRes.dist,
            outParent: outRes.parent,
            inDist: inRes.dist,
            inParent: inRes.parent,
            primaryDist,
            primaryParent,
            activeIds,
            cycleIds,
            foldedUtilities,
            touchedAssemblies
        };
    }

    function getShortestPath(targetId) {
        const sp = state.spotlight;
        if (!sp || !targetId || !sp.activeIds.has(targetId)) {
            return null;
        }
        if (targetId === sp.startId) {
            return { nodes: [sp.startId], edges: [], dir: state.direction };
        }

        // Decide which parent map to trace
        let parentMap;
        let dir;
        if (state.direction === 'outgoing') {
            parentMap = sp.outParent;
            dir = 'outgoing';
        } else if (state.direction === 'incoming') {
            parentMap = sp.inParent;
            dir = 'incoming';
        } else {
            const outD = sp.outDist.get(targetId);
            const inD = sp.inDist.get(targetId);
            if (outD !== undefined && (inD === undefined || outD <= inD)) {
                parentMap = sp.outParent;
                dir = 'outgoing';
            } else {
                parentMap = sp.inParent;
                dir = 'incoming';
            }
        }

        const nodes = [targetId];
        const edges = [];
        let cur = targetId;
        const guard = new Set([cur]);

        while (cur !== sp.startId) {
            const step = parentMap.get(cur);
            if (!step || guard.has(step.fromId)) {
                break;
            }
            edges.push({
                fromId: step.fromId,
                toId: cur,
                isBridge: step.isBridge,
                kinds: step.kinds,
                weight: step.weight
            });
            cur = step.fromId;
            guard.add(cur);
            nodes.push(cur);
        }

        nodes.reverse();
        edges.reverse();
        return { nodes, edges, dir };
    }

    function getTypeFillColor(t) {
        const sp = state.spotlight;
        if (!sp) {
            return state.assemblyColor.get(t.assemblyId) || '#e2e8f0';
        }

        if (t.id === sp.startId) {
            return '#f59e0b';
        }

        if (state.mutedIds.has(t.id)) {
            return '#f1f5f9';
        }

        if (isFoldedUtility(t.id)) {
            return 'url(#util-hatch)';
        }

        if (state.direction === 'both') {
            if (sp.cycleIds.has(t.id)) {
                const d = sp.primaryDist.get(t.id) || 1;
                return d === 1 ? '#dc2626' : d === 2 ? '#ef4444' : '#f87171';
            }
            if (sp.outDist.has(t.id)) {
                const d = sp.outDist.get(t.id);
                return OUT_COLORS[Math.min(d, OUT_COLORS.length - 1)];
            }
            if (sp.inDist.has(t.id)) {
                const d = sp.inDist.get(t.id);
                return IN_COLORS[Math.min(d, IN_COLORS.length - 1)];
            }
            return '#e5e7eb';
        }

        const palette = state.direction === 'incoming' ? IN_COLORS : OUT_COLORS;
        const d = sp.primaryDist.get(t.id);
        if (d === undefined) {
            return '#e5e7eb';
        }
        return palette[Math.min(d, palette.length - 1)];
    }

    function isDarkFill(color) {
        return color === '#1d4ed8' || color === '#3b82f6' || color === '#047857' ||
            color === '#10b981' || color === '#dc2626' || color === '#ef4444';
    }

    // ==================== Master Render ====================
    function recomputeAndRender() {
        recomputeSpotlight();
        renderAll();
    }

    function renderAll() {
        renderMutedBar();
        renderKpiAndLegend();
        renderBreadcrumbs();
        renderMacroMap();
        renderPathStory();
        renderFlowPane();
        updateSendExplorerButton();
    }

    function renderMutedBar() {
        if (state.mutedIds.size === 0) {
            el.mutedBar.classList.add('hidden');
            return;
        }
        el.mutedBar.classList.remove('hidden');
        el.mutedChips.innerHTML = '';
        for (const id of state.mutedIds) {
            const t = state.typesById.get(id);
            if (!t) continue;
            const chip = document.createElement('span');
            chip.className = 'muted-chip';
            chip.innerHTML = `<span>${escapeHtml(t.name)}</span><button title="Wieder einblenden">&times;</button>`;
            chip.querySelector('button').addEventListener('click', () => {
                state.mutedIds.delete(id);
                recomputeAndRender();
            });
            el.mutedChips.appendChild(chip);
        }
    }

    function renderKpiAndLegend() {
        const totalTypes = state.typesById.size;
        const totalAssemblies = state.assemblies.length;
        const sp = state.spotlight;

        if (!sp) {
            el.kpiSummary.innerHTML = totalTypes > 0
                ? `<span class="kpi-pill">${totalTypes} Typen · ${totalAssemblies} Assemblies</span><span>Klicke einen Typ als Startpunkt</span>`
                : '';
            el.mapLegend.innerHTML = `<span class="legend-item">Farbe = Assembly · Klick = Scheinwerfer starten</span>`;
            return;
        }

        const reached = sp.activeIds.size;
        const pct = totalTypes > 0 ? ((reached / totalTypes) * 100).toFixed(1) : '0.0';
        const asmCount = sp.touchedAssemblies.size;
        const cycleCount = sp.cycleIds.size;

        let html = `<span class="kpi-pill impact">${reached} / ${totalTypes} Typen (${pct} %)</span>`;
        html += `<span class="kpi-pill">${asmCount} / ${totalAssemblies} Assemblies</span>`;
        if (cycleCount > 0) {
            html += `<span class="kpi-pill cycle" title="Gegenseitig mit dem Startpunkt erreichbar (Zyklus)">&#10227; ${cycleCount} Zyklus</span>`;
        }
        el.kpiSummary.innerHTML = html;

        // Legend
        const items = [];
        items.push(legendSwatch('#f59e0b', 'Start'));
        if (state.direction === 'incoming') {
            items.push(legendSwatch('#047857', 'Hop 1'));
            items.push(legendSwatch('#10b981', 'Hop 2'));
            items.push(legendSwatch('#6ee7b7', 'Hop 3+'));
        } else if (state.direction === 'both') {
            items.push(legendSwatch('#2563eb', 'Outgoing'));
            items.push(legendSwatch('#10b981', 'Incoming'));
            items.push(legendSwatch('#dc2626', 'Zyklus'));
        } else {
            items.push(legendSwatch('#1d4ed8', 'Hop 1'));
            items.push(legendSwatch('#3b82f6', 'Hop 2'));
            items.push(legendSwatch('#93c5fd', 'Hop 3+'));
        }
        items.push(legendSwatch('#e5e7eb', 'Unerreicht'));
        el.mapLegend.innerHTML = items.join('');
    }

    function legendSwatch(color, label) {
        return `<span class="legend-item"><span class="legend-swatch" style="background:${color}"></span>${label}</span>`;
    }

    function renderBreadcrumbs() {
        const parts = [{ label: 'Solution', scope: { level: 'root', id: null } }];
        if (state.zoomScope.level === 'assembly') {
            const asm = state.assemblies.find(a => a.id === state.zoomScope.id);
            if (asm) {
                parts.push({ label: asm.name, scope: state.zoomScope });
            }
        } else if (state.zoomScope.level === 'namespace') {
            for (const asm of state.assemblies) {
                const ns = asm.namespaces.find(n => n.id === state.zoomScope.id);
                if (ns) {
                    parts.push({ label: asm.name, scope: { level: 'assembly', id: asm.id } });
                    parts.push({ label: ns.name, scope: state.zoomScope });
                    break;
                }
            }
        }

        el.mapBreadcrumbs.innerHTML = '';
        parts.forEach((p, idx) => {
            if (idx > 0) {
                const sep = document.createElement('span');
                sep.className = 'crumb-sep';
                sep.textContent = '›';
                el.mapBreadcrumbs.appendChild(sep);
            }
            const btn = document.createElement('button');
            btn.className = 'crumb-btn' + (idx === parts.length - 1 ? ' current' : '');
            btn.textContent = p.label;
            btn.title = p.label;
            if (idx < parts.length - 1) {
                btn.addEventListener('click', () => {
                    state.zoomScope = p.scope;
                    renderBreadcrumbs();
                    renderMacroMap();
                });
            }
            el.mapBreadcrumbs.appendChild(btn);
        });
    }

    // ==================== Macro-Map (Icicle & Squarified Treemap) ====================
    function getScopedHierarchy() {
        if (state.zoomScope.level === 'assembly') {
            const asm = state.assemblies.find(a => a.id === state.zoomScope.id);
            return asm ? [asm] : state.assemblies;
        }
        if (state.zoomScope.level === 'namespace') {
            for (const asm of state.assemblies) {
                const ns = asm.namespaces.find(n => n.id === state.zoomScope.id);
                if (ns) {
                    return [{ id: asm.id, name: asm.name, namespaces: [ns] }];
                }
            }
        }
        return state.assemblies;
    }

    function renderMacroMap() {
        const svg = el.mapSvg;
        state.mapTypeRects.clear();

        if (!state.model || state.assemblies.length === 0 || state.layout === 'flow') {
            svg.innerHTML = '';
            return;
        }

        const rect = el.mapStage.getBoundingClientRect();
        const width = Math.max(200, Math.floor(rect.width));
        const height = Math.max(120, Math.floor(rect.height));
        svg.setAttribute('viewBox', `0 0 ${width} ${height}`);
        svg.innerHTML = '';

        // Shared SVG defs (utility diagonal hatch + arrowheads for path overlay)
        const defs = svgEl('defs');
        defs.innerHTML = `
            <pattern id="util-hatch" width="6" height="6" patternUnits="userSpaceOnUse" patternTransform="rotate(45)">
                <rect width="6" height="6" fill="#e2e8f0" />
                <line x1="0" y1="0" x2="0" y2="6" stroke="#94a3b8" stroke-width="1.6" />
            </pattern>
            <marker id="path-arrow-normal" viewBox="0 0 10 10" refX="8" refY="5" markerWidth="6" markerHeight="6" orient="auto-start-reverse">
                <path d="M 0 1.5 L 9 5 L 0 8.5 z" fill="#ea580c" />
            </marker>
            <marker id="path-arrow-bridge" viewBox="0 0 10 10" refX="8" refY="5" markerWidth="6" markerHeight="6" orient="auto-start-reverse">
                <path d="M 0 1.5 L 9 5 L 0 8.5 z" fill="#7c3aed" />
            </marker>
        `;
        svg.appendChild(defs);

        const baseGroup = svgEl('g', { id: 'map-base-layer' });
        const overlayGroup = svgEl('g', { id: 'map-path-layer', 'pointer-events': 'none' });
        svg.appendChild(baseGroup);
        svg.appendChild(overlayGroup);

        const scopedAssemblies = getScopedHierarchy();
        const pad = 6;
        const inner = { x: pad, y: pad, w: width - pad * 2, h: height - pad * 2 };

        if (state.mapStyle === 'treemap') {
            renderTreemap(baseGroup, scopedAssemblies, inner);
        } else {
            renderIcicle(baseGroup, scopedAssemblies, inner);
        }

        renderMapPathOverlay();
    }

    function computeContainerStats(types) {
        let weight = 0;
        let reached = 0;
        let minHop = Infinity;
        const sp = state.spotlight;

        for (const t of types) {
            weight += getTypeWeight(t);
            if (sp && sp.primaryDist.has(t.id)) {
                reached++;
                const d = sp.primaryDist.get(t.id);
                if (d < minHop) minHop = d;
            }
        }
        return { weight: Math.max(weight, 1), total: types.length, reached, minHop };
    }

    function containerTint(stats) {
        if (!state.spotlight) {
            return '#e2e8f0';
        }
        if (stats.reached === 0) {
            return '#eef2f6';
        }
        if (stats.minHop === 0) {
            return '#fef3c7';
        }
        return state.direction === 'incoming' ? '#d1fae5' : '#dbeafe';
    }

    function renderIcicle(group, assemblies, box) {
        const asmItems = assemblies.map(asm => {
            const allTypes = asm.namespaces.flatMap(ns => ns.types);
            return { asm, stats: computeContainerStats(allTypes) };
        });

        const totalWeight = asmItems.reduce((s, x) => s + x.stats.weight, 0);
        if (totalWeight <= 0) return;

        const rowGap = 3;
        const hAsm = Math.max(24, Math.min(34, box.h * 0.16));
        const hNs = Math.max(22, Math.min(30, box.h * 0.15));
        const yAsm = box.y;
        const yNs = yAsm + hAsm + rowGap;
        const yTypes = yNs + hNs + rowGap;
        const hTypes = Math.max(30, box.y + box.h - yTypes);

        let curX = box.x;
        for (const { asm, stats } of asmItems) {
            const wAsm = (stats.weight / totalWeight) * box.w;
            if (wAsm < 0.5) {
                curX += wAsm;
                continue;
            }

            // Assembly bar
            const asmFill = state.spotlight ? containerTint(stats) : (state.assemblyColor.get(asm.id) || '#e2e8f0');
            const asmRect = svgEl('rect', {
                x: curX,
                y: yAsm,
                width: Math.max(0.5, wAsm - 1.5),
                height: hAsm,
                rx: 3,
                fill: asmFill,
                stroke: stats.reached > 0 ? '#64748b' : '#cbd5e1',
                'stroke-width': 1,
                class: 'map-rect'
            });
            asmRect.addEventListener('click', () => {
                state.zoomScope = { level: 'assembly', id: asm.id };
                renderBreadcrumbs();
                renderMacroMap();
            });
            attachContainerTooltip(asmRect, `Assembly: ${asm.name}`, stats);
            group.appendChild(asmRect);

            if (wAsm > 38) {
                const labelText = state.spotlight && stats.reached > 0
                    ? `${asm.name} (${stats.reached}/${stats.total})`
                    : asm.name;
                appendFittedLabel(group, labelText, curX + 5, yAsm + hAsm / 2 + 4, wAsm - 10, '#0f172a', 11, true);
            }

            // Namespaces inside assembly
            let nsX = curX;
            const nsItems = asm.namespaces.map(ns => ({ ns, stats: computeContainerStats(ns.types) }));
            const asmTotalW = nsItems.reduce((s, x) => s + x.stats.weight, 0);

            for (const { ns, stats: nsStats } of nsItems) {
                const wNs = (nsStats.weight / asmTotalW) * wAsm;
                if (wNs < 0.4) {
                    nsX += wNs;
                    continue;
                }

                const nsRect = svgEl('rect', {
                    x: nsX,
                    y: yNs,
                    width: Math.max(0.5, wNs - 1),
                    height: hNs,
                    rx: 2,
                    fill: containerTint(nsStats),
                    stroke: '#cbd5e1',
                    'stroke-width': 0.8,
                    class: 'map-rect'
                });
                nsRect.addEventListener('click', () => {
                    state.zoomScope = { level: 'namespace', id: ns.id };
                    renderBreadcrumbs();
                    renderMacroMap();
                });
                attachContainerTooltip(nsRect, `Namespace: ${ns.name}`, nsStats);
                group.appendChild(nsRect);

                if (wNs > 36) {
                    appendFittedLabel(group, ns.name, nsX + 4, yNs + hNs / 2 + 3.5, wNs - 8, '#334155', 10.5, false);
                }

                // Types inside namespace
                let tX = nsX;
                const nsTotalW = ns.types.reduce((s, t) => s + getTypeWeight(t), 0);

                for (const t of ns.types) {
                    const tw = (getTypeWeight(t) / nsTotalW) * wNs;
                    const drawW = Math.max(0.6, tw - (tw > 2.5 ? 0.8 : 0));
                    drawTypeTile(group, t, tX, yTypes, drawW, hTypes, true);
                    tX += tw;
                }

                nsX += wNs;
            }

            curX += wAsm;
        }
    }

    // Squarified Treemap (Bruls-Huizing-van Wijk)
    function squarify(items, x, y, w, h) {
        const results = [];
        if (items.length === 0 || w <= 0 || h <= 0) {
            return results;
        }

        const total = items.reduce((s, it) => s + it.value, 0);
        if (total <= 0) return results;

        const sorted = [...items].sort((a, b) => b.value - a.value);
        const areaScale = (w * h) / total;
        const scaled = sorted.map(it => ({ ...it, area: it.value * areaScale }));

        let rx = x, ry = y, rw = w, rh = h;
        let idx = 0;

        while (idx < scaled.length) {
            const shortSide = Math.min(rw, rh);
            if (shortSide <= 0) break;

            const row = [scaled[idx++]];
            let rowSum = row[0].area;
            let bestWorst = worstAspect(row, rowSum, shortSide);

            while (idx < scaled.length) {
                const next = scaled[idx];
                const newSum = rowSum + next.area;
                const candidate = worstAspect([...row, next], newSum, shortSide);
                if (candidate <= bestWorst) {
                    row.push(next);
                    rowSum = newSum;
                    bestWorst = candidate;
                    idx++;
                } else {
                    break;
                }
            }

            // Lay out row along the short side
            if (rw >= rh) {
                const stripW = rowSum / rh;
                let cy = ry;
                for (const item of row) {
                    const itemH = stripW > 0 ? item.area / stripW : 0;
                    results.push({ data: item.data, x: rx, y: cy, w: stripW, h: itemH });
                    cy += itemH;
                }
                rx += stripW;
                rw -= stripW;
            } else {
                const stripH = rowSum / rw;
                let cx = rx;
                for (const item of row) {
                    const itemW = stripH > 0 ? item.area / stripH : 0;
                    results.push({ data: item.data, x: cx, y: ry, w: itemW, h: stripH });
                    cx += itemW;
                }
                ry += stripH;
                rh -= stripH;
            }
        }

        return results;
    }

    function worstAspect(row, sumArea, side) {
        if (sumArea <= 0 || side <= 0) return Infinity;
        let maxA = 0, minA = Infinity;
        for (const r of row) {
            if (r.area > maxA) maxA = r.area;
            if (r.area < minA) minA = r.area;
        }
        const s2 = side * side;
        const sum2 = sumArea * sumArea;
        return Math.max((s2 * maxA) / sum2, sum2 / (s2 * Math.max(minA, 1e-6)));
    }

    function renderTreemap(group, assemblies, box) {
        const asmNodes = assemblies.map(asm => {
            const types = asm.namespaces.flatMap(ns => ns.types);
            const stats = computeContainerStats(types);
            return { data: { asm, stats }, value: stats.weight };
        });

        const asmRects = squarify(asmNodes, box.x, box.y, box.w, box.h);
        for (const ar of asmRects) {
            const { asm, stats } = ar.data;
            const pad = 2;
            const x = ar.x + pad;
            const y = ar.y + pad;
            const w = Math.max(1, ar.w - pad * 2);
            const h = Math.max(1, ar.h - pad * 2);
            const headerH = h > 34 && w > 40 ? 17 : 0;

            const frame = svgEl('rect', {
                x, y, width: w, height: h, rx: 3,
                fill: '#f1f5f9',
                stroke: stats.reached > 0 ? '#64748b' : '#cbd5e1',
                'stroke-width': 1
            });
            group.appendChild(frame);

            if (headerH > 0) {
                const hdr = svgEl('rect', {
                    x, y, width: w, height: headerH, rx: 2,
                    fill: containerTint(stats),
                    class: 'map-rect'
                });
                hdr.addEventListener('click', () => {
                    state.zoomScope = { level: 'assembly', id: asm.id };
                    renderBreadcrumbs();
                    renderMacroMap();
                });
                attachContainerTooltip(hdr, `Assembly: ${asm.name}`, stats);
                group.appendChild(hdr);
                const lbl = state.spotlight && stats.reached > 0
                    ? `${asm.name} (${stats.reached}/${stats.total})`
                    : asm.name;
                appendFittedLabel(group, lbl, x + 4, y + 12, w - 8, '#0f172a', 10.5, true);
            }

            const innerBox = { x: x + 1, y: y + headerH + 1, w: Math.max(1, w - 2), h: Math.max(1, h - headerH - 2) };
            const nsNodes = asm.namespaces.map(ns => {
                const nsStats = computeContainerStats(ns.types);
                return { data: { ns, stats: nsStats }, value: nsStats.weight };
            });

            const nsRects = squarify(nsNodes, innerBox.x, innerBox.y, innerBox.w, innerBox.h);
            for (const nr of nsRects) {
                const { ns } = nr.data;
                const typeNodes = ns.types.map(t => ({ data: t, value: getTypeWeight(t) }));
                const tRects = squarify(typeNodes, nr.x + 0.5, nr.y + 0.5, Math.max(1, nr.w - 1), Math.max(1, nr.h - 1));
                for (const tr of tRects) {
                    drawTypeTile(group, tr.data, tr.x, tr.y, Math.max(0.8, tr.w - 0.8), Math.max(0.8, tr.h - 0.8), false);
                }
            }
        }
    }

    function drawTypeTile(group, t, x, y, w, h, allowVerticalLabel) {
        const fill = getTypeFillColor(t);
        const sp = state.spotlight;
        const isSelected = state.selectedTypeId === t.id;
        const isCycle = Boolean(sp && sp.cycleIds.has(t.id) && state.direction !== 'both');

        const tile = svgEl('rect', {
            x, y, width: w, height: h,
            rx: w > 6 && h > 6 ? 1.5 : 0,
            fill,
            stroke: isSelected ? '#0f172a' : (t.id === state.startTypeId ? '#b45309' : '#ffffff'),
            'stroke-width': isSelected ? 2 : (t.id === state.startTypeId ? 1.8 : 0.7),
            class: 'map-rect' + (isSelected ? ' selected' : ''),
            'data-type-id': t.id
        });

        tile.addEventListener('mouseenter', (ev) => onTypeHover(t.id, ev));
        tile.addEventListener('mousemove', moveTooltip);
        tile.addEventListener('mouseleave', onTypeLeave);
        tile.addEventListener('click', (ev) => {
            ev.stopPropagation();
            if (!state.startTypeId) {
                setStartType(t.id, true);
            } else {
                state.selectedTypeId = t.id;
                selectTypeInHost(t.id);
                renderMacroMap();
                renderPathStory();
                if (state.flowMode === 'subway') {
                    renderSubway();
                }
            }
        });
        tile.addEventListener('dblclick', (ev) => {
            ev.stopPropagation();
            setStartType(t.id, true);
        });
        tile.addEventListener('contextmenu', (ev) => openContextMenu(ev, t.id));

        group.appendChild(tile);

        // Subtle coral top stripe for cycle nodes in outgoing/incoming mode
        if (isCycle && w > 2 && h > 8) {
            group.appendChild(svgEl('rect', {
                x: x + 0.5,
                y: y + 0.5,
                width: Math.max(1, w - 1),
                height: 3.2,
                fill: '#dc2626',
                'pointer-events': 'none'
            }));
        }

        state.mapTypeRects.set(t.id, { x, y, w, h, cx: x + w / 2, cy: y + h / 2 });

        // Label inside tile
        const textColor = isDarkFill(fill) ? '#ffffff' : '#0f172a';
        if (w >= 44 && h >= 16) {
            appendFittedLabel(group, t.name, x + 4, y + Math.min(h / 2 + 3.5, 16), w - 8, textColor, 10.5, t.id === state.startTypeId);
        } else if (allowVerticalLabel && w >= 13 && h >= 44) {
            const txt = svgEl('text', {
                x: x + w / 2 + 3,
                y: y + 6,
                fill: textColor,
                'font-size': 9.5,
                class: 'map-label',
                transform: `rotate(90 ${x + w / 2 + 3} ${y + 6})`
            });
            const maxChars = Math.max(3, Math.floor((h - 12) / 5.5));
            txt.textContent = truncate(t.name, maxChars);
            group.appendChild(txt);
        }
    }

    function appendFittedLabel(group, text, x, y, maxW, color, fontSize, bold) {
        const approxCharW = fontSize * 0.58;
        const maxChars = Math.floor(maxW / approxCharW);
        if (maxChars < 2) return;

        const txt = svgEl('text', {
            x, y,
            fill: color,
            'font-size': fontSize,
            'font-weight': bold ? '600' : '400',
            class: 'map-label'
        });
        txt.textContent = truncate(text, maxChars);
        group.appendChild(txt);
    }

    // ==================== Shortest-Path Overlay on Macro-Map ====================
    function renderMapPathOverlay() {
        const overlay = el.mapSvg.querySelector('#map-path-layer');
        if (!overlay) return;
        overlay.innerHTML = '';

        // Clear previous path-node borders
        el.mapSvg.querySelectorAll('.map-rect.path-node').forEach(r => r.classList.remove('path-node'));

        const focusId = state.hoveredTypeId || state.selectedTypeId;
        const path = getShortestPath(focusId);
        if (!path || path.nodes.length < 2) {
            return;
        }

        // Highlight rectangles along the path
        for (const nid of path.nodes) {
            const rectNode = el.mapSvg.querySelector(`.map-rect[data-type-id="${CSS.escape(nid)}"]`);
            if (rectNode) {
                rectNode.classList.add('path-node');
            }
        }

        // Draw curved Bézier arcs between consecutive nodes visible on the map
        for (let i = 0; i < path.edges.length; i++) {
            const edge = path.edges[i];
            const fromRect = state.mapTypeRects.get(edge.fromId);
            const toRect = state.mapTypeRects.get(edge.toId);
            if (!fromRect || !toRect) continue;

            const dx = toRect.cx - fromRect.cx;
            const dy = toRect.cy - fromRect.cy;
            const dist = Math.hypot(dx, dy);
            const lift = Math.min(75, Math.max(22, dist * 0.28));
            const mx = (fromRect.cx + toRect.cx) / 2;
            const my = Math.min(fromRect.cy, toRect.cy) - lift;
            const d = `M ${fromRect.cx} ${fromRect.cy} Q ${mx} ${Math.max(8, my)} ${toRect.cx} ${toRect.cy}`;

            // White halo for contrast over any color
            overlay.appendChild(svgEl('path', {
                d,
                fill: 'none',
                stroke: 'rgba(255,255,255,0.9)',
                'stroke-width': 4.8,
                'stroke-linecap': 'round'
            }));

            // Main colored arc
            overlay.appendChild(svgEl('path', {
                d,
                fill: 'none',
                stroke: edge.isBridge ? '#7c3aed' : '#ea580c',
                'stroke-width': 2.3,
                'stroke-dasharray': edge.isBridge ? '5,3' : '',
                'stroke-linecap': 'round',
                'marker-end': edge.isBridge ? 'url(#path-arrow-bridge)' : 'url(#path-arrow-normal)'
            }));
        }

        // Draw numbered step dots
        path.nodes.forEach((nid, idx) => {
            const r = state.mapTypeRects.get(nid);
            if (!r) return;
            const isStart = idx === 0;
            const isEnd = idx === path.nodes.length - 1;
            const fill = isStart ? '#f59e0b' : (isEnd ? '#ea580c' : '#0f172a');

            overlay.appendChild(svgEl('circle', {
                cx: r.cx,
                cy: r.cy,
                r: 8.5,
                fill,
                stroke: '#ffffff',
                'stroke-width': 2
            }));
            const lbl = svgEl('text', {
                x: r.cx,
                y: r.cy + 3.2,
                'text-anchor': 'middle',
                fill: '#ffffff',
                'font-size': 9.5,
                'font-weight': '700'
            });
            lbl.textContent = String(idx);
            overlay.appendChild(lbl);
        });
    }

    function renderPathStory() {
        const focusId = state.hoveredTypeId || state.selectedTypeId;
        const path = getShortestPath(focusId);

        if (!path || !state.startTypeId || (path.nodes.length === 1 && !state.selectedTypeId)) {
            el.pathStory.classList.add('hidden');
            return;
        }

        el.pathStory.classList.remove('hidden');
        el.pathStorySteps.innerHTML = '';

        path.nodes.forEach((nid, idx) => {
            const t = state.typesById.get(nid);
            if (!t) return;

            if (idx > 0) {
                const edge = path.edges[idx - 1];
                const arrow = document.createElement('span');
                arrow.className = 'story-arrow' + (edge.isBridge ? ' is-bridge' : '');
                const kindLabel = edge.isBridge ? '⇢ impl' : (edge.kinds[0] || '→');
                const dirSymbol = path.dir === 'incoming' ? '←' : '→';
                arrow.textContent = edge.isBridge ? '⇢ impl ⇢' : `${dirSymbol} ${kindLabel} ${dirSymbol}`;
                el.pathStorySteps.appendChild(arrow);
            }

            const nodeChip = document.createElement('button');
            nodeChip.className = 'story-node' +
                (idx === 0 ? ' is-start' : '') +
                (idx === path.nodes.length - 1 && idx > 0 ? ' is-target' : '');
            nodeChip.title = `${t.fullName} (Klick: auswählen, Doppelklick: als Startpunkt)`;
            nodeChip.innerHTML = `<span class="type-badge type-${escapeHtml(t.elementType)}" style="width:14px;height:14px;font-size:9px">${TYPE_BADGE_LETTER[t.elementType] || 'T'}</span>${escapeHtml(t.name)}`;
            nodeChip.addEventListener('click', () => {
                state.selectedTypeId = nid;
                selectTypeInHost(nid);
                renderMacroMap();
                renderPathStory();
            });
            nodeChip.addEventListener('dblclick', () => setStartType(nid, true));
            el.pathStorySteps.appendChild(nodeChip);
        });

        // Quick actions for the focused node / path
        el.pathStoryActions.innerHTML = '';
        const targetId = path.nodes[path.nodes.length - 1];
        const target = state.typesById.get(targetId);

        if (path.nodes.length >= 2) {
            const btnExp = createStoryBtn('Pfad → Explorer', true, () => sendIdsToExplorer(path.nodes));
            el.pathStoryActions.appendChild(btnExp);
        }
        if (targetId !== state.startTypeId) {
            el.pathStoryActions.appendChild(createStoryBtn('★ Start', false, () => setStartType(targetId, true)));
        }
        el.pathStoryActions.appendChild(createStoryBtn('Baum', false, () => postToHost({ type: 'locateInTree', id: targetId })));
        if (target && target.hasSourceLocation) {
            el.pathStoryActions.appendChild(createStoryBtn('Code', false, () => postToHost({ type: 'previewCode', id: targetId })));
        }
    }

    function createStoryBtn(label, primary, onClick) {
        const b = document.createElement('button');
        b.className = 'story-btn' + (primary ? ' primary' : '');
        b.textContent = label;
        b.addEventListener('click', onClick);
        return b;
    }

    // ==================== Flow Pane (Subway Swimlanes & Trace Columns) ====================
    function renderFlowPane() {
        if (state.layout === 'map') {
            return;
        }
        if (state.flowMode === 'subway') {
            el.subwayStage.classList.remove('hidden');
            el.traceStage.classList.add('hidden');
            el.subwayControls.classList.remove('hidden');
            el.traceControls.classList.add('hidden');
            renderSubway();
        } else {
            el.subwayStage.classList.add('hidden');
            el.traceStage.classList.remove('hidden');
            el.subwayControls.classList.add('hidden');
            el.traceControls.classList.remove('hidden');
            renderTraceColumns();
        }
    }

    function renderSubway() {
        const sp = state.spotlight;
        if (!sp) {
            el.subwayPrompt.classList.remove('hidden');
            el.subwayScroll.classList.add('hidden');
            el.subwayUtilDrawer.classList.add('hidden');
            return;
        }

        el.subwayPrompt.classList.add('hidden');
        el.subwayScroll.classList.remove('hidden');

        // Determine visible node set
        let visibleIds = new Set(sp.activeIds);
        if (state.focusSelectedOnly && state.selectedTypeId && sp.activeIds.has(state.selectedTypeId)) {
            const path = getShortestPath(state.selectedTypeId);
            if (path) {
                visibleIds = new Set(path.nodes);
                // Also include direct next-hop children of selected node for context
                const dir = state.direction === 'incoming' ? 'incoming' : 'outgoing';
                for (const nb of getNeighbors(state.selectedTypeId, dir)) {
                    if (sp.activeIds.has(nb.targetId)) {
                        visibleIds.add(nb.targetId);
                    }
                }
            }
        }

        // Group nodes by (laneId, hop)
        const lanesMap = new Map(); // laneId -> { id, name, minHop, hopSum, count, byHop: Map<hop, type[]> }
        let maxHopFound = 0;

        for (const id of visibleIds) {
            const t = state.typesById.get(id);
            if (!t) continue;
            const hop = sp.primaryDist.get(id) ?? 0;
            if (hop > maxHopFound) maxHopFound = hop;

            const laneId = state.laneBy === 'namespace' ? t.namespaceId : t.assemblyId;
            const laneName = state.laneBy === 'namespace'
                ? `${t.assemblyName} · ${t.namespaceName}`
                : t.assemblyName;

            let lane = lanesMap.get(laneId);
            if (!lane) {
                lane = { id: laneId, name: laneName, minHop: hop, hopSum: 0, count: 0, byHop: new Map() };
                lanesMap.set(laneId, lane);
            }
            if (hop < lane.minHop) lane.minHop = hop;
            lane.hopSum += hop;
            lane.count++;

            if (!lane.byHop.has(hop)) lane.byHop.set(hop, []);
            lane.byHop.get(hop).push(t);
        }

        // Order lanes: Start lane at top, then by minHop, then avgHop, then name
        const lanes = [...lanesMap.values()].sort((a, b) => {
            if (a.minHop !== b.minHop) return a.minHop - b.minHop;
            const avgA = a.hopSum / a.count;
            const avgB = b.hopSum / b.count;
            if (Math.abs(avgA - avgB) > 0.05) return avgA - avgB;
            return a.name.localeCompare(b.name);
        });

        // Layout constants
        const laneLabelW = state.laneBy === 'namespace' ? 210 : 168;
        const colW = 212;
        const cardW = 166;
        const cardH = 26;
        const cardGap = 6;
        const headerH = 32;
        const lanePadY = 12;

        // Compute Y geometry for each lane
        let curY = headerH;
        const laneGeom = [];
        const stationPos = new Map(); // typeId -> { x, y, w, h, hop, laneId }
        const hiddenInCells = [];

        for (const lane of lanes) {
            let maxCardsInLane = 1;
            for (const [hop, list] of lane.byHop) {
                // Sort cards: Start first, selected second, then higher degree/name
                list.sort((a, b) => {
                    if (a.id === sp.startId) return -1;
                    if (b.id === sp.startId) return 1;
                    if (a.id === state.selectedTypeId) return -1;
                    if (b.id === state.selectedTypeId) return 1;
                    return (b.fanOut + b.fanIn) - (a.fanOut + a.fanIn) || a.name.localeCompare(b.name);
                });

                const cellKey = `${lane.id}::${hop}`;
                const expanded = state.expandedCells.has(cellKey);
                const shownCount = expanded ? list.length : Math.min(list.length, MAX_CARDS_PER_CELL);
                const rowsNeeded = shownCount + (!expanded && list.length > MAX_CARDS_PER_CELL ? 1 : 0);
                if (rowsNeeded > maxCardsInLane) maxCardsInLane = rowsNeeded;
            }

            const laneH = Math.max(54, lanePadY * 2 + maxCardsInLane * cardH + Math.max(0, maxCardsInLane - 1) * cardGap);
            laneGeom.push({ lane, y: curY, h: laneH });

            for (const [hop, list] of lane.byHop) {
                const cellKey = `${lane.id}::${hop}`;
                const expanded = state.expandedCells.has(cellKey);
                const visibleList = expanded ? list : list.slice(0, MAX_CARDS_PER_CELL);
                const x = laneLabelW + hop * colW + 16;

                visibleList.forEach((t, i) => {
                    const y = curY + lanePadY + i * (cardH + cardGap);
                    stationPos.set(t.id, { x, y, w: cardW, h: cardH, hop, laneId: lane.id, type: t });
                });

                if (!expanded && list.length > MAX_CARDS_PER_CELL) {
                    const y = curY + lanePadY + visibleList.length * (cardH + cardGap);
                    hiddenInCells.push({
                        cellKey,
                        x, y, w: cardW, h: 22,
                        moreCount: list.length - MAX_CARDS_PER_CELL
                    });
                }
            }

            curY += laneH;
        }

        const totalW = Math.max(el.subwayScroll.clientWidth - 2, laneLabelW + (maxHopFound + 1) * colW + 40);
        const totalH = Math.max(el.subwayScroll.clientHeight - 2, curY + 16);

        const svg = el.subwaySvg;
        svg.setAttribute('width', totalW);
        svg.setAttribute('height', totalH);
        svg.setAttribute('viewBox', `0 0 ${totalW} ${totalH}`);
        svg.innerHTML = '';

        // Defs for subway arrowheads
        const defs = svgEl('defs');
        defs.innerHTML = `
            <marker id="sub-arrow" viewBox="0 0 8 8" refX="7" refY="4" markerWidth="5" markerHeight="5" orient="auto">
                <path d="M 0 1 L 7 4 L 0 7 z" fill="#64748b" />
            </marker>
            <marker id="sub-arrow-bridge" viewBox="0 0 8 8" refX="7" refY="4" markerWidth="5" markerHeight="5" orient="auto">
                <path d="M 0 1 L 7 4 L 0 7 z" fill="#7c3aed" />
            </marker>
            <marker id="sub-arrow-back" viewBox="0 0 8 8" refX="7" refY="4" markerWidth="5" markerHeight="5" orient="auto">
                <path d="M 0 1 L 7 4 L 0 7 z" fill="#dc2626" />
            </marker>
        `;
        svg.appendChild(defs);

        // Background lane bands
        const bgLayer = svgEl('g');
        const edgeLayer = svgEl('g', { id: 'subway-edges' });
        const nodeLayer = svgEl('g', { id: 'subway-nodes' });
        svg.appendChild(bgLayer);
        svg.appendChild(edgeLayer);
        svg.appendChild(nodeLayer);

        // Column headers
        bgLayer.appendChild(svgEl('rect', { x: 0, y: 0, width: totalW, height: headerH, fill: '#f1f5f9' }));
        bgLayer.appendChild(svgEl('line', { x1: 0, y1: headerH, x2: totalW, y2: headerH, stroke: '#cbd5e1', 'stroke-width': 1 }));

        const lblModule = svgEl('text', {
            x: 12, y: 20, fill: '#475569', 'font-size': 11, 'font-weight': '700'
        });
        lblModule.textContent = state.laneBy === 'namespace' ? 'MODUL (NAMESPACE)' : 'MODUL (ASSEMBLY)';
        bgLayer.appendChild(lblModule);

        for (let h = 0; h <= maxHopFound; h++) {
            const cx = laneLabelW + h * colW;
            bgLayer.appendChild(svgEl('line', {
                x1: cx, y1: 0, x2: cx, y2: totalH,
                stroke: '#e2e8f0', 'stroke-width': 1, 'stroke-dasharray': h === 0 ? '' : '3,3'
            }));

            const colTitle = svgEl('text', {
                x: cx + 16, y: 20,
                fill: h === 0 ? '#b45309' : '#334155',
                'font-size': 11,
                'font-weight': '700'
            });
            const dirTag = state.direction === 'incoming' ? ' ←' : (state.direction === 'both' ? ' ↔' : '');
            colTitle.textContent = h === 0 ? '★ HOP 0 (START)' : `HOP ${h}${dirTag}`;
            bgLayer.appendChild(colTitle);
        }

        // Lane stripes and left labels
        laneGeom.forEach(({ lane, y, h }, idx) => {
            bgLayer.appendChild(svgEl('rect', {
                x: 0, y, width: totalW, height: h,
                fill: idx % 2 === 0 ? '#ffffff' : '#f8fafc'
            }));
            bgLayer.appendChild(svgEl('line', {
                x1: 0, y1: y + h, x2: totalW, y2: y + h,
                stroke: '#e2e8f0', 'stroke-width': 1
            }));

            // Accent bar on left
            const accentColor = state.assemblyColor.get(lane.id) || '#cbd5e1';
            bgLayer.appendChild(svgEl('rect', {
                x: 0, y: y + 1, width: 4, height: h - 2,
                fill: accentColor
            }));

            const label = svgEl('text', {
                x: 12, y: y + 22,
                fill: '#0f172a', 'font-size': 11.5, 'font-weight': '600'
            });
            label.textContent = truncate(lane.name, state.laneBy === 'namespace' ? 28 : 22);
            bgLayer.appendChild(label);

            const sub = svgEl('text', {
                x: 12, y: y + 36,
                fill: '#64748b', 'font-size': 10
            });
            sub.textContent = `${lane.count} Typ${lane.count === 1 ? '' : 'en'}`;
            bgLayer.appendChild(sub);
        });

        // Collect edges between visible stations
        const drawnEdges = [];
        const seenEdgeKeys = new Set();
        const dirsToWalk = state.direction === 'both'
            ? ['outgoing', 'incoming']
            : [state.direction === 'incoming' ? 'incoming' : 'outgoing'];

        for (const [sourceId, sPos] of stationPos) {
            for (const dir of dirsToWalk) {
                const nbs = getNeighbors(sourceId, dir);
                for (const nb of nbs) {
                    const tPos = stationPos.get(nb.targetId);
                    if (!tPos) continue;
                    const key = `${sourceId}->${nb.targetId}:${nb.isBridge}:${dir}`;
                    if (seenEdgeKeys.has(key)) continue;
                    seenEdgeKeys.add(key);

                    const isForward = tPos.hop > sPos.hop;
                    if (!isForward && !state.showBackEdges) continue;
                    // In 'both' mode, avoid duplicating reverse edges when forward direction already drew them
                    if (state.direction === 'both' && !isForward && seenEdgeKeys.has(`${nb.targetId}->${sourceId}:${nb.isBridge}:outgoing`)) {
                        continue;
                    }

                    drawnEdges.push({
                        fromId: sourceId,
                        toId: nb.targetId,
                        sPos,
                        tPos,
                        isBridge: nb.isBridge,
                        isForward
                    });
                }
            }
        }

        // Draw edges
        for (const e of drawnEdges) {
            let d;
            if (e.isForward) {
                const x1 = e.sPos.x + e.sPos.w;
                const y1 = e.sPos.y + e.sPos.h / 2;
                const x2 = e.tPos.x;
                const y2 = e.tPos.y + e.tPos.h / 2;
                const dx = Math.max(24, (x2 - x1) * 0.48);
                d = `M ${x1} ${y1} C ${x1 + dx} ${y1}, ${x2 - dx} ${y2}, ${x2} ${y2}`;
            } else {
                // Backward or same-hop edge (cycle / cross-link)
                const x1 = e.sPos.x + e.sPos.w / 2;
                const y1 = e.sPos.y;
                const x2 = e.tPos.x + e.tPos.w / 2;
                const y2 = e.tPos.y;
                const lift = e.sPos.hop === e.tPos.hop ? 16 : 26;
                const cy = Math.min(y1, y2) - lift;
                d = `M ${x1} ${y1} C ${x1} ${cy}, ${x2} ${cy}, ${x2} ${y2}`;
            }

            const stroke = !e.isForward ? '#ef4444' : (e.isBridge ? '#7c3aed' : '#94a3b8');
            const marker = !e.isForward ? 'url(#sub-arrow-back)' : (e.isBridge ? 'url(#sub-arrow-bridge)' : 'url(#sub-arrow)');
            const pathEl = svgEl('path', {
                d,
                stroke,
                'stroke-width': e.isBridge ? 1.6 : (!e.isForward ? 1.3 : 1.3),
                'stroke-dasharray': e.isBridge ? '5,3' : (!e.isForward ? '3,3' : ''),
                opacity: !e.isForward ? 0.55 : 0.65,
                'marker-end': marker,
                class: 'subway-edge',
                'data-from': e.fromId,
                'data-to': e.toId
            });
            edgeLayer.appendChild(pathEl);
        }

        // Draw station cards
        for (const [id, pos] of stationPos) {
            const t = pos.type;
            const isStart = id === sp.startId;
            const isSelected = id === state.selectedTypeId;
            const isCycle = sp.cycleIds.has(id);
            const isIface = t.elementType === 'Interface';

            const g = svgEl('g', {
                class: 'station-group' + (isSelected ? ' selected' : ''),
                'data-type-id': id
            });

            const fill = isStart ? '#fef3c7' : (isIface ? '#faf5ff' : '#ffffff');
            const border = isStart ? '#f59e0b' : (isCycle ? '#ef4444' : (isIface ? '#a855f7' : '#cbd5e1'));

            g.appendChild(svgEl('rect', {
                x: pos.x,
                y: pos.y,
                width: pos.w,
                height: pos.h,
                rx: 6,
                fill,
                stroke: border,
                'stroke-width': isStart ? 1.8 : 1.1,
                class: 'station-card'
            }));

            // Type color badge
            const badgeColor = getTypeBadgeColor(t.elementType);
            g.appendChild(svgEl('rect', {
                x: pos.x + 5,
                y: pos.y + 5,
                width: 16,
                height: 16,
                rx: 3.5,
                fill: badgeColor
            }));
            const bTxt = svgEl('text', {
                x: pos.x + 13,
                y: pos.y + 16.5,
                'text-anchor': 'middle',
                fill: '#ffffff',
                'font-size': 9.5,
                'font-weight': '700'
            });
            bTxt.textContent = TYPE_BADGE_LETTER[t.elementType] || 'T';
            g.appendChild(bTxt);

            // Station name
            const nameTxt = svgEl('text', {
                x: pos.x + 26,
                y: pos.y + 16.5,
                fill: '#0f172a',
                'font-size': 11,
                'font-weight': isStart ? '700' : '600'
            });
            nameTxt.textContent = truncate(t.name, isCycle ? 17 : 20);
            g.appendChild(nameTxt);

            if (isCycle) {
                const cyc = svgEl('text', {
                    x: pos.x + pos.w - 10,
                    y: pos.y + 16.5,
                    'text-anchor': 'middle',
                    fill: '#dc2626',
                    'font-size': 11,
                    'font-weight': '700'
                });
                cyc.textContent = '⟳';
                g.appendChild(cyc);
            }

            g.addEventListener('mouseenter', (ev) => {
                highlightSubwayStation(id);
                onTypeHover(id, ev);
            });
            g.addEventListener('mousemove', moveTooltip);
            g.addEventListener('mouseleave', () => {
                clearSubwayHighlight();
                onTypeLeave();
            });
            g.addEventListener('click', (ev) => {
                ev.stopPropagation();
                state.selectedTypeId = id;
                selectTypeInHost(id);
                renderMacroMap();
                renderPathStory();
                renderSubway();
            });
            g.addEventListener('dblclick', (ev) => {
                ev.stopPropagation();
                setStartType(id, true);
            });
            g.addEventListener('contextmenu', (ev) => openContextMenu(ev, id));

            nodeLayer.appendChild(g);
        }

        // Draw "+ N weitere" pills for capped cells
        for (const pill of hiddenInCells) {
            const g = svgEl('g', { class: 'cell-more-pill' });
            g.appendChild(svgEl('rect', {
                x: pill.x, y: pill.y, width: pill.w, height: pill.h, rx: 11,
                fill: '#f1f5f9', stroke: '#cbd5e1', 'stroke-width': 1
            }));
            const txt = svgEl('text', {
                x: pill.x + pill.w / 2, y: pill.y + 14.5,
                'text-anchor': 'middle', fill: '#2563eb', 'font-size': 10.5, 'font-weight': '600'
            });
            txt.textContent = `+ ${pill.moreCount} weitere anzeigen`;
            g.appendChild(txt);
            g.addEventListener('click', () => {
                state.expandedCells.add(pill.cellKey);
                renderSubway();
            });
            nodeLayer.appendChild(g);
        }

        renderUtilitiesDrawer();
    }

    function highlightSubwayStation(typeId) {
        const path = getShortestPath(typeId);
        const keepNodes = new Set(path ? path.nodes : [typeId]);

        // Also highlight direct outgoing/incoming edges attached to typeId
        const edges = el.subwaySvg.querySelectorAll('.subway-edge');
        edges.forEach(edge => {
            const f = edge.getAttribute('data-from');
            const t = edge.getAttribute('data-to');
            const onPath = path && path.edges.some(pe => pe.fromId === f && pe.toId === t);
            const incident = f === typeId || t === typeId;
            if (onPath || incident) {
                edge.classList.add('highlighted');
                edge.classList.remove('dimmed');
                keepNodes.add(f);
                keepNodes.add(t);
            } else {
                edge.classList.add('dimmed');
                edge.classList.remove('highlighted');
            }
        });

        el.subwaySvg.querySelectorAll('.station-group').forEach(g => {
            const id = g.getAttribute('data-type-id');
            g.classList.toggle('dimmed', !keepNodes.has(id));
        });
    }

    function clearSubwayHighlight() {
        el.subwaySvg.querySelectorAll('.subway-edge').forEach(e => {
            e.classList.remove('dimmed', 'highlighted');
        });
        el.subwaySvg.querySelectorAll('.station-group').forEach(g => {
            g.classList.remove('dimmed');
        });
    }

    function renderUtilitiesDrawer() {
        const sp = state.spotlight;
        if (!sp || !state.foldUtilities || sp.foldedUtilities.size === 0) {
            el.subwayUtilDrawer.classList.add('hidden');
            return;
        }

        const utils = [...sp.foldedUtilities.values()]
            .map(u => ({ ...u, type: state.typesById.get(u.id) }))
            .filter(u => u.type)
            .sort((a, b) => b.type.fanIn - a.type.fanIn);

        el.subwayUtilDrawer.classList.remove('hidden');
        const preview = utils.slice(0, 5).map(u => `${u.type.name} (${u.type.fanIn})`).join(', ');
        const more = utils.length > 5 ? `, +${utils.length - 5} …` : '';

        el.subwayUtilDrawer.innerHTML = `
            <div class="util-drawer-header">
                <span><strong>&#8862; ${utils.length} gefaltete Utilities</strong> (nicht weiter verfolgt): ${escapeHtml(preview + more)}</span>
                <span class="link-btn">${state.utilitiesDrawerOpen ? 'Einklappen ▲' : 'Alle zeigen ▼'}</span>
            </div>
            <div class="util-drawer-list ${state.utilitiesDrawerOpen ? '' : 'hidden'}"></div>
        `;

        el.subwayUtilDrawer.querySelector('.util-drawer-header').addEventListener('click', () => {
            state.utilitiesDrawerOpen = !state.utilitiesDrawerOpen;
            renderUtilitiesDrawer();
        });

        if (state.utilitiesDrawerOpen) {
            const listEl = el.subwayUtilDrawer.querySelector('.util-drawer-list');
            for (const u of utils) {
                const chip = document.createElement('button');
                chip.className = 'util-chip';
                chip.title = `${u.type.fullName} · Fan-In ${u.type.fanIn} · Klick: als Startpunkt setzen`;
                chip.textContent = `${u.type.name} (Fan-In ${u.type.fanIn})`;
                chip.addEventListener('click', () => setStartType(u.id, true));
                listEl.appendChild(chip);
            }
        }
    }

    // ==================== Expanding Trace Columns (Miller-Columns) ====================
    function renderTraceColumns() {
        if (!state.startTypeId || !state.typesById.has(state.startTypeId)) {
            el.tracePrompt.classList.remove('hidden');
            el.traceScroll.classList.add('hidden');
            el.traceSummary.textContent = '';
            return;
        }

        el.tracePrompt.classList.add('hidden');
        el.traceScroll.classList.remove('hidden');

        if (state.traceColumns.length === 0) {
            state.traceColumns = [{ selectedIds: [state.startTypeId], expandedUtilities: false }];
        }

        el.traceColumns.innerHTML = '';

        // Track trail IDs so cycles in the current trace are immediately visible
        const seenEarlier = new Set();

        // Column 0: Start
        const startType = state.typesById.get(state.startTypeId);
        el.traceColumns.appendChild(buildTraceStartColumn(startType));
        seenEarlier.add(startType.id);

        // Build subsequent columns from each column's selection
        const walkDir = state.direction === 'incoming' ? 'incoming' : 'outgoing';

        for (let colIdx = 0; colIdx < state.traceColumns.length; colIdx++) {
            const colState = state.traceColumns[colIdx];
            if (!colState.selectedIds || colState.selectedIds.length === 0) {
                break;
            }

            // Gather union of neighbors for all selected items in colIdx
            const bridges = new Map();
            const normal = new Map();
            const utilities = new Map();

            for (const srcId of colState.selectedIds) {
                for (const nb of getNeighbors(srcId, walkDir)) {
                    if (state.mutedIds.has(nb.targetId)) continue;
                    const t = state.typesById.get(nb.targetId);
                    if (!t) continue;

                    const targetMap = nb.isBridge
                        ? bridges
                        : (isFoldedUtility(nb.targetId) ? utilities : normal);

                    let entry = targetMap.get(nb.targetId);
                    if (!entry) {
                        entry = {
                            type: t,
                            fromIds: new Set(),
                            kinds: new Set(),
                            weight: 0,
                            isBridge: nb.isBridge,
                            isCycle: seenEarlier.has(nb.targetId)
                        };
                        targetMap.set(nb.targetId, entry);
                    }
                    entry.fromIds.add(srcId);
                    entry.weight += nb.weight;
                    for (const k of nb.kinds) entry.kinds.add(k);
                }
            }

            const nextColIdx = colIdx + 1;
            const nextColState = state.traceColumns[nextColIdx] || { selectedIds: [], expandedUtilities: false };

            const totalCount = bridges.size + normal.size + utilities.size;
            if (totalCount === 0 && nextColIdx > 1) {
                break;
            }

            const colEl = buildTraceNeighborColumn(nextColIdx, colState.selectedIds, bridges, normal, utilities, nextColState);
            el.traceColumns.appendChild(colEl);

            for (const sid of nextColState.selectedIds) {
                seenEarlier.add(sid);
            }
        }

        const trailIds = getCuratedTraceIds();
        el.traceSummary.textContent = `Pfad: ${trailIds.length} Typ${trailIds.length === 1 ? '' : 'en'} · Klick = weiter, Strg+Klick = Mehrfachauswahl`;

        requestAnimationFrame(drawTraceConnectors);
    }

    function buildTraceStartColumn(t) {
        const col = document.createElement('div');
        col.className = 'trace-col';
        col.dataset.colIndex = '0';
        col.innerHTML = `<div class="trace-col-header"><span>★ Start (Hop 0)</span><span>1</span></div><div class="trace-col-body"></div>`;
        const body = col.querySelector('.trace-col-body');

        const row = createTraceRow(0, {
            type: t,
            kinds: new Set(),
            weight: 0,
            isBridge: false,
            isCycle: false
        }, true);
        body.appendChild(row);
        return col;
    }

    function buildTraceNeighborColumn(colIdx, parentIds, bridges, normal, utilities, colState) {
        const col = document.createElement('div');
        col.className = 'trace-col';
        col.dataset.colIndex = String(colIdx);

        const parentLabel = parentIds.length === 1
            ? (state.typesById.get(parentIds[0])?.name || '')
            : `${parentIds.length} Typen`;
        const visibleCount = bridges.size + normal.size;

        col.innerHTML = `
            <div class="trace-col-header">
                <span title="Hop ${colIdx} ab ${escapeHtml(parentLabel)}">Hop ${colIdx} · ${escapeHtml(truncate(parentLabel, 18))}</span>
                <span>${visibleCount}</span>
            </div>
            <div class="trace-col-body"></div>
        `;
        const body = col.querySelector('.trace-col-body');

        if (bridges.size === 0 && normal.size === 0 && utilities.size === 0) {
            const empty = document.createElement('div');
            empty.className = 'empty-state';
            empty.style.fontSize = '11.5px';
            empty.textContent = state.direction === 'incoming'
                ? 'Keine weiteren eingehenden Referenzen.'
                : 'Keine weiteren ausgehenden Abhängigkeiten (Blatt).';
            body.appendChild(empty);
            return col;
        }

        // Interface implementations first!
        if (bridges.size > 0) {
            const hdr = document.createElement('div');
            hdr.className = 'trace-group-label bridge-group';
            hdr.textContent = '⇢ Implementierungen';
            body.appendChild(hdr);

            const sortedBridges = [...bridges.values()].sort((a, b) => a.type.name.localeCompare(b.type.name));
            for (const item of sortedBridges) {
                body.appendChild(createTraceRow(colIdx, item, colState.selectedIds.includes(item.type.id)));
            }
        }

        // Normal neighbors grouped by assembly
        const byAsm = new Map();
        for (const item of normal.values()) {
            const key = item.type.assemblyName;
            if (!byAsm.has(key)) byAsm.set(key, []);
            byAsm.get(key).push(item);
        }

        const sortedAsms = [...byAsm.keys()].sort((a, b) => a.localeCompare(b));
        for (const asmName of sortedAsms) {
            const hdr = document.createElement('div');
            hdr.className = 'trace-group-label';
            hdr.textContent = asmName;
            body.appendChild(hdr);

            const items = byAsm.get(asmName).sort((a, b) => b.weight - a.weight || a.type.name.localeCompare(b.type.name));
            for (const item of items) {
                body.appendChild(createTraceRow(colIdx, item, colState.selectedIds.includes(item.type.id)));
            }
        }

        // Collapsible Utilities drawer at bottom of column
        if (utilities.size > 0) {
            const toggleBtn = document.createElement('button');
            toggleBtn.className = 'trace-util-toggle';
            toggleBtn.innerHTML = `<span>&#8862; ${utilities.size} gemeinsame Utilities</span><span>${colState.expandedUtilities ? '▲' : '▼'}</span>`;
            toggleBtn.addEventListener('click', () => {
                ensureTraceColumn(colIdx);
                state.traceColumns[colIdx].expandedUtilities = !state.traceColumns[colIdx].expandedUtilities;
                renderTraceColumns();
            });
            body.appendChild(toggleBtn);

            if (colState.expandedUtilities) {
                const sortedUtils = [...utilities.values()].sort((a, b) => b.type.fanIn - a.type.fanIn);
                for (const item of sortedUtils) {
                    body.appendChild(createTraceRow(colIdx, item, colState.selectedIds.includes(item.type.id)));
                }
            }
        }

        body.addEventListener('scroll', () => requestAnimationFrame(drawTraceConnectors));
        return col;
    }

    function createTraceRow(colIdx, item, isSelected) {
        const t = item.type;
        const row = document.createElement('div');
        row.className = 'trace-row' +
            (isSelected ? ' selected' : '') +
            (item.isBridge ? ' is-bridge' : '');
        row.dataset.typeId = t.id;
        row.dataset.colIndex = String(colIdx);

        const relTag = item.isBridge
            ? '<span class="rel-tag bridge">impl</span>'
            : (item.kinds.size > 0 ? `<span class="rel-tag">${escapeHtml([...item.kinds][0])}${item.weight > 1 ? ' ×' + item.weight : ''}</span>` : '');
        const cycTag = item.isCycle ? '<span class="rel-tag cycle" title="Bereits weiter links im Pfad (Zyklus)">⟳</span>' : '';

        row.innerHTML = `
            <span class="type-badge type-${escapeHtml(t.elementType)}">${TYPE_BADGE_LETTER[t.elementType] || 'T'}</span>
            <div class="trace-row-main">
                <div class="trace-row-name">${escapeHtml(t.name)}</div>
                <div class="trace-row-sub">${escapeHtml(t.namespaceName)}</div>
            </div>
            <div class="trace-row-meta">${cycTag}${relTag}</div>
        `;

        row.addEventListener('mouseenter', (ev) => onTypeHover(t.id, ev));
        row.addEventListener('mousemove', moveTooltip);
        row.addEventListener('mouseleave', onTypeLeave);

        row.addEventListener('click', (ev) => {
            ev.stopPropagation();
            if (colIdx > 0) {
                ensureTraceColumn(colIdx);
                const curSel = state.traceColumns[colIdx].selectedIds;
                if (ev.ctrlKey || ev.metaKey) {
                    const idx = curSel.indexOf(t.id);
                    if (idx >= 0) curSel.splice(idx, 1);
                    else curSel.push(t.id);
                } else {
                    state.traceColumns[colIdx].selectedIds = [t.id];
                }
                // Trim columns to the right of colIdx
                state.traceColumns = state.traceColumns.slice(0, colIdx + 1);
            }
            state.selectedTypeId = t.id;
            selectTypeInHost(t.id);
            renderMacroMap();
            renderPathStory();
            renderTraceColumns();
            updateSendExplorerButton();
        });

        row.addEventListener('dblclick', (ev) => {
            ev.stopPropagation();
            setStartType(t.id, true);
        });

        row.addEventListener('contextmenu', (ev) => openContextMenu(ev, t.id));
        return row;
    }

    function ensureTraceColumn(colIdx) {
        while (state.traceColumns.length <= colIdx) {
            state.traceColumns.push({ selectedIds: [], expandedUtilities: false });
        }
    }

    function getCuratedTraceIds() {
        const ids = [];
        for (const col of state.traceColumns) {
            for (const id of col.selectedIds || []) {
                if (!ids.includes(id)) ids.push(id);
            }
        }
        return ids;
    }

    function drawTraceConnectors() {
        const svg = el.traceConnectors;
        const container = el.traceScroll;
        const cols = [...el.traceColumns.querySelectorAll('.trace-col')];
        if (cols.length < 2) {
            svg.innerHTML = '';
            return;
        }

        const totalW = el.traceColumns.scrollWidth;
        const totalH = container.clientHeight;
        svg.setAttribute('width', totalW);
        svg.setAttribute('height', totalH);
        svg.innerHTML = '';

        const scrollRect = container.getBoundingClientRect();
        const scrollLeft = container.scrollLeft;

        for (let i = 0; i < cols.length - 1; i++) {
            const leftCol = cols[i];
            const rightCol = cols[i + 1];
            const selectedRows = [...leftCol.querySelectorAll('.trace-row.selected')];
            const rightRows = [...rightCol.querySelectorAll('.trace-row')];
            if (selectedRows.length === 0 || rightRows.length === 0) continue;

            const rightSelected = [...rightCol.querySelectorAll('.trace-row.selected')];
            const targetRows = rightSelected.length > 0 ? rightSelected : rightRows.slice(0, 14);

            for (const srcRow of selectedRows) {
                const sr = srcRow.getBoundingClientRect();
                const x1 = sr.right - scrollRect.left + scrollLeft;
                const y1 = sr.top + sr.height / 2 - scrollRect.top;

                for (const dstRow of targetRows) {
                    const dr = dstRow.getBoundingClientRect();
                    if (dr.bottom < scrollRect.top || dr.top > scrollRect.bottom) continue;
                    const x2 = dr.left - scrollRect.left + scrollLeft;
                    const y2 = dr.top + dr.height / 2 - scrollRect.top;
                    const cx = (x1 + x2) / 2;

                    const isBridge = dstRow.classList.contains('is-bridge');
                    const isSel = dstRow.classList.contains('selected');

                    svg.appendChild(svgEl('path', {
                        d: `M ${x1} ${y1} C ${cx} ${y1}, ${cx} ${y2}, ${x2} ${y2}`,
                        fill: 'none',
                        stroke: isBridge ? '#7c3aed' : (isSel ? '#2563eb' : '#cbd5e1'),
                        'stroke-width': isSel ? 2.2 : 1.2,
                        'stroke-dasharray': isBridge ? '4,3' : '',
                        opacity: isSel ? 0.95 : 0.7
                    }));
                }
            }
        }
    }

    function updateSendExplorerButton() {
        if (!state.startTypeId) {
            el.btnSendExplorer.disabled = true;
            el.btnSendExplorer.textContent = '↗ In Code Explorer';
            return;
        }
        el.btnSendExplorer.disabled = false;
        if (state.flowMode === 'trace') {
            const ids = getCuratedTraceIds();
            el.btnSendExplorer.textContent = `↗ Pfad (${ids.length}) in Explorer`;
        } else {
            const path = getShortestPath(state.selectedTypeId);
            if (path && path.nodes.length >= 2) {
                el.btnSendExplorer.textContent = `↗ Pfad (${path.nodes.length}) in Explorer`;
            } else {
                const count = Math.min(state.spotlight ? state.spotlight.activeIds.size : 1, 60);
                el.btnSendExplorer.textContent = `↗ Auswahl (${count}) in Explorer`;
            }
        }
    }

    // ==================== Hover, Tooltip & Context Menu ====================
    function onTypeHover(typeId, ev) {
        state.hoveredTypeId = typeId;
        showTypeTooltip(typeId, ev);
        renderMapPathOverlay();
        renderPathStory();
    }

    function onTypeLeave() {
        state.hoveredTypeId = null;
        hideTooltip();
        renderMapPathOverlay();
        renderPathStory();
    }

    function showTypeTooltip(typeId, ev) {
        const t = state.typesById.get(typeId);
        if (!t) return;

        const sp = state.spotlight;
        let hopHtml = '';
        if (sp) {
            if (t.id === sp.startId) {
                hopHtml = `<span class="tt-hop">★ Startpunkt (Hop 0)</span>`;
            } else if (sp.primaryDist.has(t.id)) {
                const d = sp.primaryDist.get(t.id);
                hopHtml = `<span class="tt-hop">Hop ${d}</span>`;
                if (sp.cycleIds.has(t.id)) {
                    hopHtml += ` <span class="tt-cycle">⟳ Zyklus</span>`;
                }
            } else if (isFoldedUtility(t.id)) {
                hopHtml = `<span>Gefaltete Utility</span>`;
            } else {
                hopHtml = `<span>Unerreichbar im aktuellen Hop-Fenster</span>`;
            }
        }

        const locPart = state.model && state.model.hasLocMetrics ? `<span>LOC: ${t.linesOfCode}</span>` : '';
        el.tooltip.innerHTML = `
            <div class="tt-title">${escapeHtml(t.name)} <span style="opacity:.7;font-weight:400">(${escapeHtml(t.elementType)})</span></div>
            <div class="tt-sub">${escapeHtml(t.fullName)}</div>
            <div class="tt-grid">
                ${hopHtml}
                <span>Fan-In: ${t.fanIn}</span>
                <span>Fan-Out: ${t.fanOut}</span>
                <span>Member: ${t.memberCount}</span>
                ${locPart}
            </div>
        `;
        el.tooltip.classList.remove('hidden');
        moveTooltip(ev);
    }

    function attachContainerTooltip(node, title, stats) {
        node.addEventListener('mouseenter', (ev) => {
            const pct = stats.total > 0 ? ((stats.reached / stats.total) * 100).toFixed(0) : '0';
            const reachLine = state.spotlight
                ? `<span class="tt-hop">${stats.reached} / ${stats.total} Typen erreicht (${pct} %)</span>`
                : `<span>${stats.total} Typen</span>`;
            el.tooltip.innerHTML = `
                <div class="tt-title">${escapeHtml(title)}</div>
                <div class="tt-grid">${reachLine}<span>Klick zum Reinzoomen</span></div>
            `;
            el.tooltip.classList.remove('hidden');
            moveTooltip(ev);
        });
        node.addEventListener('mousemove', moveTooltip);
        node.addEventListener('mouseleave', hideTooltip);
    }

    function moveTooltip(ev) {
        if (el.tooltip.classList.contains('hidden')) return;
        const pad = 14;
        const rect = el.tooltip.getBoundingClientRect();
        let x = ev.clientX + pad;
        let y = ev.clientY + pad;
        if (x + rect.width > window.innerWidth - 8) x = ev.clientX - rect.width - pad;
        if (y + rect.height > window.innerHeight - 8) y = ev.clientY - rect.height - pad;
        el.tooltip.style.left = `${Math.max(6, x)}px`;
        el.tooltip.style.top = `${Math.max(6, y)}px`;
    }

    function hideTooltip() {
        el.tooltip.classList.add('hidden');
    }

    function openContextMenu(ev, typeId) {
        ev.preventDefault();
        ev.stopPropagation();
        hideTooltip();

        const t = state.typesById.get(typeId);
        if (!t) return;

        const path = getShortestPath(typeId);
        const menu = el.contextMenu;
        menu.innerHTML = '';

        addMenuItem(menu, '★ Als Startpunkt setzen', () => setStartType(typeId, true));
        addMenuItem(menu, '↗ Typ in Code Explorer öffnen', () => sendIdsToExplorer([typeId]));
        if (path && path.nodes.length >= 2) {
            addMenuItem(menu, `↗ Kürzesten Pfad (${path.nodes.length}) in Explorer`, () => sendIdsToExplorer(path.nodes));
        }
        menu.appendChild(divWithClass('ctx-sep'));
        addMenuItem(menu, 'Im Baum anzeigen', () => postToHost({ type: 'locateInTree', id: typeId }));
        if (t.hasSourceLocation) {
            addMenuItem(menu, 'Code-Vorschau', () => postToHost({ type: 'previewCode', id: typeId }));
            addMenuItem(menu, 'Im Editor öffnen', () => postToHost({ type: 'jumpToCode', id: typeId }));
        }
        if (typeId !== state.startTypeId) {
            menu.appendChild(divWithClass('ctx-sep'));
            addMenuItem(menu, '✕ Für Exploration ausblenden', () => {
                state.mutedIds.add(typeId);
                recomputeAndRender();
            });
        }

        menu.classList.remove('hidden');
        const mr = menu.getBoundingClientRect();
        const x = Math.min(ev.clientX, window.innerWidth - mr.width - 8);
        const y = Math.min(ev.clientY, window.innerHeight - mr.height - 8);
        menu.style.left = `${Math.max(6, x)}px`;
        menu.style.top = `${Math.max(6, y)}px`;
    }

    function addMenuItem(menu, label, handler) {
        const btn = document.createElement('button');
        btn.className = 'ctx-item';
        btn.textContent = label;
        btn.addEventListener('click', () => {
            closeContextMenu();
            handler();
        });
        menu.appendChild(btn);
    }

    function closeContextMenu() {
        el.contextMenu.classList.add('hidden');
    }

    // ==================== Search Autocomplete ====================
    let searchActiveIdx = -1;
    let searchMatches = [];

    function updateSearchDropdown(query) {
        if (!state.model || state.typesById.size === 0) {
            el.searchDropdown.classList.add('hidden');
            return;
        }

        const q = (query || '').trim().toLowerCase();
        const all = state.model.types;
        if (!q) {
            // Show top entry-point candidates (high fan-out, low fan-in)
            searchMatches = [...all]
                .sort((a, b) => (b.fanOut - a.fanOut) || (a.fanIn - b.fanIn))
                .slice(0, 25);
        } else {
            const scored = [];
            for (const t of all) {
                const nameL = t.name.toLowerCase();
                const fullL = t.fullName.toLowerCase();
                let score = 0;
                if (nameL === q) score = 1000;
                else if (nameL.startsWith(q)) score = 500;
                else if (nameL.includes(q)) score = 200;
                else if (fullL.includes(q)) score = 100;
                if (score > 0) {
                    scored.push({ t, score });
                }
            }
            scored.sort((a, b) => b.score - a.score || a.t.name.localeCompare(b.t.name));
            searchMatches = scored.slice(0, 35).map(s => s.t);
        }

        searchActiveIdx = searchMatches.length > 0 ? 0 : -1;
        renderSearchDropdown();
    }

    function renderSearchDropdown() {
        if (searchMatches.length === 0) {
            el.searchDropdown.innerHTML = `<div class="search-item" style="color:#64748b;cursor:default">Kein passender Typ gefunden</div>`;
            el.searchDropdown.classList.remove('hidden');
            return;
        }

        el.searchDropdown.innerHTML = '';
        searchMatches.forEach((t, idx) => {
            const item = document.createElement('div');
            item.className = 'search-item' + (idx === searchActiveIdx ? ' active' : '');
            item.innerHTML = `
                <span class="type-badge type-${escapeHtml(t.elementType)}">${TYPE_BADGE_LETTER[t.elementType] || 'T'}</span>
                <div class="search-item-main">
                    <div class="search-item-name">${escapeHtml(t.name)}</div>
                    <div class="search-item-meta">${escapeHtml(t.assemblyName)} · ${escapeHtml(t.namespaceName)}</div>
                </div>
                <span class="search-item-stats">In ${t.fanIn} / Out ${t.fanOut}</span>
            `;
            item.addEventListener('mousedown', (ev) => {
                ev.preventDefault();
                el.searchDropdown.classList.add('hidden');
                setStartType(t.id, true);
            });
            el.searchDropdown.appendChild(item);
        });
        el.searchDropdown.classList.remove('hidden');
    }

    // ==================== Event Wiring ====================
    function initEvents() {
        // Search picker
        el.startSearch.addEventListener('focus', () => {
            el.startSearch.select();
            updateSearchDropdown(el.startSearch.value === state.typesById.get(state.startTypeId)?.name ? '' : el.startSearch.value);
        });
        el.startSearch.addEventListener('input', () => updateSearchDropdown(el.startSearch.value));
        el.startSearch.addEventListener('blur', () => {
            setTimeout(() => el.searchDropdown.classList.add('hidden'), 120);
        });
        el.startSearch.addEventListener('keydown', (ev) => {
            if (ev.key === 'ArrowDown') {
                ev.preventDefault();
                searchActiveIdx = Math.min(searchActiveIdx + 1, searchMatches.length - 1);
                renderSearchDropdown();
            } else if (ev.key === 'ArrowUp') {
                ev.preventDefault();
                searchActiveIdx = Math.max(searchActiveIdx - 1, 0);
                renderSearchDropdown();
            } else if (ev.key === 'Enter' && searchActiveIdx >= 0 && searchMatches[searchActiveIdx]) {
                ev.preventDefault();
                el.searchDropdown.classList.add('hidden');
                setStartType(searchMatches[searchActiveIdx].id, true);
                el.startSearch.blur();
            } else if (ev.key === 'Escape') {
                el.searchDropdown.classList.add('hidden');
                el.startSearch.blur();
            }
        });

        el.btnClearStart.addEventListener('click', clearStartType);

        // History
        el.btnBack.addEventListener('click', () => {
            if (state.historyIndex > 0) {
                state.historyIndex--;
                setStartType(state.history[state.historyIndex], false);
            }
        });
        el.btnForward.addEventListener('click', () => {
            if (state.historyIndex < state.history.length - 1) {
                state.historyIndex++;
                setStartType(state.history[state.historyIndex], false);
            }
        });

        // Direction
        document.querySelectorAll('[data-dir]').forEach(btn => {
            btn.addEventListener('click', () => {
                state.direction = btn.dataset.dir;
                syncSegmented('[data-dir]', 'dir', state.direction);
                if (state.startTypeId) {
                    state.traceColumns = [{ selectedIds: [state.startTypeId], expandedUtilities: false }];
                }
                recomputeAndRender();
            });
        });

        // Hop depth
        el.hopSlider.addEventListener('input', () => {
            state.maxHops = Number(el.hopSlider.value);
            state.unlimitedHops = false;
            el.hopUnlimited.checked = false;
            el.hopValue.textContent = String(state.maxHops);
            recomputeAndRender();
        });
        el.hopUnlimited.addEventListener('change', () => {
            state.unlimitedHops = el.hopUnlimited.checked;
            el.hopSlider.disabled = state.unlimitedHops;
            el.hopValue.textContent = state.unlimitedHops ? '∞' : String(state.maxHops);
            recomputeAndRender();
        });

        // Geheimwaffen toggles
        el.btnBridge.addEventListener('click', () => {
            state.useInterfaceBridge = !state.useInterfaceBridge;
            el.btnBridge.classList.toggle('active', state.useInterfaceBridge);
            recomputeAndRender();
        });
        el.btnUtilities.addEventListener('click', () => {
            state.foldUtilities = !state.foldUtilities;
            el.btnUtilities.classList.toggle('active', state.foldUtilities);
            recomputeAndRender();
        });

        el.btnClearMuted.addEventListener('click', () => {
            state.mutedIds.clear();
            recomputeAndRender();
        });

        // Layout switcher
        document.querySelectorAll('[data-layout]').forEach(btn => {
            btn.addEventListener('click', () => {
                state.layout = btn.dataset.layout;
                syncSegmented('[data-layout]', 'layout', state.layout);
                el.workspace.className = `workspace layout-${state.layout}`;
                el.mapPane.style.flex = '';
                el.flowPane.style.flex = '';
                requestAnimationFrame(() => {
                    renderMacroMap();
                    renderFlowPane();
                });
            });
        });

        // Map style & weight
        document.querySelectorAll('[data-mapstyle]').forEach(btn => {
            btn.addEventListener('click', () => {
                state.mapStyle = btn.dataset.mapstyle;
                syncSegmented('[data-mapstyle]', 'mapstyle', state.mapStyle);
                renderMacroMap();
            });
        });
        document.querySelectorAll('[data-weight]').forEach(btn => {
            btn.addEventListener('click', () => {
                if (btn.disabled) return;
                state.weightMode = btn.dataset.weight;
                syncSegmented('[data-weight]', 'weight', state.weightMode);
                renderMacroMap();
            });
        });

        // Flow mode & Subway options
        document.querySelectorAll('[data-flowmode]').forEach(btn => {
            btn.addEventListener('click', () => {
                state.flowMode = btn.dataset.flowmode;
                syncSegmented('[data-flowmode]', 'flowmode', state.flowMode);
                renderFlowPane();
                updateSendExplorerButton();
            });
        });
        document.querySelectorAll('[data-laneby]').forEach(btn => {
            btn.addEventListener('click', () => {
                state.laneBy = btn.dataset.laneby;
                state.expandedCells.clear();
                syncSegmented('[data-laneby]', 'laneby', state.laneBy);
                renderSubway();
            });
        });
        el.chkBackEdges.addEventListener('change', () => {
            state.showBackEdges = el.chkBackEdges.checked;
            renderSubway();
        });
        el.chkFocusSelected.addEventListener('change', () => {
            state.focusSelectedOnly = el.chkFocusSelected.checked;
            renderSubway();
        });

        el.btnTraceReset.addEventListener('click', () => {
            if (state.startTypeId) {
                state.traceColumns = [{ selectedIds: [state.startTypeId], expandedUtilities: false }];
                renderTraceColumns();
                updateSendExplorerButton();
            }
        });

        el.btnSendExplorer.addEventListener('click', () => {
            if (!state.startTypeId) return;
            if (state.flowMode === 'trace') {
                sendIdsToExplorer(getCuratedTraceIds());
            } else {
                const path = getShortestPath(state.selectedTypeId);
                if (path && path.nodes.length >= 2) {
                    sendIdsToExplorer(path.nodes);
                } else if (state.spotlight) {
                    const ids = [...state.spotlight.activeIds].slice(0, 60);
                    sendIdsToExplorer(ids);
                }
            }
        });

        // Horizontal splitter drag
        let dragging = false;
        el.splitter.addEventListener('mousedown', (ev) => {
            ev.preventDefault();
            dragging = true;
            el.splitter.classList.add('dragging');
        });
        window.addEventListener('mousemove', (ev) => {
            if (!dragging) return;
            const wr = el.workspace.getBoundingClientRect();
            const relY = ev.clientY - wr.top;
            const pct = Math.max(18, Math.min(82, (relY / wr.height) * 100));
            el.mapPane.style.flex = `0 0 ${pct}%`;
            el.flowPane.style.flex = `1 1 ${100 - pct}%`;
            renderMacroMap();
        });
        window.addEventListener('mouseup', () => {
            if (!dragging) return;
            dragging = false;
            el.splitter.classList.remove('dragging');
            renderMacroMap();
            if (state.flowMode === 'trace') drawTraceConnectors();
        });

        // Close context menu on any outside click
        window.addEventListener('click', closeContextMenu);
        window.addEventListener('keydown', (ev) => {
            if (ev.key === 'Escape') closeContextMenu();
        });

        // Trace horizontal scroll redraws connectors
        el.traceScroll.addEventListener('scroll', () => requestAnimationFrame(drawTraceConnectors));

        // Responsive resize
        let resizeRaf = 0;
        const ro = new ResizeObserver(() => {
            cancelAnimationFrame(resizeRaf);
            resizeRaf = requestAnimationFrame(() => {
                renderMacroMap();
                if (state.flowMode === 'trace') drawTraceConnectors();
            });
        });
        ro.observe(el.mapStage);
        ro.observe(el.flowPane);
    }

    // ==================== Utilities ====================
    function syncSegmented(selector, dataKey, value) {
        document.querySelectorAll(selector).forEach(b => {
            b.classList.toggle('active', b.dataset[dataKey] === value);
        });
    }

    function svgEl(tag, attrs = {}) {
        const node = document.createElementNS(SVG_NS, tag);
        for (const [k, v] of Object.entries(attrs)) {
            if (v !== '' && v !== null && v !== undefined) {
                node.setAttribute(k, String(v));
            }
        }
        return node;
    }

    function divWithClass(cls) {
        const d = document.createElement('div');
        d.className = cls;
        return d;
    }

    function truncate(str, max) {
        if (!str || str.length <= max) return str || '';
        return str.slice(0, Math.max(1, max - 1)) + '…';
    }

    function escapeHtml(str) {
        return String(str || '')
            .replace(/&/g, '&amp;')
            .replace(/</g, '&lt;')
            .replace(/>/g, '&gt;')
            .replace(/"/g, '&quot;');
    }

    function getTypeBadgeColor(elementType) {
        switch (elementType) {
            case 'Class': return '#2563eb';
            case 'Interface': return '#7c3aed';
            case 'Struct': return '#0d9488';
            case 'Record': return '#0284c7';
            case 'Enum': return '#d97706';
            case 'Delegate': return '#db2777';
            default: return '#64748b';
        }
    }

    // ==================== Public API for C# Host ====================
    window.featureMapApi = {
        loadData,
        setStartType: (typeId) => setStartType(typeId, true)
    };

    initEvents();
    postToHost({ type: 'ready' });
})();
