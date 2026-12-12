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

// ==================== UI texts ====================
// All visible texts come from the host (Strings.resx, keys "FeatureMapWeb_<Key>"); none are
// hard-coded in the page. A missing key renders as the key itself so it is easy to spot.
let uiStrings = {};

export function setUiStrings(strings) {
    uiStrings = strings || {};
}

/** Looks up a UI text and fills its {0}, {1}, ... placeholders. */
export function uiText(key, ...args) {
    const template = uiStrings[key];
    return template === undefined ? key : formatString(template, ...args);
}

/** Picks the "<key>One" or "<key>Many" text for a count and passes the count as {0}. */
export function uiCount(key, count, ...args) {
    return uiText(count === 1 ? `${key}One` : `${key}Many`, count, ...args);
}

/** Applies texts to the static markup: data-i18n (text), data-i18n-title, -placeholder and -aria-label. */
export function applyUiStringsToDocument(root = document) {
    root.querySelectorAll('[data-i18n]').forEach(n => { n.textContent = uiText(n.dataset.i18n); });
    root.querySelectorAll('[data-i18n-title]').forEach(n => { n.title = uiText(n.dataset.i18nTitle); });
    root.querySelectorAll('[data-i18n-placeholder]').forEach(n => { n.placeholder = uiText(n.dataset.i18nPlaceholder); });
    root.querySelectorAll('[data-i18n-aria-label]').forEach(n => n.setAttribute('aria-label', uiText(n.dataset.i18nAriaLabel)));
}

export function iconImgHtml(icons, elementType, cls = 'elem-icon') {
    const src = icons[elementType] || icons.Other || '';
    return src ? `<img class="${cls}" src="${src}" alt="" />` : '';
}

export function formatKindsBadge(kinds, isInvertedFlow) {
    if (isInvertedFlow) return uiText('InvertedFlowBadge');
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
