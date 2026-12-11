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

    const focusId = state.hoveredTypeId || state.selectedTypeId;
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

        const dist = Math.hypot(toRect.cx - fromRect.cx, toRect.cy - fromRect.cy);
        const lift = Math.min(72, Math.max(20, dist * 0.26));
        const mx = (fromRect.cx + toRect.cx) / 2;
        const my = Math.max(8, Math.min(fromRect.cy, toRect.cy) - lift);
        const d = `M ${fromRect.cx} ${fromRect.cy} Q ${mx} ${my} ${toRect.cx} ${toRect.cy}`;

        overlay.appendChild(svgEl('path', {
            d, fill: 'none', stroke: 'rgba(255,255,255,0.9)', 'stroke-width': 4.6, 'stroke-linecap': 'round'
        }));
        overlay.appendChild(svgEl('path', {
            d, fill: 'none',
            stroke: edge.isBridge ? '#7c3aed' : '#ea580c',
            'stroke-width': 2.3,
            'stroke-dasharray': edge.isBridge ? '5,3' : '',
            'stroke-linecap': 'round',
            'marker-end': edge.isBridge ? 'url(#path-arrow-bridge)' : 'url(#path-arrow-normal)'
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

    if (w >= 42 && h >= 16) {
        const textColor = isDarkFill(fill) ? '#ffffff' : '#0f172a';
        const iconUri = state.icons[t.elementType];
        let textX = x + 4;
        if (iconUri && w >= 58 && h >= 18) {
            group.appendChild(svgEl('image', {
                href: iconUri, x: x + 3, y: y + 3, width: 12, height: 12, 'pointer-events': 'none'
            }));
            textX = x + 17;
        }
        appendFittedLabel(group, t.name, textX, y + 13, w - (textX - x) - 4, textColor, 10.5, t.id === state.startTypeId);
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
            const stripW = rowSum / rh;
            let cy = ry;
            for (const item of row) {
                const ih = stripW > 0 ? item.area / stripW : 0;
                results.push({ data: item.data, x: rx, y: cy, w: stripW, h: ih });
                cy += ih;
            }
            rx += stripW;
            rw -= stripW;
        } else {
            const stripH = rowSum / rw;
            let cx = rx;
            for (const item of row) {
                const iw = stripH > 0 ? item.area / stripH : 0;
                results.push({ data: item.data, x: cx, y: ry, w: iw, h: stripH });
                cx += iw;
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
