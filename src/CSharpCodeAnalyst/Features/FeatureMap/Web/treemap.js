import {
    svgEl, truncate, isDarkFill, getTypeWeight,
    OUT_COLORS, IN_COLORS, reconstructShortestPath
} from './utils.js';

/**
 * Renders the Squarified Treemap (Assemblies -> Namespaces -> Types) and the
 * on-demand Shortest-Path SVG overlay.
 *
 * The squarified layout geometry depends only on the model, area weight mode, zoom scope, and
 * canvas size — not on the active spotlight. The built SVG nodes are therefore cached and reused
 * in place on spotlight updates (hops slider, start type, direction, flow, utility folding, mute),
 * updating only fills, strokes, labels, and cycle markers.
 */
let layoutCache = null;

export function renderTreemapView(svg, stage, state, callbacks) {
    if (!state.model || state.assemblies.length === 0 || state.layout === 'flow') {
        layoutCache = null;
        state.mapTypeRects.clear();
        svg.innerHTML = '';
        return;
    }

    const rect = stage.getBoundingClientRect();
    const width = Math.max(200, Math.floor(rect.width));
    const height = Math.max(120, Math.floor(rect.height));

    const canReuse = layoutCache &&
        layoutCache.svg === svg &&
        layoutCache.model === state.model &&
        layoutCache.width === width &&
        layoutCache.height === height &&
        layoutCache.weightMode === state.weightMode &&
        layoutCache.zoomLevel === state.zoomScope.level &&
        layoutCache.zoomId === state.zoomScope.id;

    if (canReuse) {
        layoutCache.callbacks = callbacks;
        applyTreemapSpotlight(svg, state, layoutCache);
        return;
    }

    state.mapTypeRects.clear();
    svg.setAttribute('viewBox', `0 0 ${width} ${height}`);
    svg.innerHTML = '';

    const defs = svgEl('defs');
    defs.innerHTML = `
        <pattern id="util-hatch" width="6" height="6" patternUnits="userSpaceOnUse" patternTransform="rotate(45)">
            <rect width="6" height="6" fill="#e2e8f0" />
            <line x1="0" y1="0" x2="0" y2="6" stroke="#94a3b8" stroke-width="1.6" />
        </pattern>
        <marker id="path-arrow-normal" viewBox="0 0 10 10" refX="7.5" refY="5" markerWidth="7" markerHeight="7" orient="auto">
            <path d="M 0 1 L 9 5 L 0 9 L 2.2 5 z" fill="#ea580c" />
        </marker>
        <marker id="path-arrow-incoming" viewBox="0 0 10 10" refX="7.5" refY="5" markerWidth="7" markerHeight="7" orient="auto">
            <path d="M 0 1 L 9 5 L 0 9 L 2.2 5 z" fill="#047857" />
        </marker>
        <marker id="path-arrow-inverted-flow" viewBox="0 0 10 10" refX="7.5" refY="5" markerWidth="7" markerHeight="7" orient="auto">
            <path d="M 0 1 L 9 5 L 0 9 L 2.2 5 z" fill="#7c3aed" />
        </marker>
    `;
    svg.appendChild(defs);

    const baseGroup = svgEl('g', { id: 'map-base-layer' });
    const cycleLayer = svgEl('g', { id: 'map-cycle-layer', 'pointer-events': 'none' });
    const overlayGroup = svgEl('g', { id: 'map-path-layer', 'pointer-events': 'none' });
    svg.appendChild(baseGroup);
    svg.appendChild(cycleLayer);
    svg.appendChild(overlayGroup);

    const cache = {
        svg,
        model: state.model,
        width,
        height,
        weightMode: state.weightMode,
        zoomLevel: state.zoomScope.level,
        zoomId: state.zoomScope.id,
        callbacks,
        cycleLayer,
        assemblies: [],
        tiles: [],
        tileById: new Map()
    };
    layoutCache = cache;

    const scopedAssemblies = getScopedHierarchy(state);
    const pad = 5;
    const box = { x: pad, y: pad, w: width - pad * 2, h: height - pad * 2 };

    const asmNodes = scopedAssemblies.map(asm => {
        const types = asm.namespaces.flatMap(ns => ns.types);
        const weight = computeContainerWeight(types, state);
        return { data: { asm, types }, value: weight };
    });

    for (const ar of squarify(asmNodes, box.x, box.y, box.w, box.h)) {
        const { asm, types } = ar.data;
        const m = 2;
        const x = ar.x + m;
        const y = ar.y + m;
        const w = Math.max(1, ar.w - m * 2);
        const h = Math.max(1, ar.h - m * 2);
        const headerH = h > 34 && w > 40 ? 18 : 0;

        const frame = svgEl('rect', {
            x, y, width: w, height: h, rx: 3,
            fill: '#f1f5f9',
            stroke: '#cbd5e1',
            'stroke-width': 1
        });
        baseGroup.appendChild(frame);

        const asmEntry = { asm, types, frame, hdr: null, label: null, labelMaxChars: 0, stats: null };
        if (headerH > 0) {
            const hdr = svgEl('rect', {
                x, y, width: w, height: headerH, rx: 2,
                fill: '#e2e8f0',
                class: 'map-rect'
            });
            hdr.addEventListener('mouseenter', () => cache.callbacks.onHoverContainer('Assembly', asm.name, asmEntry.stats));
            hdr.addEventListener('mouseleave', () => cache.callbacks.onLeave());
            hdr.addEventListener('click', () => cache.callbacks.onZoom({ level: 'assembly', id: asm.id }));
            baseGroup.appendChild(hdr);
            asmEntry.hdr = hdr;

            const maxChars = Math.floor((w - 10) / (10.5 * 0.58));
            if (maxChars >= 2) {
                const label = svgEl('text', {
                    x: x + 5, y: y + 12.5, fill: '#0f172a', 'font-size': 10.5,
                    'font-weight': '600', class: 'map-label'
                });
                baseGroup.appendChild(label);
                asmEntry.label = label;
                asmEntry.labelMaxChars = maxChars;
            }
        }
        cache.assemblies.push(asmEntry);

        const inner = { x: x + 1, y: y + headerH + 1, w: Math.max(1, w - 2), h: Math.max(1, h - headerH - 2) };
        const nsNodes = asm.namespaces.map(ns => ({
            data: ns,
            value: computeContainerWeight(ns.types, state)
        }));

        for (const nr of squarify(nsNodes, inner.x, inner.y, inner.w, inner.h)) {
            const ns = nr.data;
            const typeNodes = ns.types.map(t => ({
                data: t,
                value: getTypeWeight(t, state.weightMode, state.model.hasLocMetrics)
            }));
            for (const tr of squarify(typeNodes, nr.x + 0.5, nr.y + 0.5, Math.max(1, nr.w - 1), Math.max(1, nr.h - 1))) {
                buildTypeTile(baseGroup, tr.data, tr.x, tr.y, Math.max(0.8, tr.w - 0.8), Math.max(0.8, tr.h - 0.8), state, cache);
            }
        }
    }

    applyTreemapSpotlight(svg, state, cache);
}

function applyTreemapSpotlight(svg, state, cache) {
    for (const entry of cache.assemblies) {
        const stats = computeReachStats(entry.types, state);
        entry.stats = stats;
        entry.frame.setAttribute('stroke', stats.reached > 0 ? '#64748b' : '#cbd5e1');
        if (entry.hdr) {
            entry.hdr.setAttribute('fill', containerTint(stats, state));
        }
        if (entry.label) {
            const lbl = state.spotlight && stats.reached > 0
                ? `${entry.asm.name} (${stats.reached}/${stats.total})`
                : entry.asm.name;
            entry.label.textContent = truncate(lbl, entry.labelMaxChars);
        }
    }

    for (const entry of cache.tiles) {
        const t = entry.type;
        const fill = getTypeFillColor(t, state);
        const isStart = t.id === state.startTypeId;

        entry.tile.setAttribute('fill', fill);
        entry.tile.setAttribute('stroke', isStart ? '#b45309' : '#ffffff');
        entry.tile.setAttribute('stroke-width', isStart ? '1.8' : '0.7');

        if (entry.label) {
            entry.label.setAttribute('fill', isDarkFill(fill) ? '#ffffff' : '#0f172a');
            entry.label.setAttribute('font-weight', isStart ? '600' : '400');
        }
    }

    // Cycle indicator strips only exist for types currently in a cycle (typically a tiny subset).
    cache.cycleLayer.innerHTML = '';
    if (state.spotlight && state.cycleSet.size > 0) {
        for (const id of state.cycleSet) {
            const r = state.mapTypeRects.get(id);
            if (!r || r.w <= 2 || r.h <= 8) continue;
            cache.cycleLayer.appendChild(svgEl('rect', {
                x: r.x + 0.5, y: r.y + 0.5, width: Math.max(1, r.w - 1), height: 3,
                fill: '#dc2626'
            }));
        }
    }

    renderTreemapPathOverlay(svg, state);
}

export function renderTreemapPathOverlay(svg, state) {
    const overlay = svg.querySelector('#map-path-layer');
    if (!overlay) return;
    overlay.innerHTML = '';

    const tileById = layoutCache && layoutCache.svg === svg ? layoutCache.tileById : null;
    const findTile = (id) => tileById
        ? tileById.get(id)
        : svg.querySelector(`.map-rect[data-type-id="${CSS.escape(id)}"]`);

    svg.querySelectorAll('.map-rect.path-node').forEach(r => r.classList.remove('path-node'));
    svg.querySelectorAll('.map-rect.selected').forEach(r => r.classList.remove('selected'));

    if (state.selectedTypeId) {
        const selRect = findTile(state.selectedTypeId);
        if (selRect) selRect.classList.add('selected');
    }

    // Pin-Lock: when a target type is pinned (clicked), keep its path locked calmly on screen
    // instead of jumping as the cursor moves across other tiles. Without a pin, hover previews live.
    const pinnedTarget = state.selectedTypeId && state.selectedTypeId !== state.startTypeId
        ? state.selectedTypeId
        : null;
    const hoveredReached = !pinnedTarget && state.hoveredTypeId &&
        state.spotlight?.primaryDistances?.[state.hoveredTypeId] !== undefined
        ? state.hoveredTypeId
        : null;
    const focusId = pinnedTarget || hoveredReached;
    const path = reconstructShortestPath(state.spotlight, focusId);
    if (!path || path.nodes.length < 2) return;

    for (const nid of path.nodes) {
        const rectNode = findTile(nid);
        if (rectNode) rectNode.classList.add('path-node');
    }

    for (const edge of path.edges) {
        const fromRect = state.mapTypeRects.get(edge.fromId);
        const toRect = state.mapTypeRects.get(edge.toId);
        if (!fromRect || !toRect) continue;

        // Draw arrow in the active dependency/flow direction:
        // Outgoing: Start -> ... -> Target (fromId -> toId)
        // Incoming: Consumer -> ... -> Start (toId -> fromId, pointing toward Start!)
        const isIncoming = edge.direction === 'incoming';
        const p0 = isIncoming ? toRect : fromRect;
        const p2 = isIncoming ? fromRect : toRect;

        const dx = p2.cx - p0.cx;
        const dy = p2.cy - p0.cy;
        const dist = Math.hypot(dx, dy);
        if (dist < 4) continue;

        // Bow perpendicularly to the chord so horizontal paths arch gently upward and
        // vertical paths bow cleanly to the side and dock directly from below/above without overshooting.
        let nx = -dy / dist;
        let ny = dx / dist;
        if (Math.abs(dx) >= Math.abs(dy)) {
            if (ny > 0) { nx = -nx; ny = -ny; }
        } else if (nx < 0) {
            nx = -nx; ny = -ny;
        }
        const bow = Math.min(46, Math.max(12, dist * 0.18));
        const mx = Math.max(10, (p0.cx + p2.cx) / 2 + nx * bow);
        const my = Math.max(10, (p0.cy + p2.cy) / 2 + ny * bow);

        // Trim start and end along exact quadratic Bezier tangents so the arrowhead sits
        // completely outside the numbered step circle (radius 8.5 + border) and is never covered.
        const sdx = mx - p0.cx;
        const sdy = my - p0.cy;
        const sLen = Math.hypot(sdx, sdy) || 1;
        const trimStart = Math.min(10, sLen * 0.35);
        const sx = p0.cx + (sdx / sLen) * trimStart;
        const sy = p0.cy + (sdy / sLen) * trimStart;

        const edx = p2.cx - mx;
        const edy = p2.cy - my;
        const eLen = Math.hypot(edx, edy) || 1;
        const trimEnd = Math.min(13.5, eLen * 0.45);
        const ex = p2.cx - (edx / eLen) * trimEnd;
        const ey = p2.cy - (edy / eLen) * trimEnd;

        const d = `M ${sx} ${sy} Q ${mx} ${my} ${ex} ${ey}`;
        const stroke = edge.isInvertedFlow ? '#7c3aed' : (isIncoming ? '#047857' : '#ea580c');
        const marker = edge.isInvertedFlow
            ? 'url(#path-arrow-inverted-flow)'
            : (isIncoming ? 'url(#path-arrow-incoming)' : 'url(#path-arrow-normal)');

        overlay.appendChild(svgEl('path', {
            d, fill: 'none', stroke: 'rgba(255,255,255,0.92)', 'stroke-width': 5, 'stroke-linecap': 'round'
        }));
        overlay.appendChild(svgEl('path', {
            d, fill: 'none',
            stroke,
            'stroke-width': 2.4,
            'stroke-dasharray': edge.isInvertedFlow ? '5,3' : '',
            'stroke-linecap': 'round',
            'marker-end': marker
        }));
    }

    path.nodes.forEach((nid, idx) => {
        const r = state.mapTypeRects.get(nid);
        if (!r) return;
        const fill = idx === 0 ? '#f59e0b' : (idx === path.nodes.length - 1 ? '#ea580c' : '#0f172a');
        overlay.appendChild(svgEl('circle', {
            cx: r.cx, cy: r.cy, r: 8.5, fill, stroke: '#ffffff', 'stroke-width': 2
        }));
        const lbl = svgEl('text', {
            x: r.cx, y: r.cy + 3.2, 'text-anchor': 'middle',
            fill: '#ffffff', 'font-size': 9.5, 'font-weight': '700'
        });
        lbl.textContent = String(idx);
        overlay.appendChild(lbl);
    });
}

function buildTypeTile(group, t, x, y, w, h, state, cache) {
    const tile = svgEl('rect', {
        x, y, width: w, height: h,
        rx: w > 6 && h > 6 ? 1.5 : 0,
        fill: '#e2e8f0',
        stroke: '#ffffff',
        'stroke-width': 0.7,
        class: 'map-rect',
        'data-type-id': t.id
    });

    tile.addEventListener('mouseenter', () => cache.callbacks.onHoverType(t.id));
    tile.addEventListener('mouseleave', () => cache.callbacks.onLeave());
    tile.addEventListener('click', (ev) => {
        ev.stopPropagation();
        cache.callbacks.onClickType(t.id);
    });
    tile.addEventListener('dblclick', (ev) => {
        ev.stopPropagation();
        cache.callbacks.onDblClickType(t.id);
    });
    tile.addEventListener('contextmenu', (ev) => cache.callbacks.onContextMenu(ev, t.id));
    group.appendChild(tile);

    state.mapTypeRects.set(t.id, { x, y, w, h, cx: x + w / 2, cy: y + h / 2 });

    let label = null;
    if (w >= 34 && h >= 15) {
        label = appendFittedLabel(group, t.name, x + 4, y + 13, w - 8, '#0f172a', 10.5, false);
    }

    cache.tiles.push({ type: t, tile, label });
    cache.tileById.set(t.id, tile);
}

function getTypeFillColor(t, state) {
    const sp = state.spotlight;
    if (!sp) return state.assemblyColor.get(t.assemblyId) || '#e2e8f0';
    if (t.id === sp.startTypeId) return '#f59e0b';
    if (state.mutedIds.has(t.id)) return '#f1f5f9';
    if (state.foldUtilities && t.isUtility) return 'url(#util-hatch)';

    const d = sp.primaryDistances[t.id];
    if (d === undefined) return '#e5e7eb';
    const palette = state.direction === 'incoming' ? IN_COLORS : OUT_COLORS;
    return palette[Math.min(d, palette.length - 1)];
}

function getScopedHierarchy(state) {
    if (state.zoomScope.level === 'assembly') {
        const asm = state.assemblies.find(a => a.id === state.zoomScope.id);
        return asm ? [asm] : state.assemblies;
    }
    return state.assemblies;
}

function computeContainerWeight(types, state) {
    let weight = 0;
    for (const t of types) {
        weight += getTypeWeight(t, state.weightMode, state.model.hasLocMetrics);
    }
    return Math.max(weight, 1);
}

function computeReachStats(types, state) {
    let reached = 0;
    let minHop = Infinity;
    const dist = state.spotlight ? state.spotlight.primaryDistances : null;

    if (dist) {
        for (const t of types) {
            const d = dist[t.id];
            if (d !== undefined) {
                reached++;
                if (d < minHop) minHop = d;
            }
        }
    }
    return { total: types.length, reached, minHop };
}

function containerTint(stats, state) {
    if (!state.spotlight) return '#e2e8f0';
    if (stats.reached === 0) return '#eef2f6';
    if (stats.minHop === 0) return '#fef3c7';
    return state.direction === 'incoming' ? '#d1fae5' : '#dbeafe';
}

function appendFittedLabel(group, text, x, y, maxW, color, fontSize, bold) {
    const maxChars = Math.floor(maxW / (fontSize * 0.58));
    if (maxChars < 2) return null;
    const txt = svgEl('text', {
        x, y, fill: color, 'font-size': fontSize,
        'font-weight': bold ? '600' : '400', class: 'map-label'
    });
    txt.textContent = truncate(text, maxChars);
    group.appendChild(txt);
    return txt;
}

// Squarified Treemap (Bruls-Huizing-van Wijk)
function squarify(items, x, y, w, h) {
    const results = [];
    if (items.length === 0 || w <= 0 || h <= 0) return results;
    const total = items.reduce((s, it) => s + it.value, 0);
    if (total <= 0) return results;

    const scaled = [...items]
        .sort((a, b) => b.value - a.value)
        .map(it => ({ ...it, area: (it.value * w * h) / total }));

    let rx = x, ry = y, rw = w, rh = h;
    let idx = 0;

    while (idx < scaled.length) {
        const side = Math.min(rw, rh);
        if (side <= 0) break;

        const row = [scaled[idx++]];
        let rowSum = row[0].area;
        let best = worstAspect(row, rowSum, side);

        while (idx < scaled.length) {
            const next = scaled[idx];
            const cand = worstAspect([...row, next], rowSum + next.area, side);
            if (cand <= best) {
                row.push(next);
                rowSum += next.area;
                best = cand;
                idx++;
            } else {
                break;
            }
        }

        if (rw >= rh) {
            const stripW = Math.min(rw, rowSum / rh);
            let cy = ry;
            for (const item of row) {
                const ih = stripW > 0 ? item.area / stripW : 0;
                results.push({ data: item.data, x: rx, y: cy, w: stripW, h: ih });
                cy += ih;
            }
            rx += stripW;
            rw = Math.max(0, rw - stripW);
        } else {
            const stripH = Math.min(rh, rowSum / rw);
            let cx = rx;
            for (const item of row) {
                const iw = stripH > 0 ? item.area / stripH : 0;
                results.push({ data: item.data, x: cx, y: ry, w: iw, h: stripH });
                cx += iw;
            }
            ry += stripH;
            rh = Math.max(0, rh - stripH);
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
