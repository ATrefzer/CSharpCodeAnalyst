import { svgEl, truncate, formatString, reconstructShortestPath } from './utils.js';

const MAX_CARDS_PER_CELL = 7;

/**
 * Renders the 2D Swimlane Subway Map (Module x Hop) with:
 * - Stable station ordering (never jumps on selection)
 * - Clean routing for forward, same-hop (side gutter), and backward (cycle) edges
 * - Accurate dependency arrowhead direction in Incoming mode
 * - Clickable edges that populate the right Info Panel
 */
export function renderSubwayView(svg, scrollContainer, state, callbacks) {
    const sp = state.spotlight;
    if (!sp) {
        svg.innerHTML = '';
        return;
    }

    const visibleIds = new Set(Object.keys(sp.primaryDistances));

    // Group types by (lane, hop)
    const lanesMap = new Map();
    let maxHopFound = 0;

    for (const id of visibleIds) {
        const t = state.typesById.get(id);
        if (!t) continue;
        const hop = sp.primaryDistances[id] ?? 0;
        if (hop > maxHopFound) maxHopFound = hop;

        const laneId = state.laneBy === 'namespace' ? t.namespaceId : t.assemblyId;
        const laneName = state.laneBy === 'namespace'
            ? formatNamespaceLaneName(t)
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

    const lanes = [...lanesMap.values()].sort((a, b) => {
        if (a.minHop !== b.minHop) return a.minHop - b.minHop;
        const diff = (a.hopSum / a.count) - (b.hopSum / b.count);
        return Math.abs(diff) > 0.05 ? diff : a.name.localeCompare(b.name);
    });

    const laneLabelW = state.laneBy === 'namespace' ? 210 : 168;
    const colW = 224;
    const cardW = 172;
    const cardH = 26;
    const cardGap = 6;
    const headerH = 32;
    const lanePadY = 12;

    let curY = headerH;
    const laneGeom = [];
    const stationPos = new Map();
    const hiddenInCells = [];

    // If a station is pinned, collect its shortest-path nodes so any path ancestor hidden
    // inside a "+ N more" cell is surfaced right above the pill (leaving existing cards untouched).
    const pinnedPathSet = new Set();
    if (state.selectedTypeId) {
        const pinnedPath = reconstructShortestPath(sp, state.selectedTypeId);
        if (pinnedPath) {
            for (const nid of pinnedPath.nodes) pinnedPathSet.add(nid);
        }
    }

    const computeVisibleCellSlice = (list, expanded) => {
        if (expanded || list.length <= MAX_CARDS_PER_CELL) {
            return { shown: list, hiddenCount: 0 };
        }
        const shown = list.slice(0, MAX_CARDS_PER_CELL);
        const shownIds = new Set(shown.map(t => t.id));
        for (let i = MAX_CARDS_PER_CELL; i < list.length; i++) {
            if (pinnedPathSet.has(list[i].id) && !shownIds.has(list[i].id)) {
                shown.push(list[i]);
                shownIds.add(list[i].id);
            }
        }
        return { shown, hiddenCount: list.length - shown.length };
    };

    for (const lane of lanes) {
        let maxCards = 1;
        for (const [hop, list] of lane.byHop) {
            // Stable order: Start first, then degree & name. Never reorder existing cards on selection!
            list.sort((a, b) => {
                if (a.id === sp.startTypeId) return -1;
                if (b.id === sp.startTypeId) return 1;
                return (b.fanOut + b.fanIn) - (a.fanOut + a.fanIn) || a.name.localeCompare(b.name);
            });

            const cellKey = `${lane.id}::${hop}`;
            const expanded = state.expandedCells.has(cellKey);
            const { shown, hiddenCount } = computeVisibleCellSlice(list, expanded);
            const rows = shown.length + (hiddenCount > 0 ? 1 : 0);
            if (rows > maxCards) maxCards = rows;
        }

        const laneH = Math.max(54, lanePadY * 2 + maxCards * cardH + Math.max(0, maxCards - 1) * cardGap);
        laneGeom.push({ lane, y: curY, h: laneH });

        for (const [hop, list] of lane.byHop) {
            const cellKey = `${lane.id}::${hop}`;
            const expanded = state.expandedCells.has(cellKey);
            const { shown, hiddenCount } = computeVisibleCellSlice(list, expanded);
            const x = laneLabelW + hop * colW + 16;

            shown.forEach((t, i) => {
                const y = curY + lanePadY + i * (cardH + cardGap);
                stationPos.set(t.id, { x, y, w: cardW, h: cardH, hop, laneId: lane.id, type: t });
            });

            if (hiddenCount > 0) {
                const y = curY + lanePadY + shown.length * (cardH + cardGap);
                hiddenInCells.push({ cellKey, x, y, w: cardW, h: 22, moreCount: hiddenCount });
            }
        }
        curY += laneH;
    }

    const totalW = Math.max(scrollContainer.clientWidth - 2, laneLabelW + (maxHopFound + 1) * colW + 48);
    const totalH = Math.max(scrollContainer.clientHeight - 2, curY + 22);

    svg.setAttribute('width', totalW);
    svg.setAttribute('height', totalH);
    svg.setAttribute('viewBox', `0 0 ${totalW} ${totalH}`);
    svg.innerHTML = '';

    const defs = svgEl('defs');
    defs.innerHTML = `
        <marker id="sub-arrow" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="8" markerHeight="8" markerUnits="userSpaceOnUse" orient="auto-start-reverse">
            <path d="M 0 1.5 L 9 5 L 0 8.5 z" fill="#64748b" />
        </marker>
        <marker id="sub-arrow-bridge" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="8" markerHeight="8" markerUnits="userSpaceOnUse" orient="auto-start-reverse">
            <path d="M 0 1.5 L 9 5 L 0 8.5 z" fill="#7c3aed" />
        </marker>
        <marker id="sub-arrow-back" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="8" markerHeight="8" markerUnits="userSpaceOnUse" orient="auto-start-reverse">
            <path d="M 0 1.5 L 9 5 L 0 8.5 z" fill="#dc2626" />
        </marker>
    `;
    svg.appendChild(defs);

    const bgLayer = svgEl('g');
    const edgeLayer = svgEl('g', { id: 'subway-edges' });
    const nodeLayer = svgEl('g', { id: 'subway-nodes' });
    svg.appendChild(bgLayer);
    svg.appendChild(edgeLayer);
    svg.appendChild(nodeLayer);

    // Column headers
    bgLayer.appendChild(svgEl('rect', { x: 0, y: 0, width: totalW, height: headerH, fill: '#f1f5f9' }));
    bgLayer.appendChild(svgEl('line', { x1: 0, y1: headerH, x2: totalW, y2: headerH, stroke: '#cbd5e1', 'stroke-width': 1 }));

    const lblMod = svgEl('text', { x: 12, y: 20, fill: '#475569', 'font-size': 10.5, 'font-weight': '700' });
    lblMod.textContent = state.laneBy === 'namespace' ? 'MODULE (NAMESPACE)' : 'MODULE (ASSEMBLY)';
    bgLayer.appendChild(lblMod);

    for (let h = 0; h <= maxHopFound; h++) {
        const cx = laneLabelW + h * colW;
        bgLayer.appendChild(svgEl('line', {
            x1: cx, y1: 0, x2: cx, y2: totalH,
            stroke: '#e2e8f0', 'stroke-width': 1, 'stroke-dasharray': h === 0 ? '' : '3,3'
        }));
        const colTitle = svgEl('text', {
            x: cx + 16, y: 20,
            fill: h === 0 ? '#b45309' : '#334155',
            'font-size': 10.5, 'font-weight': '700'
        });
        const dirTag = state.direction === 'incoming' ? ' (← uses)' : (state.direction === 'both' ? ' (↔)' : '');
        colTitle.textContent = h === 0 ? '★ HOP 0 (START)' : `HOP ${h}${dirTag}`;
        bgLayer.appendChild(colTitle);
    }

    // Lane stripes
    laneGeom.forEach(({ lane, y, h }, idx) => {
        bgLayer.appendChild(svgEl('rect', { x: 0, y, width: totalW, height: h, fill: idx % 2 === 0 ? '#ffffff' : '#f8fafc' }));
        bgLayer.appendChild(svgEl('line', { x1: 0, y1: y + h, x2: totalW, y2: y + h, stroke: '#e2e8f0', 'stroke-width': 1 }));
        bgLayer.appendChild(svgEl('rect', { x: 0, y: y + 1, width: 4, height: h - 2, fill: state.assemblyColor.get(lane.id) || '#cbd5e1' }));

        const laneHit = svgEl('g', { style: 'cursor: default' });
        const titleEl = svgEl('title');
        titleEl.textContent = `${lane.name} (${lane.count} ${lane.count === 1 ? 'type' : 'types'})`;
        laneHit.appendChild(titleEl);
        laneHit.appendChild(svgEl('rect', { x: 4, y, width: laneLabelW - 8, height: h, fill: 'transparent' }));

        const label = svgEl('text', { x: 12, y: y + 22, fill: '#0f172a', 'font-size': 11.5, 'font-weight': '600' });
        label.textContent = truncate(lane.name, state.laneBy === 'namespace' ? 28 : 22);
        laneHit.appendChild(label);

        const sub = svgEl('text', { x: 12, y: y + 36, fill: '#64748b', 'font-size': 10 });
        sub.textContent = `${lane.count} ${lane.count === 1 ? 'type' : 'types'}`;
        laneHit.appendChild(sub);

        laneHit.addEventListener('mouseenter', () => callbacks.onHoverLane?.(
            state.laneBy === 'namespace' ? 'Namespace' : 'Assembly',
            lane.name,
            lane.count
        ));
        laneHit.addEventListener('mouseleave', () => callbacks.onLeave());
        bgLayer.appendChild(laneHit);
    });

    // Draw edges with clean category-specific routing + clickable hit-targets
    let sameHopSlot = 0;
    for (const e of sp.subwayEdges || []) {
        if (e.category === 'sameHop' && !state.showSameHopEdges) continue;
        if (e.category === 'backward' && !state.showBackEdges) continue;

        const sPos = stationPos.get(e.fromId);
        const tPos = stationPos.get(e.toId);
        if (!sPos || !tPos) continue;

        const d = buildEdgePath(e, sPos, tPos, sameHopSlot++);
        const isBack = e.category === 'backward';
        const isSame = e.category === 'sameHop';
        const stroke = isBack ? '#dc2626' : (e.isBridge ? '#7c3aed' : (isSame ? '#64748b' : '#94a3b8'));
        const marker = isBack ? 'url(#sub-arrow-back)' : (e.isBridge ? 'url(#sub-arrow-bridge)' : 'url(#sub-arrow)');
        const edgeKey = `${e.dependencySourceId}->${e.dependencyTargetId}:${e.isBridge}`;
        const isSelectedEdge = state.selectedEdgeKey === edgeKey;

        const attrs = {
            d,
            stroke,
            'stroke-width': e.isBridge ? 1.6 : 1.35,
            'stroke-dasharray': e.isBridge ? '5,3' : (isBack || isSame ? '3,3' : ''),
            opacity: isBack ? 0.6 : (isSame ? 0.55 : 0.7),
            class: 'subway-edge' + (isSelectedEdge ? ' selected-edge' : ''),
            'data-from': e.fromId,
            'data-to': e.toId,
            'data-edge-key': edgeKey
        };

        if (e.arrowPointsToFrom) {
            attrs['marker-start'] = marker;
        } else {
            attrs['marker-end'] = marker;
        }

        const visiblePath = svgEl('path', attrs);
        const hitPath = svgEl('path', { d, class: 'subway-edge-hit' });

        hitPath.addEventListener('mouseenter', () => {
            visiblePath.classList.add('highlighted');
            callbacks.onHoverEdge(e);
        });
        hitPath.addEventListener('mouseleave', () => {
            visiblePath.classList.remove('highlighted');
            callbacks.onLeave();
        });
        hitPath.addEventListener('click', (ev) => {
            ev.stopPropagation();
            callbacks.onClickEdge(e, edgeKey);
        });

        edgeLayer.appendChild(visiblePath);
        edgeLayer.appendChild(hitPath);
    }

    // Draw station cards with real element icons
    for (const [id, pos] of stationPos) {
        const t = pos.type;
        const isStart = id === sp.startTypeId;
        const isSelected = id === state.selectedTypeId;
        const isCycle = state.cycleSet.has(id);
        const isIface = t.elementType === 'Interface';

        const g = svgEl('g', {
            class: 'station-group' + (isSelected ? ' selected' : ''),
            'data-type-id': id
        });

        const fill = isStart ? '#fef3c7' : (isIface ? '#f5fdf0' : '#ffffff');
        const border = isStart ? '#f59e0b' : (isCycle ? '#ef4444' : (isIface ? '#84cc16' : '#cbd5e1'));

        g.appendChild(svgEl('rect', {
            x: pos.x, y: pos.y, width: pos.w, height: pos.h, rx: 6,
            fill, stroke: border, 'stroke-width': isStart ? 1.8 : 1.1, class: 'station-card'
        }));

        const iconUri = state.icons[t.elementType] || state.icons.Other;
        if (iconUri) {
            g.appendChild(svgEl('image', {
                href: iconUri, x: pos.x + 6, y: pos.y + 5, width: 16, height: 16
            }));
        }

        const nameTxt = svgEl('text', {
            x: pos.x + 26, y: pos.y + 16.5, fill: '#0f172a',
            'font-size': 11, 'font-weight': isStart ? '700' : '600'
        });
        nameTxt.textContent = truncate(t.name, isCycle ? 18 : 21);
        g.appendChild(nameTxt);

        if (isCycle) {
            const cyc = svgEl('text', {
                x: pos.x + pos.w - 10, y: pos.y + 16.5, 'text-anchor': 'middle',
                fill: '#dc2626', 'font-size': 11, 'font-weight': '700'
            });
            cyc.textContent = '⟳';
            g.appendChild(cyc);
        }

        g.addEventListener('mouseenter', () => {
            if (!state.selectedTypeId) {
                applySubwayHighlight(svg, state, id);
            }
            callbacks.onHoverType(id);
        });
        g.addEventListener('mouseleave', () => {
            callbacks.onLeave();
        });
        g.addEventListener('click', (ev) => {
            ev.stopPropagation();
            callbacks.onClickType(id);
        });
        g.addEventListener('dblclick', (ev) => {
            ev.stopPropagation();
            callbacks.onDblClickType(id);
        });
        g.addEventListener('contextmenu', (ev) => callbacks.onContextMenu(ev, id));

        nodeLayer.appendChild(g);
    }

    // "+ N more" pills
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
        txt.textContent = formatString(state.strings.moreTypesInCell || '+ {0} more', pill.moreCount);
        g.appendChild(txt);
        g.addEventListener('click', () => {
            state.expandedCells.add(pill.cellKey);
            callbacks.onExpandCell();
        });
        nodeLayer.appendChild(g);
    }

    // Preserve active highlight (pinned selection wins over hover)
    applySubwayHighlight(svg, state, state.selectedTypeId || state.hoveredTypeId);
}

/**
 * Highlights a station's upstream path + incident edges without re-rendering or moving any card.
 */
export function applySubwayHighlight(svg, state, focusId) {
    const stations = svg.querySelectorAll('.station-group');
    const edges = svg.querySelectorAll('.subway-edge');

    stations.forEach(g => {
        const id = g.getAttribute('data-type-id');
        g.classList.toggle('selected', id === state.selectedTypeId);
    });

    if (!focusId || !state.spotlight) {
        stations.forEach(g => g.classList.remove('dimmed'));
        edges.forEach(e => {
            e.classList.remove('dimmed', 'highlighted');
            e.classList.toggle('selected-edge', e.getAttribute('data-edge-key') === state.selectedEdgeKey);
        });
        return;
    }

    const path = reconstructShortestPath(state.spotlight, focusId);
    const keepNodes = new Set(path ? path.nodes : [focusId]);

    edges.forEach(edge => {
        const f = edge.getAttribute('data-from');
        const t = edge.getAttribute('data-to');
        const isSelected = edge.getAttribute('data-edge-key') === state.selectedEdgeKey;
        const onPath = path && path.edges.some(pe =>
            (pe.fromId === f && pe.toId === t) || (pe.fromId === t && pe.toId === f));
        const incident = f === focusId || t === focusId;

        edge.classList.toggle('selected-edge', isSelected);
        if (onPath || incident || isSelected) {
            edge.classList.add('highlighted');
            edge.classList.remove('dimmed');
            keepNodes.add(f);
            keepNodes.add(t);
        } else {
            edge.classList.add('dimmed');
            edge.classList.remove('highlighted');
        }
    });

    stations.forEach(g => {
        g.classList.toggle('dimmed', !keepNodes.has(g.getAttribute('data-type-id')));
    });
}

function formatNamespaceLaneName(t) {
    if (!t.namespaceName || t.namespaceName === '(global)') {
        return `(global) (${t.assemblyName})`;
    }
    if (t.namespaceName === t.assemblyName || t.namespaceName.startsWith(t.assemblyName + '.')) {
        return t.namespaceName;
    }
    return `${t.namespaceName} (${t.assemblyName})`;
}

function buildEdgePath(e, sPos, tPos, slotIdx) {
    if (e.category === 'forward') {
        const x1 = sPos.x + sPos.w;
        const y1 = sPos.y + sPos.h / 2;
        const x2 = tPos.x;
        const y2 = tPos.y + tPos.h / 2;
        // Short straight horizontal stubs at both ends guarantee strictly horizontal arrowheads
        // even when a curve spans hundreds of vertical pixels between swimlanes.
        const stub = Math.min(10, Math.max(4, (x2 - x1) * 0.2));
        const sx = x1 + stub;
        const ex = x2 - stub;
        const dx = Math.max(12, (ex - sx) * 0.5);
        return `M ${x1} ${y1} L ${sx} ${y1} C ${sx + dx} ${y1}, ${ex - dx} ${y2}, ${ex} ${y2} L ${x2} ${y2}`;
    }

    if (e.category === 'sameHop') {
        // Clean right-side gutter arc: never pierces stacked cards or shoots into the card above!
        const x = sPos.x + sPos.w;
        const y1 = sPos.y + sPos.h / 2;
        const y2 = tPos.y + tPos.h / 2;
        const bulge = 14 + (slotIdx % 4) * 6;
        return `M ${x} ${y1} C ${x + bulge} ${y1}, ${x + bulge} ${y2}, ${x} ${y2}`;
    }

    // Backward edge (Hop k -> Hop < k): routed cleanly from left edge of source to right edge of target with a gentle vertical offset
    const x1 = sPos.x;
    const y1 = sPos.y + 4;
    const x2 = tPos.x + tPos.w;
    const y2 = tPos.y + 4;
    const lift = Math.min(34, 16 + Math.abs(sPos.hop - tPos.hop) * 6);
    const cy = Math.min(y1, y2) - lift;
    return `M ${x1} ${y1} C ${x1 - 24} ${cy}, ${x2 + 24} ${cy}, ${x2} ${y2}`;
}
