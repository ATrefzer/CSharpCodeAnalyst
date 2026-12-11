import {
    svgEl, truncate, isDarkFill, getTypeWeight,
    OUT_COLORS, IN_COLORS, reconstructShortestPath
} from './utils.js';

/**
 * Renders the Squarified Treemap (Assemblies -> Namespaces -> Types) and the
 * on-demand Shortest-Path SVG overlay.
 */
export function renderTreemapView(svg, stage, state, callbacks) {
    state.mapTypeRects.clear();

    if (!state.model || state.assemblies.length === 0 || state.layout === 'flow') {
        svg.innerHTML = '';
        return;
    }

    const rect = stage.getBoundingClientRect();
    const width = Math.max(200, Math.floor(rect.width));
    const height = Math.max(120, Math.floor(rect.height));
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
        <marker id="path-arrow-bridge" viewBox="0 0 10 10" refX="7.5" refY="5" markerWidth="7" markerHeight="7" orient="auto">
            <path d="M 0 1 L 9 5 L 0 9 L 2.2 5 z" fill="#7c3aed" />
        </marker>
    `;
    svg.appendChild(defs);

    const baseGroup = svgEl('g', { id: 'map-base-layer' });
    const overlayGroup = svgEl('g', { id: 'map-path-layer', 'pointer-events': 'none' });
    svg.appendChild(baseGroup);
    svg.appendChild(overlayGroup);

    const scopedAssemblies = getScopedHierarchy(state);
    const pad = 5;
    const box = { x: pad, y: pad, w: width - pad * 2, h: height - pad * 2 };

    const asmNodes = scopedAssemblies.map(asm => {
        const types = asm.namespaces.flatMap(ns => ns.types);
        const stats = computeContainerStats(types, state);
        return { data: { asm, stats }, value: stats.weight };
    });

    for (const ar of squarify(asmNodes, box.x, box.y, box.w, box.h)) {
        const { asm, stats } = ar.data;
        const m = 2;
        const x = ar.x + m;
        const y = ar.y + m;
        const w = Math.max(1, ar.w - m * 2);
        const h = Math.max(1, ar.h - m * 2);
        const headerH = h > 34 && w > 40 ? 18 : 0;

        baseGroup.appendChild(svgEl('rect', {
            x, y, width: w, height: h, rx: 3,
            fill: '#f1f5f9',
            stroke: stats.reached > 0 ? '#64748b' : '#cbd5e1',
            'stroke-width': 1
        }));

        if (headerH > 0) {
            const hdr = svgEl('rect', {
                x, y, width: w, height: headerH, rx: 2,
                fill: containerTint(stats, state),
                class: 'map-rect'
            });
            hdr.addEventListener('mouseenter', () => callbacks.onHoverContainer('Assembly', asm.name, stats));
            hdr.addEventListener('mouseleave', () => callbacks.onLeave());
            hdr.addEventListener('click', () => callbacks.onZoom({ level: 'assembly', id: asm.id }));
            baseGroup.appendChild(hdr);

            const lbl = state.spotlight && stats.reached > 0
                ? `${asm.name} (${stats.reached}/${stats.total})`
                : asm.name;
            appendFittedLabel(baseGroup, lbl, x + 5, y + 12.5, w - 10, '#0f172a', 10.5, true);
        }

        const inner = { x: x + 1, y: y + headerH + 1, w: Math.max(1, w - 2), h: Math.max(1, h - headerH - 2) };
        const nsNodes = asm.namespaces.map(ns => {
            const nsStats = computeContainerStats(ns.types, state);
            return { data: { ns, stats: nsStats }, value: nsStats.weight };
        });

        for (const nr of squarify(nsNodes, inner.x, inner.y, inner.w, inner.h)) {
            const { ns } = nr.data;
            const typeNodes = ns.types.map(t => ({
                data: t,
                value: getTypeWeight(t, state.weightMode, state.model.hasLocMetrics)
            }));
            for (const tr of squarify(typeNodes, nr.x + 0.5, nr.y + 0.5, Math.max(1, nr.w - 1), Math.max(1, nr.h - 1))) {
                drawTypeTile(baseGroup, tr.data, tr.x, tr.y, Math.max(0.8, tr.w - 0.8), Math.max(0.8, tr.h - 0.8), state, callbacks);
            }
        }
    }

    renderTreemapPathOverlay(svg, state);
}

export function renderTreemapPathOverlay(svg, state) {
    const overlay = svg.querySelector('#map-path-layer');
    if (!overlay) return;
    overlay.innerHTML = '';

    svg.querySelectorAll('.map-rect.path-node').forEach(r => r.classList.remove('path-node'));
    svg.querySelectorAll('.map-rect.selected').forEach(r => r.classList.remove('selected'));

    if (state.selectedTypeId) {
        const selRect = svg.querySelector(`.map-rect[data-type-id="${CSS.escape(state.selectedTypeId)}"]`);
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
        const rectNode = svg.querySelector(`.map-rect[data-type-id="${CSS.escape(nid)}"]`);
        if (rectNode) rectNode.classList.add('path-node');
    }

    for (const edge of path.edges) {
        const fromRect = state.mapTypeRects.get(edge.fromId);
        const toRect = state.mapTypeRects.get(edge.toId);
        if (!fromRect || !toRect) continue;

        // Draw arrow in the real compile-time dependency direction:
        // Outgoing: Start -> ... -> Target (fromId -> toId)
        // Incoming: Consumer -> ... -> Start (toId -> fromId, pointing toward Start!)
        const isIncoming = edge.direction === 'incoming' && !edge.isBridge;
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
        const stroke = edge.isBridge ? '#7c3aed' : (isIncoming ? '#047857' : '#ea580c');
        const marker = edge.isBridge
            ? 'url(#path-arrow-bridge)'
            : (isIncoming ? 'url(#path-arrow-incoming)' : 'url(#path-arrow-normal)');

        overlay.appendChild(svgEl('path', {
            d, fill: 'none', stroke: 'rgba(255,255,255,0.92)', 'stroke-width': 5, 'stroke-linecap': 'round'
        }));
        overlay.appendChild(svgEl('path', {
            d, fill: 'none',
            stroke,
            'stroke-width': 2.4,
            'stroke-dasharray': edge.isBridge ? '5,3' : '',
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

function drawTypeTile(group, t, x, y, w, h, state, callbacks) {
    const fill = getTypeFillColor(t, state);
    const sp = state.spotlight;
    const isSelected = state.selectedTypeId === t.id;
    const isCycle = Boolean(sp && state.cycleSet.has(t.id) && state.direction !== 'both');

    const tile = svgEl('rect', {
        x, y, width: w, height: h,
        rx: w > 6 && h > 6 ? 1.5 : 0,
        fill,
        stroke: isSelected ? '#0f172a' : (t.id === state.startTypeId ? '#b45309' : '#ffffff'),
        'stroke-width': isSelected ? 2 : (t.id === state.startTypeId ? 1.8 : 0.7),
        class: 'map-rect' + (isSelected ? ' selected' : ''),
        'data-type-id': t.id
    });

    tile.addEventListener('mouseenter', () => callbacks.onHoverType(t.id));
    tile.addEventListener('mouseleave', () => callbacks.onLeave());
    tile.addEventListener('click', (ev) => {
        ev.stopPropagation();
        callbacks.onClickType(t.id);
    });
    tile.addEventListener('dblclick', (ev) => {
        ev.stopPropagation();
        callbacks.onDblClickType(t.id);
    });
    tile.addEventListener('contextmenu', (ev) => callbacks.onContextMenu(ev, t.id));
    group.appendChild(tile);

    if (isCycle && w > 2 && h > 8) {
        group.appendChild(svgEl('rect', {
            x: x + 0.5, y: y + 0.5, width: Math.max(1, w - 1), height: 3,
            fill: '#dc2626', 'pointer-events': 'none'
        }));
    }

    state.mapTypeRects.set(t.id, { x, y, w, h, cx: x + w / 2, cy: y + h / 2 });

    if (w >= 34 && h >= 15) {
        const textColor = isDarkFill(fill) ? '#ffffff' : '#0f172a';
        appendFittedLabel(group, t.name, x + 4, y + 13, w - 8, textColor, 10.5, t.id === state.startTypeId);
    }
}

function getTypeFillColor(t, state) {
    const sp = state.spotlight;
    if (!sp) return state.assemblyColor.get(t.assemblyId) || '#e2e8f0';
    if (t.id === sp.startTypeId) return '#f59e0b';
    if (state.mutedIds.has(t.id)) return '#f1f5f9';
    if (state.foldUtilities && t.isUtility) return 'url(#util-hatch)';

    if (state.direction === 'both') {
        if (state.cycleSet.has(t.id)) {
            const d = sp.primaryDistances[t.id] ?? 1;
            return d === 1 ? '#dc2626' : d === 2 ? '#ef4444' : '#f87171';
        }
        if (sp.outgoingDistances[t.id] !== undefined) {
            return OUT_COLORS[Math.min(sp.outgoingDistances[t.id], OUT_COLORS.length - 1)];
        }
        if (sp.incomingDistances[t.id] !== undefined) {
            return IN_COLORS[Math.min(sp.incomingDistances[t.id], IN_COLORS.length - 1)];
        }
        return '#e5e7eb';
    }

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

function computeContainerStats(types, state) {
    let weight = 0;
    let reached = 0;
    let minHop = Infinity;
    const dist = state.spotlight ? state.spotlight.primaryDistances : null;

    for (const t of types) {
        weight += getTypeWeight(t, state.weightMode, state.model.hasLocMetrics);
        if (dist && dist[t.id] !== undefined) {
            reached++;
            if (dist[t.id] < minHop) minHop = dist[t.id];
        }
    }
    return { weight: Math.max(weight, 1), total: types.length, reached, minHop };
}

function containerTint(stats, state) {
    if (!state.spotlight) return '#e2e8f0';
    if (stats.reached === 0) return '#eef2f6';
    if (stats.minHop === 0) return '#fef3c7';
    return state.direction === 'incoming' ? '#d1fae5' : '#dbeafe';
}

function appendFittedLabel(group, text, x, y, maxW, color, fontSize, bold) {
    const maxChars = Math.floor(maxW / (fontSize * 0.58));
    if (maxChars < 2) return;
    const txt = svgEl('text', {
        x, y, fill: color, 'font-size': fontSize,
        'font-weight': bold ? '600' : '400', class: 'map-label'
    });
    txt.textContent = truncate(text, maxChars);
    group.appendChild(txt);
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
