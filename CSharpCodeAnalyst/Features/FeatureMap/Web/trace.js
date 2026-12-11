import { svgEl, escapeHtml, truncate, iconImgHtml, formatKindsBadge, formatString } from './utils.js';

/**
 * Renders Expanding Trace Columns (Miller-Columns) using neighbor lists computed in C#.
 */
export function renderTraceView(columnsContainer, connectorsSvg, scrollContainer, state, callbacks) {
    // Preserve vertical scroll per column and horizontal scroll so clicking a row far down
    // never jumps back to the top.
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

    // Restore each existing column's scrollTop before drawing connectors.
    const newBodies = [...columnsContainer.querySelectorAll('.trace-col-body')];
    newBodies.forEach((body, idx) => {
        if (idx < prevColScrollTops.length) {
            body.scrollTop = prevColScrollTops[idx];
        }
    });
    scrollContainer.scrollLeft = prevScrollLeft;

    // If a brand-new column opened to the right, gently bring it into view horizontally.
    if (newBodies.length > prevColCount) {
        const maxScroll = Math.max(0, scrollContainer.scrollWidth - scrollContainer.clientWidth);
        if (maxScroll > scrollContainer.scrollLeft) {
            scrollContainer.scrollLeft = maxScroll;
        }
    }

    requestAnimationFrame(() => drawTraceConnectors(columnsContainer, connectorsSvg, scrollContainer));
}

export function drawTraceConnectors(columnsContainer, connectorsSvg, scrollContainer) {
    const cols = [...columnsContainer.querySelectorAll('.trace-col')];
    if (cols.length < 2) {
        connectorsSvg.innerHTML = '';
        return;
    }

    connectorsSvg.setAttribute('width', columnsContainer.scrollWidth);
    connectorsSvg.setAttribute('height', scrollContainer.clientHeight);
    connectorsSvg.innerHTML = '';

    const scrollRect = scrollContainer.getBoundingClientRect();
    const scrollLeft = scrollContainer.scrollLeft;

    for (let i = 0; i < cols.length - 1; i++) {
        const selectedRows = [...cols[i].querySelectorAll('.trace-row.selected')];
        const rightRows = [...cols[i + 1].querySelectorAll('.trace-row')];
        if (selectedRows.length === 0 || rightRows.length === 0) continue;

        const rightSelected = [...cols[i + 1].querySelectorAll('.trace-row.selected')];
        const targets = rightSelected.length > 0 ? rightSelected : rightRows.slice(0, 14);

        for (const srcRow of selectedRows) {
            const sr = srcRow.getBoundingClientRect();
            const x1 = sr.right - scrollRect.left + scrollLeft;
            const y1 = sr.top + sr.height / 2 - scrollRect.top;

            for (const dstRow of targets) {
                const dr = dstRow.getBoundingClientRect();
                if (dr.bottom < scrollRect.top || dr.top > scrollRect.bottom) continue;
                const x2 = dr.left - scrollRect.left + scrollLeft;
                const y2 = dr.top + dr.height / 2 - scrollRect.top;
                const cx = (x1 + x2) / 2;

                const isBridge = dstRow.classList.contains('is-bridge');
                const isSel = dstRow.classList.contains('selected');

                connectorsSvg.appendChild(svgEl('path', {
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

function buildStartColumn(t, state, callbacks) {
    const col = document.createElement('div');
    col.className = 'trace-col';
    col.innerHTML = `<div class="trace-col-header"><span>★ Start (Hop 0)</span><span>1</span></div><div class="trace-col-body"></div>`;
    col.querySelector('.trace-col-body').appendChild(
        createTraceRow(0, { typeId: t.id, kinds: [], weight: 0, isBridge: false, isCycle: false }, true, state, callbacks)
    );
    return col;
}

function buildNeighborColumn(colIdx, parentIds, colState, state, callbacks) {
    const { bridges, normal, utilities } = colState.neighbors;
    const col = document.createElement('div');
    col.className = 'trace-col';

    const parentLabel = parentIds.length === 1
        ? (state.typesById.get(parentIds[0])?.name || '')
        : `${parentIds.length} types`;
    const visibleCount = bridges.length + normal.length;

    col.innerHTML = `
        <div class="trace-col-header">
            <span title="Hop ${colIdx} from ${escapeHtml(parentLabel)}">Hop ${colIdx} · ${escapeHtml(truncate(parentLabel, 18))}</span>
            <span>${visibleCount}</span>
        </div>
        <div class="trace-col-body"></div>
    `;
    const body = col.querySelector('.trace-col-body');

    if (bridges.length === 0 && normal.length === 0 && utilities.length === 0) {
        const empty = document.createElement('div');
        empty.className = 'empty-state';
        empty.style.fontSize = '11.5px';
        empty.textContent = state.strings.noFurtherNeighbors || 'No further dependencies (leaf).';
        body.appendChild(empty);
        return col;
    }

    if (bridges.length > 0) {
        const hdr = document.createElement('div');
        hdr.className = 'trace-group-label bridge-group';
        hdr.textContent = state.strings.implementationsGroup || '⇢ Implementations';
        body.appendChild(hdr);

        for (const item of bridges) {
            body.appendChild(createTraceRow(colIdx, item, colState.selectedIds.includes(item.typeId), state, callbacks));
        }
    }

    // Group normal neighbors by assembly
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
        const lbl = formatString(state.strings.sharedUtilitiesToggle || '{0} shared utilities', utilities.length);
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
        (item.isBridge ? ' is-bridge' : '');

    const kindText = formatKindsBadge(item.kinds, item.isBridge);
    const relTag = item.isBridge
        ? `<span class="rel-tag bridge">${escapeHtml(kindText)}</span>`
        : (kindText ? `<span class="rel-tag" title="${escapeHtml((item.kinds || []).join(', '))}">${escapeHtml(kindText)}${item.weight > 1 ? ' ×' + item.weight : ''}</span>` : '');
    const cycTag = item.isCycle ? '<span class="rel-tag cycle" title="Already visited earlier in trail (cycle)">⟳</span>' : '';

    row.innerHTML = `
        ${iconImgHtml(state.icons, t.elementType)}
        <div class="trace-row-main">
            <div class="trace-row-name">${escapeHtml(t.name)}</div>
            <div class="trace-row-sub">${escapeHtml(t.namespaceName)}</div>
        </div>
        <div class="trace-row-meta">${cycTag}${relTag}</div>
    `;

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
