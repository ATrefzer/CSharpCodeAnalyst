import { svgEl, escapeHtml, truncate, iconImgHtml, formatKindsBadge, uiText, uiCount } from './utils.js';

/**
 * Renders Expanding Trace Columns (Miller-Columns) using neighbor lists computed in C#,
 * with accurate directional connector arrows and clickable edges/badges that populate
 * the right Info Panel just like Subway.
 */
export function renderTraceView(columnsContainer, connectorsSvg, scrollContainer, state, callbacks) {
    const prevColScrollTops = [...columnsContainer.querySelectorAll('.trace-col-body')].map(b => b.scrollTop);
    const prevScrollLeft = scrollContainer.scrollLeft;
    const prevColCount = prevColScrollTops.length;

    columnsContainer.innerHTML = '';

    if (!state.startTypeId || !state.typesById.has(state.startTypeId)) {
        connectorsSvg.innerHTML = '';
        return;
    }

    const startType = state.typesById.get(state.startTypeId);
    columnsContainer.appendChild(buildStartColumn(startType, state, callbacks));

    for (let colIdx = 1; colIdx < state.traceColumns.length; colIdx++) {
        const col = state.traceColumns[colIdx];
        const prevSelected = state.traceColumns[colIdx - 1]?.selectedIds || [];
        if (!col.neighbors) continue;
        columnsContainer.appendChild(buildNeighborColumn(colIdx, prevSelected, col, state, callbacks));
    }

    const newBodies = [...columnsContainer.querySelectorAll('.trace-col-body')];
    newBodies.forEach((body, idx) => {
        if (idx < prevColScrollTops.length) {
            body.scrollTop = prevColScrollTops[idx];
        }
    });
    scrollContainer.scrollLeft = prevScrollLeft;

    if (newBodies.length > prevColCount) {
        const maxScroll = Math.max(0, scrollContainer.scrollWidth - scrollContainer.clientWidth);
        if (maxScroll > scrollContainer.scrollLeft) {
            scrollContainer.scrollLeft = maxScroll;
        }
    }

    requestAnimationFrame(() => drawTraceConnectors(columnsContainer, connectorsSvg, scrollContainer, state, callbacks));
}

export function drawTraceConnectors(columnsContainer, connectorsSvg, scrollContainer, state, callbacks) {
    const cols = [...columnsContainer.querySelectorAll('.trace-col')];
    if (cols.length < 2) {
        connectorsSvg.innerHTML = '';
        return;
    }

    connectorsSvg.setAttribute('width', columnsContainer.scrollWidth);
    connectorsSvg.setAttribute('height', scrollContainer.clientHeight);
    connectorsSvg.innerHTML = '';

    const defs = svgEl('defs');
    defs.innerHTML = `
        <marker id="tr-arrow" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7.5" markerHeight="7.5" markerUnits="userSpaceOnUse" orient="auto-start-reverse">
            <path d="M 0 1.5 L 9 5 L 0 8.5 z" fill="#94a3b8" />
        </marker>
        <marker id="tr-arrow-sel" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="8" markerHeight="8" markerUnits="userSpaceOnUse" orient="auto-start-reverse">
            <path d="M 0 1.5 L 9 5 L 0 8.5 z" fill="#2563eb" />
        </marker>
        <marker id="tr-arrow-inverted-flow" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="8" markerHeight="8" markerUnits="userSpaceOnUse" orient="auto-start-reverse">
            <path d="M 0 1.5 L 9 5 L 0 8.5 z" fill="#7c3aed" />
        </marker>
        <marker id="tr-arrow-active" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="8" markerHeight="8" markerUnits="userSpaceOnUse" orient="auto-start-reverse">
            <path d="M 0 1.5 L 9 5 L 0 8.5 z" fill="#ea580c" />
        </marker>
    `;
    connectorsSvg.appendChild(defs);

    const isIncoming = state?.direction === 'incoming';
    const scrollRect = scrollContainer.getBoundingClientRect();
    const scrollLeft = scrollContainer.scrollLeft;

    for (let i = 0; i < cols.length - 1; i++) {
        const selectedRows = [...cols[i].querySelectorAll('.trace-row.selected')];
        const rightRows = [...cols[i + 1].querySelectorAll('.trace-row')];
        if (selectedRows.length === 0 || rightRows.length === 0) continue;

        const rightSelected = [...cols[i + 1].querySelectorAll('.trace-row.selected')];
        const targets = rightSelected.length > 0 ? rightSelected : rightRows.slice(0, 18);

        for (const srcRow of selectedRows) {
            const srcId = srcRow.dataset.typeId;
            const sr = srcRow.getBoundingClientRect();
            if (sr.bottom < scrollRect.top || sr.top > scrollRect.bottom) continue;
            const x1 = sr.right - scrollRect.left + scrollLeft;
            const y1 = sr.top + sr.height / 2 - scrollRect.top;

            for (const dstRow of targets) {
                const dstId = dstRow.dataset.typeId;
                const item = dstRow._traceItem;
                // Only draw connectors for genuine (srcId, dstId) pairs, each with its own kinds and weight.
                const link = item?.links?.find(l => l.fromId === srcId);
                if (!link) continue;

                const dr = dstRow.getBoundingClientRect();
                if (dr.bottom < scrollRect.top || dr.top > scrollRect.bottom) continue;
                const x2 = dr.left - scrollRect.left + scrollLeft;
                const y2 = dr.top + dr.height / 2 - scrollRect.top;

                const stub = Math.min(6, Math.max(2, (x2 - x1) * 0.18));
                const sx = x1 + stub;
                const ex = x2 - stub;
                const cx = (sx + ex) / 2;
                const d = `M ${x1} ${y1} L ${sx} ${y1} C ${cx} ${y1}, ${cx} ${y2}, ${ex} ${y2} L ${x2} ${y2}`;

                const isInvertedFlow = Boolean(item.isInvertedFlow);
                const isSel = dstRow.classList.contains('selected');

                const edgeObj = toEdge(srcId, dstId, link, isInvertedFlow, isIncoming);
                const edgeKey = edgeKeyOf(edgeObj);
                const isSelectedEdge = Boolean(state?.selectedEdgeKeys?.has(edgeKey));

                const stroke = isSelectedEdge
                    ? '#ea580c'
                    : (isInvertedFlow ? '#7c3aed' : (isSel ? '#2563eb' : '#94a3b8'));
                const marker = isSelectedEdge
                    ? 'url(#tr-arrow-active)'
                    : (isInvertedFlow ? 'url(#tr-arrow-inverted-flow)' : (isSel ? 'url(#tr-arrow-sel)' : 'url(#tr-arrow)'));

                const attrs = {
                    d,
                    fill: 'none',
                    stroke,
                    'stroke-width': isSelectedEdge ? 2.8 : (isSel ? 2.1 : 1.35),
                    'stroke-dasharray': isInvertedFlow ? '4,3' : '',
                    opacity: isSelectedEdge || isSel ? 0.95 : 0.72,
                    class: 'trace-edge' + (isSelectedEdge ? ' selected-edge' : '')
                };
                if (isIncoming) {
                    attrs['marker-start'] = marker;
                } else {
                    attrs['marker-end'] = marker;
                }

                const visiblePath = svgEl('path', attrs);
                const hitPath = svgEl('path', { d, class: 'trace-edge-hit' });

                if (callbacks) {
                    hitPath.addEventListener('mouseenter', () => {
                        visiblePath.setAttribute('stroke-width', '2.8');
                        visiblePath.setAttribute('opacity', '1');
                        callbacks.onHoverEdge?.(edgeObj);
                    });
                    hitPath.addEventListener('mouseleave', () => {
                        visiblePath.setAttribute('stroke-width', isSelectedEdge ? '2.8' : (isSel ? '2.1' : '1.35'));
                        visiblePath.setAttribute('opacity', isSelectedEdge || isSel ? '0.95' : '0.72');
                        callbacks.onLeave?.();
                    });
                    hitPath.addEventListener('click', (ev) => {
                        ev.stopPropagation();
                        callbacks.onClickEdge?.(edgeObj, [edgeKey]);
                    });
                }

                connectorsSvg.appendChild(visiblePath);
                connectorsSvg.appendChild(hitPath);
            }
        }
    }
}

/**
 * The type-level edge between a selected row (srcId) and a row of the next column (dstId), in real
 * dependency direction: in Incoming mode the next column holds the consumers.
 */
function toEdge(srcId, dstId, link, isInvertedFlow, isIncoming) {
    return {
        dependencySourceId: isIncoming ? dstId : srcId,
        dependencyTargetId: isIncoming ? srcId : dstId,
        isInvertedFlow,
        kinds: link.kinds || [],
        weight: link.weight || 1
    };
}

function edgeKeyOf(edge) {
    return `${edge.dependencySourceId}->${edge.dependencyTargetId}:${edge.isInvertedFlow}`;
}

function buildStartColumn(t, state, callbacks) {
    const col = document.createElement('div');
    col.className = 'trace-col';
    col.innerHTML = `<div class="trace-col-header"><span>${escapeHtml(uiText('Hop', 0))}</span><span>1</span></div><div class="trace-col-body"></div>`;
    col.querySelector('.trace-col-body').appendChild(
        createTraceRow(0, { typeId: t.id, links: [], kinds: [], weight: 0, isInvertedFlow: false, isCycle: false }, true, state, callbacks)
    );
    return col;
}

function buildNeighborColumn(colIdx, parentIds, colState, state, callbacks) {
    const { invertedFlow, normal, utilities } = colState.neighbors;
    const col = document.createElement('div');
    col.className = 'trace-col';

    const parentLabel = parentIds.length === 1
        ? (state.typesById.get(parentIds[0])?.name || '')
        : uiCount('Types', parentIds.length);
    const visibleCount = invertedFlow.length + normal.length;

    col.innerHTML = `
        <div class="trace-col-header">
            <span title="${escapeHtml(uiText('TraceColumnTooltip', colIdx, parentLabel))}">${escapeHtml(uiText('TraceColumnHeader', colIdx, truncate(parentLabel, 18)))}</span>
            <span>${visibleCount}</span>
        </div>
        <div class="trace-col-body"></div>
    `;
    const body = col.querySelector('.trace-col-body');

    if (invertedFlow.length === 0 && normal.length === 0 && utilities.length === 0) {
        const empty = document.createElement('div');
        empty.className = 'empty-state';
        empty.style.fontSize = '11.5px';
        empty.textContent = uiText('NoFurtherNeighbors');
        body.appendChild(empty);
        return col;
    }

    if (invertedFlow.length > 0) {
        const hdr = document.createElement('div');
        hdr.className = 'trace-group-label inverted-flow-group';
        hdr.textContent = uiText(state.direction === 'incoming' ? 'InterfacesGroup' : 'ImplementationsGroup');
        body.appendChild(hdr);

        for (const item of invertedFlow) {
            body.appendChild(createTraceRow(colIdx, item, colState.selectedIds.includes(item.typeId), state, callbacks));
        }
    }

    const byAsm = new Map();
    for (const item of normal) {
        const t = state.typesById.get(item.typeId);
        if (!t) continue;
        if (!byAsm.has(t.assemblyName)) byAsm.set(t.assemblyName, []);
        byAsm.get(t.assemblyName).push(item);
    }

    for (const asmName of [...byAsm.keys()].sort((a, b) => a.localeCompare(b))) {
        const hdr = document.createElement('div');
        hdr.className = 'trace-group-label';
        hdr.textContent = asmName;
        body.appendChild(hdr);

        for (const item of byAsm.get(asmName)) {
            body.appendChild(createTraceRow(colIdx, item, colState.selectedIds.includes(item.typeId), state, callbacks));
        }
    }

    if (utilities.length > 0) {
        const btn = document.createElement('button');
        btn.className = 'trace-util-toggle';
        const lbl = uiText('SharedUtilitiesToggle', utilities.length);
        btn.innerHTML = `<span>&#8862; ${escapeHtml(lbl)}</span><span>${colState.expandedUtilities ? '▲' : '▼'}</span>`;
        btn.addEventListener('click', () => callbacks.onToggleUtilities(colIdx));
        body.appendChild(btn);

        if (colState.expandedUtilities) {
            for (const item of utilities) {
                body.appendChild(createTraceRow(colIdx, item, colState.selectedIds.includes(item.typeId), state, callbacks));
            }
        }
    }

    body.addEventListener('scroll', () => callbacks.onRedrawConnectors());
    return col;
}

function createTraceRow(colIdx, item, isSelected, state, callbacks) {
    const t = state.typesById.get(item.typeId);
    const row = document.createElement('div');
    row.className = 'trace-row' +
        (isSelected ? ' selected' : '') +
        (item.isInvertedFlow ? ' is-inverted-flow' : '');
    row.dataset.typeId = t.id;
    row._traceItem = item;

    const kindText = formatKindsBadge(item.kinds, item.isInvertedFlow);
    const relTitle = item.isInvertedFlow
        ? uiText('TraceInvertedFlowBadgeTooltip')
        : uiText('TraceBadgeTooltip', (item.kinds || []).join(', '), item.weight);
    const relTag = item.isInvertedFlow
        ? `<span class="rel-tag inverted-flow clickable" title="${escapeHtml(relTitle)}">${escapeHtml(kindText)}</span>`
        : (kindText ? `<span class="rel-tag clickable" title="${escapeHtml(relTitle)}">${escapeHtml(kindText)}${item.weight > 1 ? ' ×' + item.weight : ''}</span>` : '');
    const cycTag = item.isCycle ? `<span class="rel-tag cycle" title="${escapeHtml(uiText('TraceCycleTooltip'))}">⟳</span>` : '';

    row.innerHTML = `
        ${iconImgHtml(state.icons, t.elementType)}
        <div class="trace-row-main">
            <div class="trace-row-name">${escapeHtml(t.name)}</div>
            <div class="trace-row-sub">${escapeHtml(t.namespaceName)}</div>
        </div>
        <div class="trace-row-meta">${cycTag}${relTag}</div>
    `;

    // Clicking the relationship badge inspects the bundled relationships in the right Info Panel.
    // The badge sums up every edge into this row, so all of them (one per selected source) are sent.
    const badgeEl = row.querySelector('.rel-tag.clickable');
    if (badgeEl && colIdx > 0 && item.links && item.links.length > 0) {
        badgeEl.addEventListener('click', (ev) => {
            ev.stopPropagation();
            const isIncoming = state.direction === 'incoming';
            const isInvertedFlow = Boolean(item.isInvertedFlow);
            const parts = item.links.map(link => toEdge(link.fromId, t.id, link, isInvertedFlow, isIncoming));
            const edge = parts.length === 1
                ? parts[0]
                : { ...parts[0], kinds: item.kinds || [], weight: item.weight || 1, parts };
            callbacks.onClickEdge?.(edge, parts.map(edgeKeyOf));
        });
    }

    row.addEventListener('mouseenter', () => callbacks.onHoverType(t.id));
    row.addEventListener('mouseleave', () => callbacks.onLeave());
    row.addEventListener('click', (ev) => {
        ev.stopPropagation();
        callbacks.onSelectRow(colIdx, t.id, ev.ctrlKey || ev.metaKey);
    });
    row.addEventListener('dblclick', (ev) => {
        ev.stopPropagation();
        callbacks.onDblClickType(t.id);
    });
    row.addEventListener('contextmenu', (ev) => callbacks.onContextMenu(ev, t.id));
    return row;
}
