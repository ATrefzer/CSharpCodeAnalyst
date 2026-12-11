export const SVG_NS = 'http://www.w3.org/2000/svg';

export const OUT_COLORS = ['#f59e0b', '#1d4ed8', '#3b82f6', '#60a5fa', '#93c5fd', '#bfdbfe'];
export const IN_COLORS = ['#f59e0b', '#047857', '#10b981', '#34d399', '#6ee7b7', '#a7f3d0'];
export const NEUTRAL_PALETTE = [
    '#dbeafe', '#e0e7ff', '#ede9fe', '#fce7f3', '#ffedd5',
    '#fef3c7', '#dcfce7', '#d1fae5', '#ccfbf1', '#e0f2fe'
];

export function svgEl(tag, attrs = {}) {
    const node = document.createElementNS(SVG_NS, tag);
    for (const [k, v] of Object.entries(attrs)) {
        if (v !== '' && v !== null && v !== undefined) {
            node.setAttribute(k, String(v));
        }
    }
    return node;
}

export function escapeHtml(str) {
    return String(str || '')
        .replace(/&/g, '&amp;')
        .replace(/</g, '&lt;')
        .replace(/>/g, '&gt;')
        .replace(/"/g, '&quot;');
}

export function truncate(str, max) {
    if (!str || str.length <= max) return str || '';
    return str.slice(0, Math.max(1, max - 1)) + '…';
}

export function formatString(template, ...args) {
    return String(template || '').replace(/\{(\d+)\}/g, (_, i) => args[Number(i)] ?? '');
}

export function iconImgHtml(icons, elementType, cls = 'elem-icon') {
    const src = icons[elementType] || icons.Other || '';
    return src ? `<img class="${cls}" src="${src}" alt="" />` : '';
}

export function formatKindsBadge(kinds, isBridge) {
    if (isBridge) return 'impl';
    if (!kinds || kinds.length === 0) return '';
    return kinds.length === 1 ? kinds[0] : `${kinds[0]} +${kinds.length - 1}`;
}

export function isDarkFill(color) {
    return color === '#1d4ed8' || color === '#3b82f6' || color === '#047857' ||
        color === '#10b981' || color === '#dc2626' || color === '#ef4444';
}

export function getTypeWeight(t, weightMode, hasLocMetrics) {
    if (weightMode === 'equal') return 1;
    if (weightMode === 'loc' && hasLocMetrics) return Math.max(t.linesOfCode || 0, 5);
    return Math.max(t.memberCount || 0, 1);
}

export function reconstructShortestPath(spotlight, targetId) {
    if (!spotlight || !targetId) return null;
    if (spotlight.primaryDistances[targetId] === undefined) return null;
    if (targetId === spotlight.startTypeId) {
        return { nodes: [targetId], edges: [], dir: spotlight.direction };
    }

    const parentSteps = spotlight.parentSteps || {};
    const nodes = [targetId];
    const edges = [];
    const guard = new Set([targetId]);
    let cur = targetId;

    while (cur !== spotlight.startTypeId) {
        const step = parentSteps[cur];
        if (!step || guard.has(step.fromId)) break;
        edges.push(step);
        cur = step.fromId;
        guard.add(cur);
        nodes.push(cur);
    }

    nodes.reverse();
    edges.reverse();
    const dir = edges.length > 0 ? edges[0].direction : spotlight.direction;
    return { nodes, edges, dir };
}
