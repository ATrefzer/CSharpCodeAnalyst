import {
    NEUTRAL_PALETTE, escapeHtml, iconImgHtml, formatKindsBadge, reconstructShortestPath,
    uiText, uiCount, setUiStrings, applyUiStringsToDocument
} from './utils.js';
import { renderTreemapView, renderTreemapPathOverlay } from './treemap.js';
import { renderSubwayView, applySubwayHighlight } from './subway.js';
import { renderTraceView, drawTraceConnectors } from './trace.js';

const state = {
    model: null,
    icons: {},
    typesById: new Map(),
    assemblies: [],
    assemblyColor: new Map(),

    // Exploration query
    startTypeId: null,
    direction: 'outgoing',
    maxHops: 3,
    unlimitedHops: false,
    showFlow: true,
    foldUtilities: true,
    mutedIds: new Set(),

    // Spotlight result (computed in C#)
    spotlight: null,
    cycleSet: new Set(),

    // Selection & hover
    selectedTypeId: null,
    hoveredTypeId: null,
    hoveredContainer: null, // { kind, name, stats }
    hoveredEdge: null,
    selectedEdgeKeys: new Set(),

    // Navigation history
    history: [],
    historyIndex: -1,

    // View options
    layout: 'split',
    weightMode: 'loc',
    zoomScope: { level: 'root', id: null },
    flowMode: 'subway',
    laneBy: 'assembly',
    showSameHopEdges: false,
    showBackEdges: true,
    expandedCells: new Set(),
    utilPopoverOpen: false,

    // Geometry & Trace state
    mapTypeRects: new Map(),
    traceColumns: [], // [{ selectedIds: string[], neighbors?: ..., expandedUtilities: boolean }]
    traceRequestSeq: 0
};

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
    btnFlow: document.getElementById('btn-flow'),
    btnUtilities: document.getElementById('btn-utilities'),
    utilCount: document.getElementById('util-count'),

    mutedBar: document.getElementById('muted-bar'),
    mutedChips: document.getElementById('muted-chips'),
    btnClearMuted: document.getElementById('btn-clear-muted'),

    mapBreadcrumbs: document.getElementById('map-breadcrumbs'),
    kpiSummary: document.getElementById('kpi-summary'),
    mapLegend: document.getElementById('map-legend'),
    btnWeightLoc: document.getElementById('btn-weight-loc'),
    mapStage: document.getElementById('map-stage'),
    mapSvg: document.getElementById('map-svg'),
    mapEmpty: document.getElementById('map-empty'),

    subwayControls: document.getElementById('subway-controls'),
    traceControls: document.getElementById('trace-controls'),
    traceSummary: document.getElementById('trace-summary'),
    btnTraceReset: document.getElementById('btn-trace-reset'),
    chkSameHop: document.getElementById('chk-same-hop'),
    chkBackEdges: document.getElementById('chk-back-edges'),
    btnSendExplorer: document.getElementById('btn-send-explorer'),

    subwayStage: document.getElementById('subway-stage'),
    subwayPrompt: document.getElementById('subway-prompt'),
    subwayScroll: document.getElementById('subway-scroll'),
    subwaySvg: document.getElementById('subway-svg'),

    traceStage: document.getElementById('trace-stage'),
    tracePrompt: document.getElementById('trace-prompt'),
    traceScroll: document.getElementById('trace-scroll'),
    traceConnectors: document.getElementById('trace-connectors'),
    traceColumns: document.getElementById('trace-columns'),

    footerElementInfo: document.getElementById('footer-element-info'),
    footerPathSteps: document.getElementById('footer-path-steps'),
    btnUtilPopover: document.getElementById('btn-util-popover'),
    utilPopover: document.getElementById('util-popover'),
    contextMenu: document.getElementById('context-menu')
};

// ==================== Host Bridge ====================
function postToHost(payload) {
    if (window.chrome && window.chrome.webview) {
        window.chrome.webview.postMessage(payload);
    }
}

function buildQueryDto() {
    return {
        startTypeId: state.startTypeId,
        direction: state.direction,
        maxHops: state.maxHops,
        unlimitedHops: state.unlimitedHops,
        showFlow: state.showFlow,
        foldUtilities: state.foldUtilities,
        mutedIds: [...state.mutedIds]
    };
}

function requestSpotlightFromHost() {
    postToHost({ type: 'querySpotlight', query: buildQueryDto() });
}

/**
 * Asks the host to show the relationships behind one or more type-level edges in the Info panel.
 * Each edge carries the ids of the projection it was drawn from (inverted-flow edges start at the interface),
 * so the active Flow setting is sent along.
 */
function postSelectEdges(edges) {
    postToHost({
        type: 'selectEdge',
        showFlow: state.showFlow,
        edges: edges.map(e => ({
            sourceId: e.dependencySourceId,
            targetId: e.dependencyTargetId,
            isInvertedFlow: Boolean(e.isInvertedFlow)
        }))
    });
}

function requestTraceColumnFromHost(colIndex) {
    const prev = state.traceColumns[colIndex - 1];
    if (!prev || prev.selectedIds.length === 0) return;

    const seenEarlier = [];
    for (let i = 0; i < colIndex; i++) {
        for (const id of state.traceColumns[i].selectedIds) {
            seenEarlier.push(id);
        }
    }

    const requestId = ++state.traceRequestSeq;
    postToHost({
        type: 'requestTraceNeighbors',
        requestId,
        colIndex,
        sourceIds: prev.selectedIds,
        seenEarlierIds: seenEarlier,
        query: buildQueryDto()
    });
}

// ==================== Data Loading ====================
function loadData(payload) {
    state.icons = payload?.icons || {};
    setUiStrings(payload?.strings);
    applyUiStringsToDocument();

    const model = payload?.model || null;
    state.model = model;
    state.typesById.clear();
    state.assemblies = [];
    state.assemblyColor.clear();
    state.mutedIds.clear();
    state.expandedCells.clear();
    state.zoomScope = { level: 'root', id: null };
    state.history = [];
    state.historyIndex = -1;
    state.selectedTypeId = null;
    state.hoveredTypeId = null;
    state.hoveredContainer = null;
    state.hoveredEdge = null;
    state.selectedEdgeKeys.clear();
    state.startTypeId = null;
    state.spotlight = null;
    state.cycleSet = new Set();
    state.traceColumns = [];

    if (!model || !Array.isArray(model.types) || model.types.length === 0) {
        el.mapEmpty.classList.remove('hidden');
        renderAll();
        return;
    }

    el.mapEmpty.classList.add('hidden');
    state.weightMode = model.hasLocMetrics ? 'loc' : 'members';
    el.btnWeightLoc.disabled = !model.hasLocMetrics;
    syncSegmented('[data-weight]', 'weight', state.weightMode);

    // Build Assembly -> Namespace -> Type hierarchy
    const asmMap = new Map();
    for (const t of model.types) {
        state.typesById.set(t.id, t);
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

    state.assemblies = [...asmMap.values()].sort((a, b) => a.name.localeCompare(b.name));
    state.assemblies.forEach((asm, idx) => {
        state.assemblyColor.set(asm.id, NEUTRAL_PALETTE[idx % NEUTRAL_PALETTE.length]);
        asm.namespaces = [...asm.nsMap.values()].sort((a, b) => a.name.localeCompare(b.name));
        asm.namespaces.forEach(ns => ns.types.sort((a, b) => a.name.localeCompare(b.name)));
        delete asm.nsMap;
    });

    el.utilCount.textContent = String(model.utilityCount || 0);
    el.btnUtilities.title = model.utilityCount > 0
        ? uiText('FoldUtilitiesTooltip', model.utilityCount, model.defaultUtilityFanInThreshold)
        : uiText('FoldUtilitiesNoneTooltip');

    // The page owns the exploration state, so it also asks for the first spotlight itself.
    if (payload.startTypeId && state.typesById.has(payload.startTypeId)) {
        setStartType(payload.startTypeId, true);
    } else {
        el.startSearch.value = '';
        el.btnClearStart.classList.add('hidden');
        updateHistoryButtons();
        renderAll();
    }
}

function applySpotlight(spotlight) {
    state.spotlight = spotlight || null;
    state.cycleSet = new Set(spotlight?.cycleTypeIds || []);
    state.selectedEdgeKeys.clear();
    state.utilPopoverOpen = false;
    renderAll();
}

function applyTraceNeighbors(payload) {
    if (!payload || payload.requestId !== state.traceRequestSeq) return;
    const { colIndex, neighbors } = payload;
    while (state.traceColumns.length <= colIndex) {
        state.traceColumns.push({ selectedIds: [], neighbors: null, expandedUtilities: false });
    }
    state.traceColumns[colIndex].neighbors = neighbors;
    if (state.flowMode === 'trace') {
        renderFlowPane();
    }
}

function setStartType(typeId, pushHistory = true) {
    if (!typeId || !state.typesById.has(typeId)) {
        clearStartType();
        return;
    }

    state.startTypeId = typeId;
    state.selectedTypeId = null;
    state.hoveredTypeId = null;
    state.hoveredEdge = null;
    state.selectedEdgeKeys.clear();
    state.mutedIds.delete(typeId);
    state.expandedCells.clear();

    if (pushHistory && state.history[state.historyIndex] !== typeId) {
        state.history = state.history.slice(0, state.historyIndex + 1);
        state.history.push(typeId);
        state.historyIndex = state.history.length - 1;
    }

    el.startSearch.value = state.typesById.get(typeId).name;
    el.btnClearStart.classList.remove('hidden');
    updateHistoryButtons();
    postToHost({ type: 'selectElement', id: typeId });

    resetTraceColumns();
    requestSpotlightFromHost();
}

function clearStartType() {
    state.startTypeId = null;
    state.selectedTypeId = null;
    state.hoveredTypeId = null;
    state.selectedEdgeKeys.clear();
    state.spotlight = null;
    state.cycleSet = new Set();
    state.traceColumns = [];
    el.startSearch.value = '';
    el.btnClearStart.classList.add('hidden');
    renderAll();
}

function resetTraceColumns() {
    if (!state.startTypeId) {
        state.traceColumns = [];
        return;
    }
    state.traceColumns = [{ selectedIds: [state.startTypeId], neighbors: null, expandedUtilities: false }];
    if (state.flowMode === 'trace') {
        requestTraceColumnFromHost(1);
    }
}

function updateHistoryButtons() {
    el.btnBack.disabled = state.historyIndex <= 0;
    el.btnForward.disabled = state.historyIndex < 0 || state.historyIndex >= state.history.length - 1;
}

// ==================== Master Render ====================
function renderAll() {
    renderMutedBar();
    renderKpiAndLegend();
    renderBreadcrumbs();
    renderTreemap();
    renderFlowPane();
    renderGlobalFooter();
    updateSendExplorerButton();
}

// Leave debounce prevents micro-flicker when crossing narrow gaps between cards/tiles.
let hoverLeaveTimer = 0;

function cancelHoverLeave() {
    if (hoverLeaveTimer) {
        clearTimeout(hoverLeaveTimer);
        hoverLeaveTimer = 0;
    }
}

function scheduleHoverLeave() {
    cancelHoverLeave();
    hoverLeaveTimer = setTimeout(() => {
        hoverLeaveTimer = 0;
        state.hoveredTypeId = null;
        state.hoveredContainer = null;
        state.hoveredEdge = null;
        if (!state.selectedTypeId) {
            renderTreemapPathOverlay(el.mapSvg, state);
            if (state.flowMode === 'subway') applySubwayHighlight(el.subwaySvg, state, null);
        }
        renderGlobalFooter();
    }, 110);
}

function clearSelection() {
    if (!state.selectedTypeId && state.selectedEdgeKeys.size === 0) return;
    state.selectedTypeId = null;
    state.selectedEdgeKeys.clear();
    renderTreemapPathOverlay(el.mapSvg, state);
    if (state.flowMode === 'subway') applySubwayHighlight(el.subwaySvg, state, state.hoveredTypeId);
    renderGlobalFooter();
    updateSendExplorerButton();
}

function renderTreemap() {
    renderTreemapView(el.mapSvg, el.mapStage, state, {
        onHoverType: (id) => {
            cancelHoverLeave();
            state.hoveredTypeId = id;
            state.hoveredContainer = null;
            state.hoveredEdge = null;
            // Pin-Lock: only preview path/subway highlights while nothing is pinned.
            if (!state.selectedTypeId) {
                renderTreemapPathOverlay(el.mapSvg, state);
                if (state.flowMode === 'subway') {
                    const subFocus = state.spotlight?.primaryDistances?.[id] !== undefined ? id : null;
                    applySubwayHighlight(el.subwaySvg, state, subFocus);
                }
            }
            renderGlobalFooter();
        },
        onHoverContainer: (kind, name, stats) => {
            cancelHoverLeave();
            state.hoveredTypeId = null;
            state.hoveredEdge = null;
            state.hoveredContainer = { kind, name, stats };
            renderGlobalFooter();
        },
        onLeave: scheduleHoverLeave,
        onClickType: (id) => {
            if (!state.startTypeId) {
                setStartType(id, true);
                return;
            }
            selectType(id);
        },
        onDblClickType: (id) => setStartType(id, true),
        onZoom: (scope) => {
            state.zoomScope = scope;
            // Unpin any selected tile/edge when changing zoom level so no off-screen pin remains active.
            state.selectedTypeId = null;
            state.selectedEdgeKeys.clear();
            state.hoveredTypeId = null;
            renderBreadcrumbs();
            renderTreemap();
            if (state.flowMode === 'subway') applySubwayHighlight(el.subwaySvg, state, null);
            renderGlobalFooter();
            updateSendExplorerButton();
        },
        onContextMenu: (ev, id) => openContextMenu(ev, id)
    });
}

function renderFlowPane() {
    if (state.layout === 'map') return;

    if (state.flowMode === 'subway') {
        el.subwayStage.classList.remove('hidden');
        el.traceStage.classList.add('hidden');
        el.subwayControls.classList.remove('hidden');
        el.traceControls.classList.add('hidden');

        if (!state.spotlight) {
            el.subwayPrompt.classList.remove('hidden');
            el.subwayScroll.classList.add('hidden');
            return;
        }
        el.subwayPrompt.classList.add('hidden');
        el.subwayScroll.classList.remove('hidden');

        renderSubwayView(el.subwaySvg, el.subwayScroll, state, {
            onHoverType: (id) => {
                cancelHoverLeave();
                state.hoveredTypeId = id;
                state.hoveredEdge = null;
                state.hoveredContainer = null;
                if (!state.selectedTypeId) {
                    renderTreemapPathOverlay(el.mapSvg, state);
                }
                renderGlobalFooter();
            },
            onHoverEdge: (edge) => {
                cancelHoverLeave();
                state.hoveredEdge = edge;
                state.hoveredTypeId = null;
                state.hoveredContainer = null;
                renderGlobalFooter();
            },
            onHoverLane: (kind, name, count) => {
                cancelHoverLeave();
                state.hoveredTypeId = null;
                state.hoveredEdge = null;
                state.hoveredContainer = { kind, name, stats: { total: count, reached: count }, isLane: true };
                renderGlobalFooter();
            },
            onLeave: scheduleHoverLeave,
            onClickType: (id) => selectType(id),
            onDblClickType: (id) => setStartType(id, true),
            onClickEdge: (edge, edgeKey) => {
                state.selectedEdgeKeys = new Set([edgeKey]);
                state.hoveredEdge = edge;
                applySubwayHighlight(el.subwaySvg, state, state.selectedTypeId);
                renderGlobalFooter();
                postSelectEdges([edge]);
            },
            onExpandCell: () => renderFlowPane(),
            onContextMenu: (ev, id) => openContextMenu(ev, id)
        });
    } else {
        el.subwayStage.classList.add('hidden');
        el.traceStage.classList.remove('hidden');
        el.subwayControls.classList.add('hidden');
        el.traceControls.classList.remove('hidden');

        if (!state.startTypeId) {
            el.tracePrompt.classList.remove('hidden');
            el.traceScroll.classList.add('hidden');
            el.traceSummary.textContent = '';
            return;
        }
        el.tracePrompt.classList.add('hidden');
        el.traceScroll.classList.remove('hidden');

        const traceCallbacks = {
            onHoverType: (id) => {
                cancelHoverLeave();
                state.hoveredTypeId = id;
                state.hoveredEdge = null;
                if (!state.selectedTypeId) {
                    renderTreemapPathOverlay(el.mapSvg, state);
                }
                renderGlobalFooter();
            },
            onHoverEdge: (edge) => {
                cancelHoverLeave();
                state.hoveredEdge = edge;
                state.hoveredTypeId = null;
                renderGlobalFooter();
            },
            onClickEdge: (edge, edgeKeys) => {
                state.selectedEdgeKeys = new Set(edgeKeys);
                state.hoveredEdge = edge;
                drawTraceConnectors(el.traceColumns, el.traceConnectors, el.traceScroll, state, traceCallbacks);
                renderGlobalFooter();
                // A row badge reached from several selected types stands for several edges.
                postSelectEdges(edge.parts || [edge]);
            },
            onLeave: scheduleHoverLeave,
            onSelectRow: (colIdx, typeId, multi) => {
                if (colIdx > 0) {
                    const sel = state.traceColumns[colIdx].selectedIds;
                    if (multi) {
                        const i = sel.indexOf(typeId);
                        if (i >= 0) sel.splice(i, 1);
                        else sel.push(typeId);
                    } else {
                        state.traceColumns[colIdx].selectedIds = [typeId];
                    }
                    state.traceColumns = state.traceColumns.slice(0, colIdx + 1);
                    if (state.traceColumns[colIdx].selectedIds.length > 0) {
                        requestTraceColumnFromHost(colIdx + 1);
                    }
                }
                const activeSel = state.traceColumns[colIdx]?.selectedIds || [];
                if (activeSel.length === 1) {
                    selectType(activeSel[0]);
                } else {
                    clearSelection();
                    if (activeSel.length > 1) {
                        postToHost({ type: 'selectElement', id: typeId });
                    }
                }
                renderFlowPane();
                renderGlobalFooter();
                updateSendExplorerButton();
            },
            onToggleUtilities: (colIdx) => {
                if (state.traceColumns[colIdx]) {
                    state.traceColumns[colIdx].expandedUtilities = !state.traceColumns[colIdx].expandedUtilities;
                    renderFlowPane();
                }
            },
            onDblClickType: (id) => setStartType(id, true),
            onRedrawConnectors: () => requestAnimationFrame(() =>
                drawTraceConnectors(el.traceColumns, el.traceConnectors, el.traceScroll, state, traceCallbacks)),
            onContextMenu: (ev, id) => openContextMenu(ev, id)
        };

        state.activeTraceCallbacks = traceCallbacks;
        renderTraceView(el.traceColumns, el.traceConnectors, el.traceScroll, state, traceCallbacks);

        el.traceSummary.textContent = uiCount('TraceSummary', getCuratedTraceIds().length);
    }
}

function selectType(id) {
    cancelHoverLeave();
    state.selectedTypeId = id;
    state.selectedEdgeKeys.clear();
    postToHost({ type: 'selectElement', id });
    renderTreemapPathOverlay(el.mapSvg, state);
    if (state.flowMode === 'subway') {
        // Check if any ancestor along the shortest path is currently hidden inside a "+ N more" pill.
        // Only re-render Subway when a hidden path ancestor needs to be surfaced; otherwise highlight in place.
        const path = reconstructShortestPath(state.spotlight, id);
        const hasHiddenPathNode = Boolean(path && path.nodes.some(nid =>
            !el.subwaySvg.querySelector(`.station-group[data-type-id="${CSS.escape(nid)}"]`)));
        if (hasHiddenPathNode) {
            const prevTop = el.subwayScroll.scrollTop;
            const prevLeft = el.subwayScroll.scrollLeft;
            renderFlowPane();
            el.subwayScroll.scrollTop = prevTop;
            el.subwayScroll.scrollLeft = prevLeft;
        } else {
            applySubwayHighlight(el.subwaySvg, state, id);
        }
    }
    renderGlobalFooter();
    updateSendExplorerButton();
}

// ==================== Global Fixed Footer ====================
function renderGlobalFooter() {
    renderFooterInfoRow();
    renderFooterUtilitiesChip();
    renderFooterPathRow();
}

function renderFooterInfoRow() {
    if (state.hoveredEdge) {
        const e = state.hoveredEdge;
        const src = state.typesById.get(e.dependencySourceId);
        const dst = state.typesById.get(e.dependencyTargetId);
        if (src && dst) {
            const kinds = e.isInvertedFlow ? uiText('ImplementsFlow') : (e.kinds || []).join(', ');
            const multi = Array.isArray(e.parts) && e.parts.length > 1;
            const multiSources = multi && e.parts.every(p => p.dependencyTargetId === e.dependencyTargetId);
            const multiTargets = multi && !multiSources && e.parts.every(p => p.dependencySourceId === e.dependencySourceId);
            const srcHtml = multiSources
                ? `<span class="footer-name">${escapeHtml(uiCount('Types', e.parts.length))}</span>`
                : `${iconImgHtml(state.icons, src.elementType)}<span class="footer-name">${escapeHtml(src.name)}</span>`;
            const dstHtml = multiTargets
                ? `<span class="footer-name">${escapeHtml(uiCount('Types', e.parts.length))}</span>`
                : `${iconImgHtml(state.icons, dst.elementType)}<span class="footer-name">${escapeHtml(dst.name)}</span>`;
            el.footerElementInfo.innerHTML = `
                ${srcHtml}
                <span class="story-arrow ${e.isInvertedFlow ? 'is-inverted-flow' : ''}">${e.isInvertedFlow ? `⇢ ${escapeHtml(uiText('InvertedFlowBadge'))} ⇢` : '→'}</span>
                ${dstHtml}
                <span class="footer-badge ${e.isInvertedFlow ? 'muted' : 'hop'}">${escapeHtml(kinds)} · ${escapeHtml(uiCount('Refs', e.weight))}</span>
                <span class="footer-fullname">${escapeHtml(uiText('EdgeClickHint'))}</span>
            `;
            return;
        }
    }

    if (state.hoveredContainer) {
        const { kind, name, stats, isLane } = state.hoveredContainer;
        const pct = stats.total > 0 ? ((stats.reached / stats.total) * 100).toFixed(0) : '0';
        const reachBadge = isLane
            ? `<span class="footer-badge hop">${escapeHtml(uiCount('TypesInLane', stats.total))}</span>`
            : (state.spotlight
                ? `<span class="footer-badge hop">${escapeHtml(uiText('ContainerReached', stats.reached, stats.total, pct))}</span>`
                : `<span class="footer-badge muted">${escapeHtml(uiCount('Types', stats.total))}</span>`);
        const hint = isLane ? '' : `<span class="footer-fullname">${escapeHtml(uiText('ZoomHint'))}</span>`;
        el.footerElementInfo.innerHTML = `
            ${iconImgHtml(state.icons, kind)}
            <span class="footer-name">${escapeHtml(name)}</span>
            ${reachBadge}
            ${hint}
        `;
        return;
    }

    const focusId = state.hoveredTypeId || state.selectedTypeId;
    const t = focusId ? state.typesById.get(focusId) : null;
    if (!t) {
        el.footerElementInfo.innerHTML = `<span class="footer-idle">${escapeHtml(uiText('FooterIdleHint'))}</span>`;
        return;
    }

    const sp = state.spotlight;
    let statusBadge = '';
    if (sp) {
        if (t.id === sp.startTypeId) {
            statusBadge = `<span class="footer-badge start">${escapeHtml(uiText('BadgeStart'))}</span>`;
        } else if (sp.primaryDistances[t.id] !== undefined) {
            statusBadge = `<span class="footer-badge hop">${escapeHtml(uiText('Hop', sp.primaryDistances[t.id]))}</span>`;
            if (state.cycleSet.has(t.id)) {
                statusBadge += `<span class="footer-badge cycle">${escapeHtml(uiText('BadgeCycle'))}</span>`;
            }
        } else if (state.foldUtilities && t.isUtility) {
            statusBadge = `<span class="footer-badge muted">${escapeHtml(uiText('LegendUtility'))}</span>`;
        } else {
            statusBadge = `<span class="footer-badge muted">${escapeHtml(uiText('LegendUnreached'))}</span>`;
        }
    }

    const locSpan = state.model?.hasLocMetrics ? `<span>${escapeHtml(uiText('MetricLoc', t.linesOfCode))}</span>` : '';
    el.footerElementInfo.innerHTML = `
        ${iconImgHtml(state.icons, t.elementType)}
        <span class="footer-name">${escapeHtml(t.name)}</span>
        <span class="footer-fullname" title="${escapeHtml(t.fullName)}">${escapeHtml(t.fullName)}</span>
        ${statusBadge}
        <span class="footer-metrics">
            <span>${escapeHtml(uiText('MetricIn', t.fanIn))}</span>
            <span>${escapeHtml(uiText('MetricOut', t.fanOut))}</span>
            <span>${escapeHtml(uiText('MetricMembers', t.memberCount))}</span>
            ${locSpan}
        </span>
    `;
}

function renderFooterUtilitiesChip() {
    const hits = state.spotlight?.foldedUtilityHits || [];
    if (!state.foldUtilities || hits.length === 0) {
        el.btnUtilPopover.classList.add('hidden');
        el.utilPopover.classList.add('hidden');
        return;
    }

    el.btnUtilPopover.classList.remove('hidden');
    el.btnUtilPopover.textContent = '⊞ ' + uiText('UtilitiesTouched', hits.length);

    if (!state.utilPopoverOpen) {
        el.utilPopover.classList.add('hidden');
        return;
    }

    el.utilPopover.classList.remove('hidden');
    el.utilPopover.innerHTML = `
        <div class="util-popover-title">${escapeHtml(uiText('UtilPopoverTitle'))}</div>
        <div class="util-popover-list"></div>
    `;
    const list = el.utilPopover.querySelector('.util-popover-list');
    for (const u of hits) {
        const chip = document.createElement('button');
        chip.className = 'util-chip';
        chip.title = uiText('UtilChipTooltip', u.fullName, u.fanIn);
        chip.innerHTML = `${iconImgHtml(state.icons, u.elementType, 'elem-icon sm')}<span>${escapeHtml(u.name)} (${u.fanIn})</span>`;
        chip.addEventListener('click', () => {
            state.utilPopoverOpen = false;
            setStartType(u.id, true);
        });
        list.appendChild(chip);
    }
}

function renderFooterPathRow() {
    el.footerPathSteps.innerHTML = '';

    // With multi-selection in Trace Columns a single shortest path is misleading, so keep the row empty.
    if (state.flowMode === 'trace' && state.traceColumns.some(c => c.selectedIds.length > 1)) {
        return;
    }

    // Pin-Lock: pinned target stays calmly in Footer Row 2 while hovering other items.
    const pinnedTarget = state.selectedTypeId && state.selectedTypeId !== state.startTypeId
        ? state.selectedTypeId
        : null;
    const hoveredReached = !pinnedTarget && state.hoveredTypeId &&
        state.spotlight?.primaryDistances?.[state.hoveredTypeId] !== undefined
        ? state.hoveredTypeId
        : null;
    const focusId = pinnedTarget || hoveredReached;
    const path = reconstructShortestPath(state.spotlight, focusId);

    if (!path || path.nodes.length < 2) {
        el.footerPathSteps.innerHTML = `<span class="footer-idle">${escapeHtml(state.startTypeId ? uiText('PathIdleHint') : '')}</span>`;
        return;
    }

    path.nodes.forEach((nid, idx) => {
        const t = state.typesById.get(nid);
        if (!t) return;

        if (idx > 0) {
            const edge = path.edges[idx - 1];
            const arrow = document.createElement('span');
            arrow.className = 'story-arrow' + (edge.isInvertedFlow ? ' is-inverted-flow' : '');
            const badge = formatKindsBadge(edge.kinds, edge.isInvertedFlow);
            const sym = edge.isInvertedFlow
                ? (edge.direction === 'incoming' ? '⇠' : '⇢')
                : (edge.direction === 'incoming' ? '←' : '→');
            arrow.title = edge.isInvertedFlow
                ? uiText('ImplementsInvertedTooltip')
                : `${(edge.kinds || []).join(', ')} (${uiCount('Refs', edge.weight)})`;
            arrow.textContent = `${sym} ${badge} ${sym}`;
            el.footerPathSteps.appendChild(arrow);
        }

        const btn = document.createElement('button');
        btn.className = 'story-node' +
            (idx === 0 ? ' is-start' : '') +
            (idx === path.nodes.length - 1 && idx > 0 ? ' is-target' : '');
        btn.title = uiText('PathNodeTooltip', t.fullName);
        btn.innerHTML = `${iconImgHtml(state.icons, t.elementType, 'elem-icon sm')}<span>${escapeHtml(t.name)}</span>`;
        btn.addEventListener('click', () => selectType(nid));
        btn.addEventListener('dblclick', () => setStartType(nid, true));
        el.footerPathSteps.appendChild(btn);
    });
}

// ==================== Header KPIs, Legend, Breadcrumbs, Muted Bar ====================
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
        chip.innerHTML = `<span>${escapeHtml(t.name)}</span><button>&times;</button>`;
        chip.querySelector('button').addEventListener('click', () => {
            state.mutedIds.delete(id);
            resetTraceColumns();
            requestSpotlightFromHost();
        });
        el.mutedChips.appendChild(chip);
    }
}

function renderKpiAndLegend() {
    const totalTypes = state.typesById.size;
    const totalAsms = state.assemblies.length;
    const sp = state.spotlight;

    if (!sp) {
        el.kpiSummary.innerHTML = totalTypes > 0
            ? `<span class="kpi-pill">${escapeHtml(uiText('KpiTotals', totalTypes, totalAsms))}</span>`
            : '';
        el.mapLegend.innerHTML = `<span class="legend-item">${escapeHtml(uiText('LegendIdle'))}</span>`;
        return;
    }

    const reached = Object.keys(sp.primaryDistances).length;
    const pct = totalTypes > 0 ? ((reached / totalTypes) * 100).toFixed(1) : '0.0';
    let html = `<span class="kpi-pill impact">${escapeHtml(uiText('KpiReachedTypes', reached, totalTypes, pct))}</span>`;
    html += `<span class="kpi-pill">${escapeHtml(uiText('KpiTouchedAssemblies', sp.touchedAssemblyIds.length, totalAsms))}</span>`;
    if (state.cycleSet.size > 0) {
        html += `<span class="kpi-pill cycle">${escapeHtml(uiCount('KpiCycles', state.cycleSet.size))}</span>`;
    }
    el.kpiSummary.innerHTML = html;

    const items = [legendSwatch('#f59e0b', uiText('LegendStart'))];
    const hopColors = state.direction === 'incoming'
        ? ['#047857', '#10b981', '#6ee7b7']
        : ['#1d4ed8', '#3b82f6', '#93c5fd'];
    items.push(
        legendSwatch(hopColors[0], uiText('Hop', 1)),
        legendSwatch(hopColors[1], uiText('Hop', 2)),
        legendSwatch(hopColors[2], uiText('HopOrMore', 3)));
    if (state.foldUtilities && (state.model?.utilityCount || 0) > 0) {
        items.push(`<span class="legend-item"><span class="legend-swatch hatched"></span>${escapeHtml(uiText('LegendUtility'))}</span>`);
    }
    items.push(legendSwatch('#e5e7eb', uiText('LegendUnreached')));
    el.mapLegend.innerHTML = items.join('');
}

function legendSwatch(color, label) {
    return `<span class="legend-item"><span class="legend-swatch" style="background:${color}"></span>${escapeHtml(label)}</span>`;
}

function renderBreadcrumbs() {
    const parts = [{ label: uiText('SolutionRoot'), scope: { level: 'root', id: null } }];
    if (state.zoomScope.level === 'assembly') {
        const asm = state.assemblies.find(a => a.id === state.zoomScope.id);
        if (asm) parts.push({ label: asm.name, scope: state.zoomScope });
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
        if (idx < parts.length - 1) {
            btn.addEventListener('click', () => {
                state.zoomScope = p.scope;
                state.selectedTypeId = null;
                state.selectedEdgeKeys.clear();
                state.hoveredTypeId = null;
                renderBreadcrumbs();
                renderTreemap();
                if (state.flowMode === 'subway') applySubwayHighlight(el.subwaySvg, state, null);
                renderGlobalFooter();
                updateSendExplorerButton();
            });
        }
        el.mapBreadcrumbs.appendChild(btn);
    });
}

// Upper bound for "send everything reached": keeps Code Explorer well below its element soft limit.
const MAX_REACHED_TO_EXPLORER = 60;

function getReachedIdsForExplorer() {
    if (!state.spotlight) return [];
    const dist = state.spotlight.primaryDistances;
    return Object.keys(dist)
        .sort((a, b) => dist[a] - dist[b])
        .slice(0, MAX_REACHED_TO_EXPLORER);
}

function updateSendExplorerButton() {
    if (!state.startTypeId) {
        el.btnSendExplorer.disabled = true;
        el.btnSendExplorer.textContent = uiText('SendToExplorer');
        return;
    }
    el.btnSendExplorer.disabled = false;
    if (state.flowMode === 'trace') {
        el.btnSendExplorer.textContent = uiText('SendTrail', getCuratedTraceIds().length);
        return;
    }

    const path = reconstructShortestPath(state.spotlight, state.selectedTypeId);
    if (path && path.nodes.length >= 2) {
        el.btnSendExplorer.textContent = uiText('SendPath', path.nodes.length);
        return;
    }

    const total = state.spotlight ? Object.keys(state.spotlight.primaryDistances).length : 1;
    el.btnSendExplorer.textContent = total > MAX_REACHED_TO_EXPLORER
        ? uiText('SendReachedTruncated', MAX_REACHED_TO_EXPLORER, total)
        : uiText('SendReached', total);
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

// ==================== Context Menu ====================
function openContextMenu(ev, typeId) {
    ev.preventDefault();
    ev.stopPropagation();
    const t = state.typesById.get(typeId);
    if (!t) return;

    const path = reconstructShortestPath(state.spotlight, typeId);
    const menu = el.contextMenu;
    menu.innerHTML = '';

    addMenuItem(menu, uiText('CtxSetStart'), () => setStartType(typeId, true));
    addMenuItem(menu, uiText('CtxSendType'), () => postToHost({ type: 'sendToExplorer', ids: [typeId] }));
    if (path && path.nodes.length >= 2) {
        addMenuItem(menu, uiText('CtxSendPath', path.nodes.length),
            () => postToHost({ type: 'sendToExplorer', ids: path.nodes }));
    }
    addSep(menu);
    addMenuItem(menu, uiText('CtxLocateInTree'), () => postToHost({ type: 'locateInTree', id: typeId }));
    if (t.hasSourceLocation) {
        addMenuItem(menu, uiText('CtxPreviewCode'), () => postToHost({ type: 'previewCode', id: typeId }));
        addMenuItem(menu, uiText('CtxOpenInEditor'), () => postToHost({ type: 'jumpToCode', id: typeId }));
    }
    if (typeId !== state.startTypeId) {
        addSep(menu);
        addMenuItem(menu, uiText('CtxHideForExploration'), () => {
            state.mutedIds.add(typeId);
            resetTraceColumns();
            requestSpotlightFromHost();
        });
    }

    menu.classList.remove('hidden');
    const mr = menu.getBoundingClientRect();
    menu.style.left = `${Math.max(6, Math.min(ev.clientX, window.innerWidth - mr.width - 8))}px`;
    menu.style.top = `${Math.max(6, Math.min(ev.clientY, window.innerHeight - mr.height - 8))}px`;
}

function addMenuItem(menu, label, handler) {
    const btn = document.createElement('button');
    btn.className = 'ctx-item';
    btn.textContent = label;
    btn.addEventListener('click', () => {
        el.contextMenu.classList.add('hidden');
        handler();
    });
    menu.appendChild(btn);
}

function addSep(menu) {
    const d = document.createElement('div');
    d.className = 'ctx-sep';
    menu.appendChild(d);
}

// ==================== Search Autocomplete ====================
let searchMatches = [];
let searchActiveIdx = -1;

function updateSearchDropdown(query) {
    if (!state.model || state.typesById.size === 0) {
        el.searchDropdown.classList.add('hidden');
        return;
    }
    const q = (query || '').trim().toLowerCase();
    const all = state.model.types;
    if (!q) {
        searchMatches = [...all].sort((a, b) => (b.fanOut - a.fanOut) || (a.fanIn - b.fanIn)).slice(0, 25);
    } else {
        searchMatches = all
            .map(t => {
                const n = t.name.toLowerCase();
                const f = t.fullName.toLowerCase();
                const score = n === q ? 1000 : n.startsWith(q) ? 500 : n.includes(q) ? 200 : f.includes(q) ? 100 : 0;
                return { t, score };
            })
            .filter(x => x.score > 0)
            .sort((a, b) => b.score - a.score || a.t.name.localeCompare(b.t.name))
            .slice(0, 35)
            .map(x => x.t);
    }
    searchActiveIdx = searchMatches.length > 0 ? 0 : -1;
    renderSearchDropdown();
}

function renderSearchDropdown() {
    if (searchMatches.length === 0) {
        el.searchDropdown.innerHTML = `<div class="search-item" style="color:#64748b;cursor:default">${escapeHtml(uiText('NoMatchingType'))}</div>`;
        el.searchDropdown.classList.remove('hidden');
        return;
    }
    el.searchDropdown.innerHTML = '';
    searchMatches.forEach((t, idx) => {
        const item = document.createElement('div');
        item.className = 'search-item' + (idx === searchActiveIdx ? ' active' : '');
        item.innerHTML = `
            ${iconImgHtml(state.icons, t.elementType)}
            <div class="search-item-main">
                <div class="search-item-name">${escapeHtml(t.name)}</div>
                <div class="search-item-meta">${escapeHtml(t.assemblyName)} · ${escapeHtml(t.namespaceName)}</div>
            </div>
            <span class="search-item-stats">${escapeHtml(uiText('SearchItemStats', t.fanIn, t.fanOut))}</span>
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
function syncSegmented(selector, dataKey, value) {
    document.querySelectorAll(selector).forEach(b => b.classList.toggle('active', b.dataset[dataKey] === value));
}

function initEvents() {
    el.startSearch.addEventListener('focus', () => {
        el.startSearch.select();
        const curName = state.typesById.get(state.startTypeId)?.name;
        updateSearchDropdown(el.startSearch.value === curName ? '' : el.startSearch.value);
    });
    el.startSearch.addEventListener('input', () => updateSearchDropdown(el.startSearch.value));
    el.startSearch.addEventListener('blur', () => setTimeout(() => el.searchDropdown.classList.add('hidden'), 120));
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
    el.btnBack.addEventListener('click', () => {
        if (state.historyIndex > 0) setStartType(state.history[--state.historyIndex], false);
    });
    el.btnForward.addEventListener('click', () => {
        if (state.historyIndex < state.history.length - 1) setStartType(state.history[++state.historyIndex], false);
    });

    document.querySelectorAll('[data-dir]').forEach(btn => {
        btn.addEventListener('click', () => {
            state.direction = btn.dataset.dir;
            syncSegmented('[data-dir]', 'dir', state.direction);
            resetTraceColumns();
            requestSpotlightFromHost();
        });
    });

    el.hopSlider.addEventListener('input', () => {
        state.maxHops = Number(el.hopSlider.value);
        state.unlimitedHops = false;
        el.hopUnlimited.checked = false;
        el.hopValue.textContent = String(state.maxHops);
        requestSpotlightFromHost();
    });
    el.hopUnlimited.addEventListener('change', () => {
        state.unlimitedHops = el.hopUnlimited.checked;
        el.hopSlider.disabled = state.unlimitedHops;
        el.hopValue.textContent = state.unlimitedHops ? '∞' : String(state.maxHops);
        requestSpotlightFromHost();
    });

    el.btnFlow.addEventListener('click', () => {
        state.showFlow = !state.showFlow;
        el.btnFlow.classList.toggle('active', state.showFlow);
        resetTraceColumns();
        requestSpotlightFromHost();
    });
    el.btnUtilities.addEventListener('click', () => {
        state.foldUtilities = !state.foldUtilities;
        el.btnUtilities.classList.toggle('active', state.foldUtilities);
        resetTraceColumns();
        requestSpotlightFromHost();
    });
    el.btnClearMuted.addEventListener('click', () => {
        state.mutedIds.clear();
        resetTraceColumns();
        requestSpotlightFromHost();
    });

    document.querySelectorAll('[data-layout]').forEach(btn => {
        btn.addEventListener('click', () => {
            state.layout = btn.dataset.layout;
            syncSegmented('[data-layout]', 'layout', state.layout);
            el.workspace.className = `workspace layout-${state.layout}`;
            el.mapPane.style.flex = '';
            el.flowPane.style.flex = '';
            requestAnimationFrame(() => {
                renderTreemap();
                renderFlowPane();
            });
        });
    });

    document.querySelectorAll('[data-weight]').forEach(btn => {
        btn.addEventListener('click', () => {
            if (btn.disabled) return;
            state.weightMode = btn.dataset.weight;
            syncSegmented('[data-weight]', 'weight', state.weightMode);
            renderTreemap();
        });
    });

    document.querySelectorAll('[data-flowmode]').forEach(btn => {
        btn.addEventListener('click', () => {
            state.flowMode = btn.dataset.flowmode;
            syncSegmented('[data-flowmode]', 'flowmode', state.flowMode);
            if (state.flowMode === 'trace' && state.startTypeId && state.traceColumns.length <= 1) {
                requestTraceColumnFromHost(1);
            }
            renderFlowPane();
            renderGlobalFooter();
            updateSendExplorerButton();
        });
    });

    document.querySelectorAll('[data-laneby]').forEach(btn => {
        btn.addEventListener('click', () => {
            state.laneBy = btn.dataset.laneby;
            state.expandedCells.clear();
            syncSegmented('[data-laneby]', 'laneby', state.laneBy);
            renderFlowPane();
        });
    });

    el.chkSameHop.addEventListener('change', () => {
        state.showSameHopEdges = el.chkSameHop.checked;
        renderFlowPane();
    });
    el.chkBackEdges.addEventListener('change', () => {
        state.showBackEdges = el.chkBackEdges.checked;
        renderFlowPane();
    });
    el.btnTraceReset.addEventListener('click', () => {
        resetTraceColumns();
        renderFlowPane();
        renderGlobalFooter();
        updateSendExplorerButton();
    });

    el.btnSendExplorer.addEventListener('click', () => {
        if (!state.startTypeId) return;
        if (state.flowMode === 'trace') {
            postToHost({ type: 'sendToExplorer', ids: getCuratedTraceIds() });
        } else {
            const path = reconstructShortestPath(state.spotlight, state.selectedTypeId);
            if (path && path.nodes.length >= 2) {
                postToHost({ type: 'sendToExplorer', ids: path.nodes });
            } else if (state.spotlight) {
                postToHost({ type: 'sendToExplorer', ids: getReachedIdsForExplorer() });
            }
        }
    });

    el.btnUtilPopover.addEventListener('click', (ev) => {
        ev.stopPropagation();
        state.utilPopoverOpen = !state.utilPopoverOpen;
        renderFooterUtilitiesChip();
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
        const pct = Math.max(18, Math.min(82, ((ev.clientY - wr.top) / wr.height) * 100));
        el.mapPane.style.flex = `0 0 ${pct}%`;
        el.flowPane.style.flex = `1 1 ${100 - pct}%`;
        renderTreemap();
    });
    window.addEventListener('mouseup', () => {
        if (!dragging) return;
        dragging = false;
        el.splitter.classList.remove('dragging');
        renderTreemap();
        if (state.flowMode === 'trace') drawTraceConnectors(el.traceColumns, el.traceConnectors, el.traceScroll, state, state.activeTraceCallbacks);
    });

    // Clicking empty canvas background in Treemap or Subway releases any active pin
    el.mapSvg.addEventListener('click', () => clearSelection());
    el.subwaySvg.addEventListener('click', () => clearSelection());

    window.addEventListener('click', () => {
        el.contextMenu.classList.add('hidden');
        if (state.utilPopoverOpen) {
            state.utilPopoverOpen = false;
            renderFooterUtilitiesChip();
        }
    });
    window.addEventListener('keydown', (ev) => {
        if (ev.key === 'Escape') {
            el.contextMenu.classList.add('hidden');
            state.utilPopoverOpen = false;
            if (state.selectedTypeId || state.selectedEdgeKeys.size > 0) {
                clearSelection();
            } else {
                renderFooterUtilitiesChip();
            }
        }
    });

    el.traceScroll.addEventListener('scroll', () =>
        requestAnimationFrame(() => drawTraceConnectors(el.traceColumns, el.traceConnectors, el.traceScroll, state, state.activeTraceCallbacks)));

    let resizeRaf = 0;
    let lastMapW = 0;
    let lastMapH = 0;
    const ro = new ResizeObserver(() => {
        cancelAnimationFrame(resizeRaf);
        resizeRaf = requestAnimationFrame(() => {
            const mr = el.mapStage.getBoundingClientRect();
            const mw = Math.floor(mr.width);
            const mh = Math.floor(mr.height);
            if (mw !== lastMapW || mh !== lastMapH) {
                lastMapW = mw;
                lastMapH = mh;
                renderTreemap();
            }
            if (state.flowMode === 'trace') drawTraceConnectors(el.traceColumns, el.traceConnectors, el.traceScroll, state, state.activeTraceCallbacks);
        });
    });
    ro.observe(el.mapStage);
    ro.observe(el.flowPane);
}

window.featureMapApi = {
    loadData,
    applySpotlight,
    applyTraceNeighbors,
    setStartType: (typeId) => setStartType(typeId, true)
};

initEvents();
postToHost({ type: 'ready' });
