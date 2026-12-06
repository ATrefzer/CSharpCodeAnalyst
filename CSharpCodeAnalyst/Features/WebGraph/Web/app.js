// Web Graph View - renders the code graph with Cytoscape.js.
// Data is pushed from C# via renderGraph(); user events go back via postToHost().

"use strict";

// ---- Diagnostics ------------------------------------------------------------
// Some layout extensions (notably ELK) run asynchronously, so a failure surfaces
// as an unhandled promise rejection AFTER the synchronous run() returned — invisible
// without this. Tag such errors clearly so they are easy to spot in DevTools (F12).
window.addEventListener("unhandledrejection", evt => {
    console.error("[WebGraph] unhandled promise rejection (async layout?):", evt.reason);
});
window.addEventListener("error", evt => {
    console.error("[WebGraph] error:", evt.message, evt.error);
});

// ---- Bridge: JS -> C# -------------------------------------------------------
// window.chrome.webview is injected by WebView2. Guard it so the page also works
// when opened in a plain browser (e.g. for quick CSS tweaks).
function postToHost(message) {
    if (window.chrome && window.chrome.webview) {
        window.chrome.webview.postMessage(message);
    } else {
        console.log("[no host] " + JSON.stringify(message));
    }
}

// ---- Layout -----------------------------------------------------------------
// Cytoscape stays the renderer; each entry here is just a layout extension that
// computes node positions. The active key is chosen in the ribbon and pushed from
// C# via setLayout(); getLayout() resolves it to the config object below.
//
// fcose = fast Compound Spring Embedder. Unlike the built-in "cose" it understands
// nested (compound) nodes, so class containers don't blow up and overlap.
// dagre = Sugiyama-style layered (hierarchical) layout, good for directed graphs;
// rankDir picks the flow direction (top->bottom vs. left->right). Note: dagre has
// only limited compound support, so nesting is best preserved by fcose.
const LAYOUTS = {
    "fcose": {
        name: "fcose",
        quality: "default",
        randomize: true,
        animate: false,
        nodeDimensionsIncludeLabels: true,
        nodeSeparation: 75,
        packComponents: true,
        padding: 30,
        fit: true,
    },
    "dagre-tb": {
        name: "dagre",
        rankDir: "TB",
        nodeDimensionsIncludeLabels: true,
        nodeSep: 50,
        rankSep: 60,
        edgeSep: 10,
        animate: false,
        padding: 30,
        fit: true,
    },
    "dagre-lr": {
        name: "dagre",
        rankDir: "LR",
        nodeDimensionsIncludeLabels: true,
        nodeSep: 50,
        rankSep: 60,
        edgeSep: 10,
        animate: false,
        padding: 30,
        fit: true,
    },
    // ELK layered: like dagre's hierarchical flow but genuinely compound-aware, so our
    // nested namespace/class/method containers keep their nesting. ELK-specific options
    // go under the `elk` key; 'elk.direction' DOWN mirrors dagre TB.
    "elk-down": {
        name: "elk",
        nodeDimensionsIncludeLabels: true,
        fit: true,
        padding: 30,
        elk: {
            algorithm: "layered",
            "elk.direction": "DOWN",
            // Lay out the whole compound hierarchy as ONE layered run so the direction
            // threads through nested nodes. Without it cytoscape-elk's top-level edges
            // (whose endpoints are nested children) don't drive the layout and DOWN/RIGHT
            // come out identical.
            "elk.hierarchyHandling": "INCLUDE_CHILDREN",
            "elk.spacing.nodeNode": 50,
            "elk.layered.spacing.nodeNodeBetweenLayers": 60,
        },
    },
    "elk-right": {
        name: "elk",
        nodeDimensionsIncludeLabels: true,
        fit: true,
        padding: 30,
        elk: {
            algorithm: "layered",
            "elk.direction": "RIGHT",
            "elk.hierarchyHandling": "INCLUDE_CHILDREN",
            "elk.spacing.nodeNode": 50,
            "elk.layered.spacing.nodeNodeBetweenLayers": 60,
        },
    },
};

// The currently selected layout key; C# overrides it via setLayout() at startup.
let currentLayoutName = "fcose";

// Monotonic counter incremented on every render / relayout so a stale async layout
// callback (e.g. an older ELK promise) never overwrites a newer render.
let renderGeneration = 0;

// Above this node count we skip per-node transition animations so large graphs stay snappy.
const ANIMATE_NODE_LIMIT = 150;
const TRANSITION_DURATION_MS = 280;

// Resolves the active layout config, falling back to fcose if the key is unknown
// (e.g. an extension whose offline lib was not bundled).
function getLayout() {
    return LAYOUTS[currentLayoutName] || LAYOUTS["fcose"];
}

// Builds an incremental layout config for updates to an existing graph: keeps fit: false
// (we anchor the viewport onto the focal node ourselves) and switches fcose from random
// restarts to incremental refinement from the existing positions.
function getIncrementalLayout() {
    const base = getLayout();
    const cfg = Object.assign({}, base, {
        fit: false,
        animate: false,
    });

    if (cfg.name === "fcose") {
        cfg.randomize = false;
        cfg.quality = "proof";
        cfg.packComponents = false;
        cfg.initialEnergyOnIncremental = 0.25;
    }

    return cfg;
}

// Starts a layout (defaulting to the active full layout config), cancelling any in-flight
// run first. If the chosen layout extension is not registered (its offline lib was not
// bundled), Cytoscape throws when the layout name is unknown — we catch that and fall back
// to fcose so rendering never breaks.
// onStop (optional) runs once the layout has positioned everything, guarded by generation so
// an obsolete async layout (e.g. ELK) is ignored. Attached BEFORE run() because discrete
// layouts (e.g. dagre) emit "layoutstop" synchronously inside run().
function runLayout(onStop, layoutConfig) {
    if (currentLayout) {
        currentLayout.stop();
    }
    cy.stop(true, false);
    cy.elements().stop(true, true);

    const gen = ++renderGeneration;
    const cfg = layoutConfig || getLayout();
    const guardedOnStop = onStop ? () => {
        if (gen === renderGeneration) {
            onStop();
        }
    } : null;

    try {
        currentLayout = cy.layout(cfg);
        if (guardedOnStop) {
            currentLayout.one("layoutstop", guardedOnStop);
        }
        currentLayout.run();
    } catch (err) {
        console.warn("Layout '" + currentLayoutName + "' failed, falling back to fcose:", err);
        currentLayoutName = "fcose";
        const fallback = layoutConfig ? getIncrementalLayout() : LAYOUTS["fcose"];
        currentLayout = cy.layout(fallback);
        if (guardedOnStop) {
            currentLayout.one("layoutstop", guardedOnStop);
        }
        currentLayout.run();
    }

    return currentLayout;
}

// ---- Styling ----------------------------------------------------------------
// Fallback colors for standalone testing; in the app the exact color comes from C#.
const KIND_COLOR = {
    Class: "#f5d76e",
    Method: "#7fb3e8",
    Interface: "#b5e7a0",
    Namespace: "#e0e0e0",
};

// ---- Missing-neighbor badges (cached inline SVG data URIs) ------------------
// Rendered only when the toggle is on and a node actually carries missingIn /
// missingOut > 0, so disabled sessions match zero nodes and pay zero render cost.
const badgeCache = new Map();

function formatBadgeCount(count) {
    return count > 99 ? "99+" : String(count);
}

function badgeSpec(direction, count) {
    const text = direction === "in"
        ? "\u2192" + formatBadgeCount(count)
        : formatBadgeCount(count) + "\u2192";
    const key = direction + ":" + text;
    let spec = badgeCache.get(key);
    if (spec) {
        return spec;
    }

    const width = Math.max(22, Math.round(text.length * 5.6 + 8));
    const height = 14;
    const fill = direction === "in" ? "#e8f5e9" : "#e3f2fd";
    const stroke = direction === "in" ? "#2e7d32" : "#1565c0";
    const svg =
        `<svg xmlns="http://www.w3.org/2000/svg" width="${width}" height="${height}" viewBox="0 0 ${width} ${height}">` +
        `<rect x="0.5" y="0.5" width="${width - 1}" height="${height - 1}" rx="7" fill="${fill}" stroke="${stroke}" stroke-width="1"/>` +
        `<text x="${width / 2}" y="10" text-anchor="middle" font-family="Segoe UI, Arial, sans-serif" font-size="9" font-weight="600" fill="${stroke}">${text}</text>` +
        `</svg>`;

    spec = {
        url: "data:image/svg+xml;charset=utf-8," + encodeURIComponent(svg),
        width,
        height,
    };
    badgeCache.set(key, spec);
    return spec;
}

const cytoscapeStyle = [
    {
        selector: "node",
        style: {
            "label": "data(label)",
            "font-size": 11,
            "text-valign": "center",
            "text-halign": "center",
            "background-color": ele => ele.data("color") || KIND_COLOR[ele.data("kind")] || "#cccccc",
            "border-width": 1,
            "border-color": "#888888",
            "shape": "round-rectangle",
            // Explicit pixel size derived from the label. The deprecated "width: label"
            // left nodes ~0-wide, so the layout had no size to separate them and stacked
            // them on one spot (which made the connecting edges zero-length / invisible).
            "width": ele => Math.max(50, (ele.data("label") || "").length * 7 + 16),
            "height": 26,
        },
    },
    {
        // While a right-click (context menu) is in progress we hide Cytoscape's gray
        // "active" press overlay — it lingers behind the opening menu and looks broken.
        selector: ".suppress-overlay",
        style: {"overlay-opacity": 0},
    },
    {
        // Compound parent (a node that contains children) renders as a container.
        selector: ":parent",
        style: {
            "text-valign": "top",
            "background-opacity": 0.25,
            "border-color": "#666666",
            "padding": "12px",
        },
    },
    // External nodes are not styled here: C# already gives them their gray color via
    // data("color"). The "external" class is still tagged on them for future styling.
    {
        // Collapsed container drawn as a leaf: bold + thicker border signals "expandable".
        selector: "node[?collapsed]",
        style: {"font-weight": "bold", "border-width": 2, "border-color": "#555555"},
    },
    // Missing-neighbor badges: top-left = incoming (→N), top-right = outgoing (N→).
    // Matched only on nodes with missingIn / missingOut > 0, so disabled sessions pay zero cost.
    {
        selector: "node[missingIn > 0]",
        style: {
            "background-image": ele => badgeSpec("in", ele.data("missingIn")).url,
            "background-width": ele => badgeSpec("in", ele.data("missingIn")).width,
            "background-height": 14,
            "background-fit": "none",
            "background-clip": "none",
            "background-image-containment": "over",
            "background-position-x": "0%",
            "background-position-y": "0%",
            "background-offset-x": -4,
            "background-offset-y": -7,
            "bounds-expansion": 12,
        },
    },
    {
        selector: "node[missingOut > 0]",
        style: {
            "background-image": ele => badgeSpec("out", ele.data("missingOut")).url,
            "background-width": ele => badgeSpec("out", ele.data("missingOut")).width,
            "background-height": 14,
            "background-fit": "none",
            "background-clip": "none",
            "background-image-containment": "over",
            "background-position-x": "100%",
            "background-position-y": "0%",
            "background-offset-x": 4,
            "background-offset-y": -7,
            "bounds-expansion": 12,
        },
    },
    {
        selector: "node[missingIn > 0][missingOut > 0]",
        style: {
            "background-image": ele => [
                badgeSpec("in", ele.data("missingIn")).url,
                badgeSpec("out", ele.data("missingOut")).url,
            ],
            "background-width": ele => [
                badgeSpec("in", ele.data("missingIn")).width,
                badgeSpec("out", ele.data("missingOut")).width,
            ],
            "background-height": [14, 14],
            "background-fit": ["none", "none"],
            "background-clip": ["none", "none"],
            "background-image-containment": ["over", "over"],
            "background-position-x": ["0%", "100%"],
            "background-position-y": ["0%", "0%"],
            "background-offset-x": [-4, 4],
            "background-offset-y": [-7, -7],
            "bounds-expansion": 12,
        },
    },
    {
        // Applied transiently during PNG/SVG export so exported diagrams stay clean.
        selector: "node.hide-badges",
        style: {
            "background-image": "none",
            "bounds-expansion": 0,
        },
    },
    // Persistent decorations from C# PresentationState. Both red like MSAGL; the flag is
    // thicker and wins over search (it is defined last among the two equal-specificity rules).
    {
        selector: "node[?searchHighlighted]",
        style: {"border-color": "#ff0000", "border-width": 2},
    },
    {
        selector: "node[?flagged]",
        style: {"border-color": "#ff0000", "border-width": 3},
    },
    {
        selector: "node:selected",
        style: {"border-width": 3, "border-color": "#ff7f0e"},
    },
    {
        // Transient halo flashed on the anchor node when the camera pans to it (focusNode).
        selector: "node.focus-flash",
        style: {"overlay-color": "#ff7f0e", "overlay-opacity": 0.35, "overlay-padding": 8},
    },
    {
        // Transient soft blue halo flashed on newly added nodes after an incremental update.
        selector: "node.newly-added",
        style: {"overlay-color": "#1976d2", "overlay-opacity": 0.25, "overlay-padding": 6},
    },
    // Edges are plain black. A bundled edge (count > 1) shows the number of underlying
    // relationships as a label, mirroring how the WPF/MSAGL view marks edge strength.
    {
        selector: "edge",
        style: {
            "width": 1.5,
            // Per-edge tint from C# (e.g. Calls = blue); default black when none.
            "line-color": ele => ele.data("color") || "#000000",
            "target-arrow-color": ele => ele.data("color") || "#000000",
            "target-arrow-shape": "triangle",
            "curve-style": "bezier",
            "label": ele => ele.data("count") > 1 ? ele.data("count") : "",
            "font-size": 10,
            "color": "#000000",
            "text-background-color": "#ffffff",
            "text-background-opacity": 1,
            "text-background-padding": 2,
        },
    },
    {
        // Structure still recedes via line style (color stays black).
        selector: "edge[kind = 'Inherits']",
        style: {
            "line-style": "dashed",
            "target-arrow-shape": "triangle-backcurve",
        },
    },
    {
        selector: "edge[kind = 'Implements']",
        style: {"line-style": "dotted"},
    },
    {
        // Flat view only: containment shown as a quiet gray edge with no arrowhead.
        selector: "edge[kind = 'Containment']",
        style: {
            "line-color": "#cfcfcf",
            "width": 1,
            "target-arrow-shape": "triangle-backcurve",
            "target-arrow-color": "#cfcfcf",
        },
    },
    {
        // Flagged edge (PresentationState): red + thicker, like MSAGL.
        selector: "edge[?flagged]",
        style: {
            "line-color": "#ff0000",
            "target-arrow-color": "#ff0000",
            "width": 3,
        },
    },
    // Hover highlighting: emphasize the relevant set (no fading of the rest for now).
    {
        selector: "node.highlighted",
        style: {"border-color": "#ff7f0e", "border-width": 3},
    },
    {
        selector: "edge.highlighted",
        style: {
            "line-color": "#ff7f0e",
            "target-arrow-color": "#ff7f0e",
            "width": 3,
            "z-index": 20,
        },
    },
];

// Small example so the page also renders something when opened standalone in a
// browser. In the app this is immediately replaced by renderGraph().
const exampleElements = [
    {data: {id: "BaseDevice", label: "BaseDevice", kind: "Class"}},
    {data: {id: "Printer", label: "Printer", kind: "Class"}},
    {data: {id: "BaseDevice.Init", label: "Init()", kind: "Method", parent: "BaseDevice"}},
    {data: {id: "Printer.Print", label: "Print()", kind: "Method", parent: "Printer"}},
    {data: {id: "e1", source: "Printer", target: "BaseDevice", kind: "Inherits"}},
    {data: {id: "e2", source: "Printer.Print", target: "BaseDevice.Init", kind: "Calls"}},
];

// Tracks the in-flight layout so a new render can cancel it (avoids racing fcose runs).
let currentLayout = null;

// ---- Cytoscape instance -----------------------------------------------------
// In the app we start empty so the empty-state hint shows; the example graph is only
// for standalone preview in a plain browser (no WebView2 host).
const inHost = !!(window.chrome && window.chrome.webview);

const cy = cytoscape({
    container: document.getElementById("cy"),
    elements: inHost ? [] : exampleElements,
    style: cytoscapeStyle,
    layout: getLayout(),
});

// ---- Empty-state hint -------------------------------------------------------
// Shown until the first non-empty graph is rendered, then hidden for the rest of the
// session (mirrors the WPF canvas hint, which also never reappears once a graph existed).
let hintDismissed = false;

function dismissHintIfGraph(graph) {
    if (hintDismissed || !graph.nodes || graph.nodes.length === 0) {
        return;
    }

    hintDismissed = true;
    document.getElementById("hint")?.classList.add("hidden");
}

// ---- Minimap (bird's-eye overview) -----------------------------------------
// cytoscape-navigator draws a thumbnail of the whole graph with a draggable viewport
// rectangle, so a graph panned/zoomed off-screen can be brought back. The canvas itself
// never overflows (it is viewport-sized), so a real scrollbar is impossible — this is the
// idiomatic alternative.
//
// Created lazily on the first non-empty graph (so the container already has its real size
// when the navigator measures it), then shown / hidden in step with whether the graph has
// nodes. Guarded by typeof so a missing offline lib never breaks rendering (like layouts).
//
// On a large graph the minimap covers part of it, so the user can collapse it with the
// toggle button (or the M key). The choice is remembered in localStorage, which lives in the
// persistent WebView2 user-data folder; storage failures just fall back to "shown".
const NAV_COLLAPSED_KEY = "navigatorCollapsed";
let navInstance = null;
let navCollapsed = readNavCollapsed();

function readNavCollapsed() {
    try {
        return localStorage.getItem(NAV_COLLAPSED_KEY) === "true";
    } catch {
        return false;
    }
}

function setNavCollapsed(collapsed) {
    navCollapsed = collapsed;
    try {
        localStorage.setItem(NAV_COLLAPSED_KEY, String(collapsed));
    } catch {
        // Not persisted; the toggle still works for this session.
    }
    updateNavigator();
}

function updateNavToggle(hasNodes) {
    const toggle = document.getElementById("navigator-toggle");
    if (!toggle) {
        return;
    }

    toggle.classList.toggle("hidden", !hasNodes);
    toggle.classList.toggle("collapsed", navCollapsed);
    toggle.textContent = navCollapsed ? "Minimap" : "–";
    toggle.title = navCollapsed ? "Show minimap (M)" : "Hide minimap (M)";
}

document.getElementById("navigator-toggle")?.addEventListener("click", () => setNavCollapsed(!navCollapsed));

function updateNavigator() {
    const navEl = document.getElementById("navigator");
    if (!navEl) {
        return;
    }

    const hasNodes = cy.nodes().length > 0;
    updateNavToggle(hasNodes);

    if (!hasNodes || navCollapsed) {
        navEl.classList.add("hidden");
        return;
    }

    const wasHidden = navEl.classList.contains("hidden");
    navEl.classList.remove("hidden");

    if (!navInstance && typeof cy.navigator === "function") {
        navInstance = cy.navigator({
            container: "#navigator",
            viewLiveFramerate: 0,         // pan the main graph instantly while dragging the box
            dblClickDelay: 200,
            rerenderDelay: 100,           // throttle thumbnail redraws
            removeCustomContainer: false, // keep our #navigator div if ever destroyed
        });
    } else if (navInstance && wasHidden) {
        // Was hidden (empty graph or collapsed); recompute sizes and refresh the thumbnail.
        navInstance.resize();
    }
}

// ---- Bridge: C# -> JS -------------------------------------------------------
// Helpers for incremental graph updates and viewport anchoring.

function isRenderedPointInViewport(pt, margin) {
    const m = margin || 0;
    return pt.x >= m && pt.x <= cy.width() - m && pt.y >= m && pt.y <= cy.height() - m;
}

function modelToRendered(pos) {
    const pan = cy.pan();
    const zoom = cy.zoom();
    return {
        x: pos.x * zoom + pan.x,
        y: pos.y * zoom + pan.y,
    };
}

function viewportModelCenter() {
    const pan = cy.pan();
    const zoom = cy.zoom() || 1;
    return {
        x: (cy.width() / 2 - pan.x) / zoom,
        y: (cy.height() / 2 - pan.y) / zoom,
    };
}

// Builds a node data payload matching Cytoscape styles (parent is handled via move()).
function makeNodeData(n, includeParent) {
    const data = {
        id: n.id,
        label: n.label,
        kind: n.kind,
        color: n.color,
        collapsed: n.collapsed,
        flagged: n.flagged,
        searchHighlighted: n.searchHighlighted,
        missingIn: n.missingIn || 0,
        missingOut: n.missingOut || 0,
    };
    if (includeParent && n.parent) {
        data.parent = n.parent;
    }
    return data;
}

function makeEdgeData(e) {
    return {
        id: e.id,
        source: e.source,
        target: e.target,
        kind: e.kind,
        count: e.count,
        color: e.color,
        flagged: e.flagged,
    };
}

// Updates only mutable fields on an existing node (Cytoscape treats id / parent specially).
function updateNodeData(ele, n) {
    ele.data({
        label: n.label,
        kind: n.kind,
        color: n.color,
        collapsed: n.collapsed,
        flagged: n.flagged,
        searchHighlighted: n.searchHighlighted,
        missingIn: n.missingIn || 0,
        missingOut: n.missingOut || 0,
    });
}

// Updates only mutable fields on an existing edge (id / source / target are immutable).
function updateEdgeData(ele, e) {
    ele.data({
        kind: e.kind,
        count: e.count,
        color: e.color,
        flagged: e.flagged,
    });
}

// Computes nesting depth for sorting reparent operations top-down (parents before children).
function computeNodeDepth(id, nextNodeMap, memo) {
    if (memo.has(id)) {
        return memo.get(id);
    }
    const dto = nextNodeMap.get(id);
    if (!dto || !dto.parent || !nextNodeMap.has(dto.parent)) {
        memo.set(id, 0);
        return 0;
    }
    // Guard against unexpected cycles by seeding 0 first.
    memo.set(id, 0);
    const depth = 1 + computeNodeDepth(dto.parent, nextNodeMap, memo);
    memo.set(id, depth);
    return depth;
}

// Picks a sensible initial model position for a newly added node so incremental layouts
// (especially fcose) start cleanly near its parent / connected neighbor / anchor instead of (0, 0).
function computeSeedPosition(nodeDto, index, graphEdges, prevPositions, anchorPos, fallbackCenter) {
    const nodeId = nodeDto.id;
    let basePos = null;
    let dir = 0; // -1 = incoming to existing neighbor, +1 = outgoing from existing neighbor

    // Expanding a collapsed container: bloom its newly visible children right out of it.
    if (nodeDto.parent && prevPositions.has(nodeDto.parent)) {
        basePos = prevPositions.get(nodeDto.parent);
    }

    if (!basePos) {
        for (const e of graphEdges) {
            if (e.source === nodeId && prevPositions.has(e.target)) {
                basePos = prevPositions.get(e.target);
                dir = -1;
                break;
            }
            if (e.target === nodeId && prevPositions.has(e.source)) {
                basePos = prevPositions.get(e.source);
                dir = 1;
                break;
            }
        }
    }

    if (!basePos) {
        basePos = anchorPos || fallbackCenter;
    }

    // Fan multiple new nodes slightly apart so no two start on the exact same pixel.
    const spread = ((index % 7) - 3) * 45;
    const ring = Math.floor(index / 7);
    const verticalOffset = dir !== 0 ? dir * (95 + ring * 55) : ((ring + 1) * 45 * (index % 2 === 0 ? -1 : 1));
    const jitterX = Math.cos(index * 2.39996) * 18;
    const jitterY = Math.sin(index * 2.39996) * 18;

    return {
        x: basePos.x + spread + jitterX,
        y: basePos.y + verticalOffset + jitterY,
    };
}

// Translates a freshly computed layout so the anchor node (or surviving-node centroid)
// stays at its exact pre-update model position, then smoothly animates leaf nodes from
// their previous / seeded positions to their new positions.
function applyAnchoredTransition(startPositions, anchorBefore, survivingIds, addedNodeIds, focusId) {
    const leaves = cy.nodes().not(":parent");
    const targetPositions = new Map();
    leaves.forEach(n => {
        const p = n.position();
        targetPositions.set(n.id(), {x: p.x, y: p.y});
    });

    // Capture post-layout position of focusId before we restore startPositions for animation.
    let focusTargetAfterLayout = null;
    if (focusId) {
        const focusEle = cy.getElementById(focusId);
        if (focusEle.nonempty()) {
            const p = focusEle.position();
            focusTargetAfterLayout = {x: p.x, y: p.y};
        }
    }

    // Compute translation delta (dx, dy) that keeps the anchor pinned on screen.
    let dx = 0;
    let dy = 0;
    if (anchorBefore) {
        const anchorNowEle = cy.getElementById(anchorBefore.id);
        if (anchorNowEle.nonempty()) {
            const nowPos = anchorNowEle.position();
            dx = anchorBefore.pos.x - nowPos.x;
            dy = anchorBefore.pos.y - nowPos.y;
        }
    } else if (survivingIds.length > 0) {
        // No single anchor (e.g. multi-node action): keep the centroid of surviving leaves stable.
        let sumDx = 0;
        let sumDy = 0;
        let count = 0;
        for (const id of survivingIds) {
            const oldPos = startPositions.get(id);
            const newPos = targetPositions.get(id);
            if (oldPos && newPos) {
                sumDx += oldPos.x - newPos.x;
                sumDy += oldPos.y - newPos.y;
                count++;
            }
        }
        if (count > 0) {
            dx = sumDx / count;
            dy = sumDy / count;
        }
    }

    if (dx !== 0 || dy !== 0) {
        for (const pos of targetPositions.values()) {
            pos.x += dx;
            pos.y += dy;
        }
        if (focusTargetAfterLayout) {
            focusTargetAfterLayout.x += dx;
            focusTargetAfterLayout.y += dy;
        }
    }

    const shouldAnimate = cy.nodes().length <= ANIMATE_NODE_LIMIT;
    if (shouldAnimate) {
        // Restore pre-layout / seeded positions synchronously before paint, then glide.
        cy.batch(() => {
            leaves.forEach(n => {
                const startPos = startPositions.get(n.id());
                if (startPos) {
                    n.position(startPos);
                }
            });
        });

        leaves.forEach(n => {
            const target = targetPositions.get(n.id());
            if (!target) {
                return;
            }
            const cur = n.position();
            if (Math.hypot(target.x - cur.x, target.y - cur.y) > 0.5) {
                n.animate(
                    {position: target},
                    {duration: TRANSITION_DURATION_MS, easing: "ease-out-cubic"}
                );
            } else {
                n.position(target);
            }
        });
    } else {
        cy.batch(() => {
            leaves.forEach(n => {
                const target = targetPositions.get(n.id());
                if (target) {
                    n.position(target);
                }
            });
        });
    }

    // Highlight newly added nodes briefly so the user immediately spots what appeared.
    if (addedNodeIds.length > 0) {
        let addedEles = cy.collection();
        for (const id of addedNodeIds) {
            addedEles = addedEles.union(cy.getElementById(id));
        }
        addedEles.flashClass("newly-added", 900);
    }

    // Keep the camera completely still unless the anchor was off-screen or every newly
    // added node landed outside the viewport (e.g. anchor was right at the viewport edge).
    if (anchorBefore) {
        const anchorTarget = anchorBefore.pos;
        const anchorVisible = isRenderedPointInViewport(modelToRendered(anchorTarget), 30);

        let anyNewVisible = addedNodeIds.length === 0;
        for (const id of addedNodeIds) {
            const pt = targetPositions.get(id);
            if (pt && isRenderedPointInViewport(modelToRendered(pt), 10)) {
                anyNewVisible = true;
                break;
            }
        }

        if (!anchorVisible || !anyNewVisible) {
            panToModelPoint(anchorTarget, anchorBefore.id);
        }
    } else if (focusId && focusTargetAfterLayout) {
        // Single newly added node (e.g. dragged from tree onto an existing graph):
        // gently pan to it if it landed off-screen.
        if (!isRenderedPointInViewport(modelToRendered(focusTargetAfterLayout), 40)) {
            panToModelPoint(focusTargetAfterLayout, focusId);
        }
    }
}

// Smoothly pans the viewport so a model-space point sits at the center of the canvas,
// keeping the current zoom unless it is unreadably small.
function panToModelPoint(modelPos, flashId) {
    const zoom = Math.max(cy.zoom(), 0.75);
    const targetPan = {
        x: cy.width() / 2 - modelPos.x * zoom,
        y: cy.height() / 2 - modelPos.y * zoom,
    };
    cy.animate(
        {pan: targetPan, zoom: zoom},
        {duration: 300, easing: "ease-out-cubic"}
    );

    if (flashId) {
        const node = cy.getElementById(flashId);
        if (node.nonempty()) {
            node.flashClass("focus-flash", 700);
        }
    }
}

// C# calls this via ExecuteScriptAsync with { nodes, edges } and an optional focusId:
// the node to anchor on (e.g. the element an explore or expand/collapse action started from).
// Instead of wiping and rebuilding the whole canvas on every update, we diff the graph so
// surviving nodes keep their positions and selection, pure removals skip re-layout, and
// incremental updates keep the anchor pinned in place while morphing smoothly.
window.renderGraph = function (graph, focusId) {
    dismissHintIfGraph(graph);

    // Stop any in-flight layout or animation; jump mid-flight node glides to their target
    // positions so the next snapshot sees clean settled coordinates.
    if (currentLayout) {
        currentLayout.stop();
        currentLayout = null;
    }
    cy.stop(true, false);
    cy.elements().stop(true, true);

    const nextNodes = graph.nodes || [];
    const nextEdges = graph.edges || [];

    if (nextNodes.length === 0) {
        renderGeneration++;
        cy.elements().remove();
        reportSelection();
        updateNavigator();
        return;
    }

    const wasEmpty = cy.nodes().length === 0;
    const nextNodeMap = new Map(nextNodes.map(n => [n.id, n]));
    const nextEdgeMap = new Map(nextEdges.map(e => [e.id, e]));

    // Determine anchor node BEFORE mutating the graph.
    let anchorId = null;
    let anchorExisted = false;
    if (focusId && nextNodeMap.has(focusId)) {
        anchorId = focusId;
        anchorExisted = cy.getElementById(focusId).nonempty();
    } else if (!focusId && !wasEmpty) {
        const selected = cy.$("node:selected");
        if (selected.length === 1 && nextNodeMap.has(selected[0].id())) {
            anchorId = selected[0].id();
            anchorExisted = true;
        }
    }

    // Snapshot existing positions, selection, and anchor coordinates before patching.
    const prevPositions = new Map();
    cy.nodes().forEach(n => {
        const p = n.position();
        prevPositions.set(n.id(), {x: p.x, y: p.y});
    });
    const prevSelectedIds = new Set(cy.$("node:selected").map(n => n.id()));

    let anchorBefore = null;
    if (anchorId && anchorExisted) {
        const anchorEle = cy.getElementById(anchorId);
        const p = anchorEle.position();
        anchorBefore = {
            id: anchorId,
            pos: {x: p.x, y: p.y},
        };
    }

    const survivingIds = [];
    const addedNodeIds = [];
    let removedNodeCount = 0;
    let addedEdgeCount = 0;
    let removedEdgeCount = 0;
    let parentChanged = false;

    if (wasEmpty) {
        // Fast path for initial render: add everything directly.
        const elements = [];
        for (const n of nextNodes) {
            elements.push({
                data: makeNodeData(n, true),
                classes: n.external ? "external" : "",
            });
        }
        for (const e of nextEdges) {
            elements.push({data: makeEdgeData(e)});
        }
        cy.add(elements);
    } else {
        const fallbackCenter = viewportModelCenter();
        const anchorPos = anchorBefore ? anchorBefore.pos : null;

        cy.batch(() => {
            // 1. Remove obsolete edges (or edges whose endpoints changed).
            const edgesToRemove = cy.edges().filter(e => {
                const next = nextEdgeMap.get(e.id());
                return !next || e.data("source") !== next.source || e.data("target") !== next.target;
            });
            removedEdgeCount = edgesToRemove.length;
            edgesToRemove.remove();

            // 2. Detach any surviving node whose parent is changing or being removed,
            //    so removing an obsolete container cannot take surviving children with it.
            //    Collect ids first so we never mutate while iterating.
            const detachIds = [];
            const reparentQueue = [];
            cy.nodes().forEach(n => {
                const id = n.id();
                const next = nextNodeMap.get(id);
                if (!next) {
                    return;
                }
                survivingIds.push(id);
                const oldParent = n.data("parent") || null;
                const newParent = next.parent || null;
                if (oldParent !== newParent) {
                    parentChanged = true;
                    if (oldParent !== null) {
                        detachIds.push(id);
                    }
                    if (newParent !== null) {
                        reparentQueue.push({id, parent: newParent});
                    }
                }
            });
            for (const id of detachIds) {
                const ele = cy.getElementById(id);
                if (ele.nonempty()) {
                    ele.move({parent: null});
                }
            }

            // 3. Remove nodes no longer in the graph.
            const nodesToRemove = cy.nodes().filter(n => !nextNodeMap.has(n.id()));
            removedNodeCount = nodesToRemove.length;
            nodesToRemove.remove();

            // 4. Add new nodes (initially parentless) seeded near their parent / neighbor / anchor.
            let newIndex = 0;
            for (const n of nextNodes) {
                if (cy.getElementById(n.id).nonempty()) {
                    continue;
                }
                const seedPos = computeSeedPosition(
                    n, newIndex++, nextEdges, prevPositions, anchorPos, fallbackCenter
                );
                cy.add({
                    data: makeNodeData(n, false),
                    position: seedPos,
                    classes: n.external ? "external" : "",
                });
                addedNodeIds.push(n.id);
                if (n.parent) {
                    reparentQueue.push({id: n.id, parent: n.parent});
                }
            }

            // 5. Apply compound parents top-down (parents before children).
            if (reparentQueue.length > 0) {
                const depthMemo = new Map();
                reparentQueue.sort((a, b) =>
                    computeNodeDepth(a.id, nextNodeMap, depthMemo) -
                    computeNodeDepth(b.id, nextNodeMap, depthMemo)
                );
                for (const item of reparentQueue) {
                    const ele = cy.getElementById(item.id);
                    if (ele.nonempty() && cy.getElementById(item.parent).nonempty()) {
                        ele.move({parent: item.parent});
                    }
                }
            }

            // 6. Update data & classes on surviving nodes, and keep newly-collapsed containers
            //    centered where their expanded bounding box was.
            for (const id of survivingIds) {
                const dto = nextNodeMap.get(id);
                const ele = cy.getElementById(id);
                if (ele.empty()) {
                    continue;
                }
                updateNodeData(ele, dto);
                ele.toggleClass("external", Boolean(dto.external));
                if (dto.collapsed && !ele.isParent() && prevPositions.has(id)) {
                    ele.position(prevPositions.get(id));
                }
            }

            // 7. Add missing edges and update data on surviving edges.
            for (const e of nextEdges) {
                const existing = cy.getElementById(e.id);
                if (existing.nonempty()) {
                    updateEdgeData(existing, e);
                } else {
                    cy.add({data: makeEdgeData(e)});
                    addedEdgeCount++;
                }
            }

            // 8. Re-apply selection on surviving nodes (in case move() dropped it).
            for (const id of prevSelectedIds) {
                const ele = cy.getElementById(id);
                if (ele.nonempty() && !ele.selected()) {
                    ele.select();
                }
            }
        });
    }

    // Sync selection back to C# if any previously selected node was removed/hidden.
    reportSelection();
    cy.resize();

    const isFullReset = wasEmpty || survivingIds.length === 0;
    // Re-layout when new nodes appear, nesting changed, or edges were reversed/replaced
    // in place (e.g. toggling Show Data Flow). Pure deletions, collapses, and edge-only
    // additions between existing nodes leave all surviving nodes calmly in place.
    const edgesReplacedInPlace = removedNodeCount === 0 && addedNodeIds.length === 0
        && removedEdgeCount > 0 && addedEdgeCount > 0;
    const needsIncrementalLayout = !isFullReset
        && (addedNodeIds.length > 0 || parentChanged || edgesReplacedInPlace);

    if (isFullReset) {
        runLayout(focusId ? () => focusNode(focusId) : undefined);
    } else if (needsIncrementalLayout) {
        // Snapshot leaf start positions (existing + seeded new nodes) before the layout runs.
        const startPositions = new Map();
        cy.nodes().not(":parent").forEach(n => {
            const p = n.position();
            startPositions.set(n.id(), {x: p.x, y: p.y});
        });

        runLayout(
            () => applyAnchoredTransition(startPositions, anchorBefore, survivingIds, addedNodeIds, focusId),
            getIncrementalLayout()
        );
    }

    // Show/lazily-create the minimap (or hide it when the graph is empty).
    updateNavigator();
};

// Centers and gently zooms onto a node, then flashes it so the eye finds it. Called after
// a re-layout so the user keeps track of the node an explore action started from.
function focusNode(id) {
    const node = cy.getElementById(id);
    if (!node || node.empty()) {
        return; // stale id (e.g. the node was filtered out) -> leave the fit as is
    }

    // Clamp the zoom into a readable band: at least 0.85 (so a large, fit-zoomed-out graph
    // zooms in enough to read the node) and at most 1.3 (so a tiny graph isn't over-zoomed).
    const targetZoom = Math.min(1.3, Math.max(cy.zoom(), 0.85));
    cy.animate(
        {center: {eles: node}, zoom: targetZoom},
        {duration: 350, easing: "ease-out-cubic"}
    );

    // Soft orange halo for a moment (flashClass adds the class, then removes it after Nms).
    node.flashClass("focus-flash", 800);
}

// Update flag / search decorations on the EXISTING elements (no re-layout). C# pushes this
// whenever the PresentationState decorations change; styling reacts to the data flags.
window.setDecorations = function (dec) {
    const flaggedNodes = dec.flaggedNodes || [];
    const searchNodes = dec.searchNodes || [];
    const flaggedEdges = dec.flaggedEdges || [];

    cy.batch(() => {
        cy.nodes().forEach(n => {
            n.data("flagged", false);
            n.data("searchHighlighted", false);
        });
        cy.edges().forEach(e => e.data("flagged", false));

        // getElementById on a missing id yields an empty collection -> .data() is a no-op.
        flaggedNodes.forEach(id => cy.getElementById(id).data("flagged", true));
        searchNodes.forEach(id => cy.getElementById(id).data("searchHighlighted", true));
        flaggedEdges.forEach(id => cy.getElementById(id).data("flagged", true));
    });
};

// Update missing-neighbor badges on the EXISTING elements (no re-layout). Passing an
// empty object clears all badges when the user toggles the option off.
window.setMissingNeighbors = function (counts) {
    const map = counts || {};
    cy.batch(() => {
        cy.nodes().forEach(n => {
            const entry = map[n.id()];
            const nextIn = entry ? (entry.incoming || 0) : 0;
            const nextOut = entry ? (entry.outgoing || 0) : 0;
            if ((n.data("missingIn") || 0) !== nextIn) {
                n.data("missingIn", nextIn);
            }
            if ((n.data("missingOut") || 0) !== nextOut) {
                n.data("missingOut", nextOut);
            }
        });
    });
};

// Recompute size and re-frame without re-running the layout. C# calls this when the
// Web View tab becomes visible again, so positions the user dragged are preserved.
window.refitGraph = function () {
    cy.resize();
    cy.fit(undefined, 30);
};

// Re-run the layout on the current elements (full reposition). The ribbon "Layout"
// button calls this; unlike renderGraph it keeps the element set (and thus the
// selection) and just recomputes positions.
window.relayoutGraph = function () {
    cy.resize();
    runLayout();
};

// Switch the layout algorithm and re-run it on the current elements. C# pushes the
// key (e.g. "dagre-tb") from the ribbon ComboBox and at startup. Unknown keys fall
// back to fcose (see getLayout), so a missing offline lib never breaks rendering.
window.setLayout = function (name) {
    currentLayoutName = name;
    relayoutGraph();
};

// ---- Image export (C# reads the return value via ExecuteScriptAsync) ---------
// Whole graph on a white background. PNG is built in; SVG needs the cytoscape-svg extension.
// Missing-neighbor badges are hidden transiently during export so saved images stay clean.
function withoutBadges(fn) {
    const badged = cy.nodes("[missingIn > 0], [missingOut > 0]");
    if (badged.empty()) {
        return fn();
    }

    badged.addClass("hide-badges");
    try {
        return fn();
    } finally {
        badged.removeClass("hide-badges");
    }
}

window.exportPngBase64 = function () {
    // Raw base64, no "data:image/png;base64," prefix.
    return withoutBadges(() => cy.png({output: "base64", full: true, bg: "#ffffff"}));
};

window.exportSvg = function () {
    if (typeof cy.svg !== "function") {
        return "";   // extension missing -> C# reports it could not export
    }
    return withoutBadges(() => cy.svg({full: true, bg: "#ffffff"}));
};

// ---- Hover highlighting (local; mode comes from the ribbon via C#) ----------
// Mirrors the MSAGL highlight strategies, computed on Cytoscape's own (already
// bundled / collapsed) topology. C# only tells us which mode is active.
// Note: we only emphasize the relevant set; fading the rest is deferred until we
// have a precise spec (fading compound nodes made inner-node labels unreadable).
let highlightMode = "EdgeHovered";

window.setHighlightMode = function (mode) {
    highlightMode = mode;
    clearHighlight();
};

function clearHighlight() {
    cy.elements().removeClass("highlighted");
}

function applyHighlight(target) {
    let hl = cy.collection();

    if (highlightMode === "EdgeHovered") {
        if (target.isEdge()) {
            hl = target.union(target.connectedNodes());
        }
    } else if (highlightMode === "OutgoingEdgesChildrenAndSelf") {
        if (target.isNode()) {
            // The node plus its (visible) nested children, and their outgoing edges.
            const sources = target.descendants().union(target);
            const edges = sources.connectedEdges("edge").filter(e => sources.contains(e.source()));
            hl = edges.union(edges.connectedNodes());
        }
    } else if (highlightMode === "ShortestNonSelfCircuit") {
        if (target.isNode()) {
            hl = shortestNonSelfCircuit(target);
        }
    }

    clearHighlight();
    hl.addClass("highlighted");
}

// Shortest cycle through `node` back to itself: leave via one outgoing edge, then take
// the shortest directed path from that neighbor back to the node; pick the smallest over
// all outgoing edges. Mirrors the MSAGL HighlightShortestNonSelfCircuit strategy.
function shortestNonSelfCircuit(node) {
    let best = cy.collection();
    let bestLength = Infinity;

    node.outgoers("edge").forEach(startEdge => {
        const neighbor = startEdge.target();
        if (neighbor.same(node)) {
            return; // ignore self edges; we want a real circuit
        }

        // dijkstra with default weight 1 == BFS shortest path (in edge count).
        const search = cy.elements().dijkstra({root: neighbor, directed: true});
        const backDistance = search.distanceTo(node);
        if (backDistance === Infinity) {
            return; // no way back through this neighbor
        }

        const totalLength = backDistance + 1; // + the start edge
        if (totalLength < bestLength) {
            bestLength = totalLength;
            // pathTo returns the nodes and edges of the way back; add the start edge.
            best = search.pathTo(node).union(startEdge);
        }
    });

    return best;
}

cy.on("mouseover", "node, edge", evt => applyHighlight(evt.target));
cy.on("mouseout", "node, edge", clearHighlight);

// ---- User interaction -> host ----------------------------------------------
cy.on("tap", "node", evt => {
    postToHost({type: "nodeClicked", id: evt.target.id()});
});

cy.on("tap", "edge", evt => {
    // The edge id is enough: C# has the relationships behind it keyed by id.
    postToHost({type: "edgeClicked", id: evt.target.id()});
});

cy.on("dbltap", "node", evt => {
    postToHost({type: "nodeDblClicked", id: evt.target.id()});
});

// A tap on empty canvas (target is the core, not a node/edge) clears the Info panel.
cy.on("tap", evt => {
    if (evt.target === cy) {
        postToHost({type: "backgroundClicked"});
    }
});

// ---- Context menu (right-click) -> host -------------------------------------
// C# builds the actual WPF menu at the cursor from the existing command objects.

// Suppress the gray "active" press overlay for the duration of a right-click only
// (left-click keeps its normal feedback). cxttapstart fires on right mouse-down,
// cxttapend on release; after release there is no active state anyway.
cy.on("cxttapstart", "node, edge", evt => evt.target.addClass("suppress-overlay"));
cy.on("cxttapend", "node, edge", evt => evt.target.removeClass("suppress-overlay"));

cy.on("cxttap", "node", evt => {
    postToHost({type: "contextMenu", kind: "node", id: evt.target.id()});
});

cy.on("cxttap", "edge", evt => {
    postToHost({type: "contextMenu", kind: "edge", id: evt.target.id()});
});

cy.on("cxttap", evt => {
    if (evt.target === cy) {
        postToHost({type: "contextMenu", kind: "background"});
    }
});

// ---- Selection -> host ------------------------------------------------------
// Native Cytoscape multi-selection (click selects one, box-drag selects many).
// We report the full selected node set; C# keeps it as the canonical selection,
// which the context menu (and later the toolbar buttons) will consume.
let selectionTimer = null;

function reportSelection() {
    // Coalesce the burst of per-element events from a box selection into one message.
    clearTimeout(selectionTimer);
    selectionTimer = setTimeout(() => {
        const ids = cy.$("node:selected").map(n => n.id());
        postToHost({type: "selectionChanged", ids: ids});
    }, 0);
}

cy.on("select unselect", "node", reportSelection);

// ---- Keyboard: expand the selection by following relationships --------------
// Arrow Up/Down follow all outgoing/incoming relationships of every selected node;
// Page Up/Down do the "deep" variants (whole subtree). C# runs the exploration on
// the canonical selection it already holds, so we only forward the requested action.
const EXPLORE_KEYS = {
    "ArrowUp": "outgoingRelationships",
    "ArrowDown": "incomingRelationships",
    "PageUp": "outgoingDeep",
    "PageDown": "incomingDeep",
};

document.addEventListener("keydown", evt => {
    // Single-letter view shortcuts (independent of selection).
    if (!evt.ctrlKey && !evt.altKey && !evt.metaKey) {
        const key = evt.key.toLowerCase();
        if (key === "m") {
            if (!evt.repeat && cy.nodes().length > 0) {
                evt.preventDefault();
                setNavCollapsed(!navCollapsed);
            }
            return;
        }
        if (key === "l") {
            if (!evt.repeat && cy.nodes().length > 0) {
                evt.preventDefault();
                relayoutGraph();
            }
            return;
        }
        if (key === "f") {
            if (!evt.repeat && cy.nodes().length > 0) {
                evt.preventDefault();
                refitGraph();
            }
            return;
        }
    }

    const action = EXPLORE_KEYS[evt.key];
    const isDelete = evt.key === "Delete";
    if (!action && !isDelete) {
        return;
    }

    // Nothing selected -> let the key do its normal thing (and avoid a no-op round-trip).
    if (cy.$("node:selected").length === 0) {
        return;
    }

    evt.preventDefault();
    if (isDelete) {
        // Remove the selected elements (with children). Handled in JS like the explore
        // shortcuts so it also works while the canvas has keyboard focus.
        postToHost({type: "deleteSelected"});
    } else {
        postToHost({type: "exploreSelected", action: action});
    }
});

// ---- External drag & drop (from WPF tree / search) --------------------------
// WPF toggles externalDragActive before/after DragDrop.DoDragDrop so we only
// accept drops of CodeElements (and ignore arbitrary text dragged from other apps).
let externalDragActive = false;
let dragEnterDepth = 0;

function setDropHighlight(active) {
    document.body.classList.toggle("drop-active", active);
}

window.setExternalDragActive = function (active) {
    externalDragActive = Boolean(active);
    if (!externalDragActive) {
        dragEnterDepth = 0;
        setDropHighlight(false);
    }
};

function canAcceptExternalDrop(evt) {
    return externalDragActive
        && evt.dataTransfer
        && Array.from(evt.dataTransfer.types).includes("text/plain");
}

document.addEventListener("dragenter", evt => {
    if (!canAcceptExternalDrop(evt)) {
        return;
    }
    evt.preventDefault();
    dragEnterDepth++;
    setDropHighlight(true);
});

document.addEventListener("dragover", evt => {
    if (!canAcceptExternalDrop(evt)) {
        return;
    }
    evt.preventDefault();
    evt.dataTransfer.dropEffect = "copy";
    setDropHighlight(true);
});

document.addEventListener("dragleave", evt => {
    if (dragEnterDepth > 0) {
        dragEnterDepth--;
    }
    if (dragEnterDepth === 0 || evt.relatedTarget === null) {
        dragEnterDepth = 0;
        setDropHighlight(false);
    }
});

document.addEventListener("drop", evt => {
    dragEnterDepth = 0;
    setDropHighlight(false);
    if (!canAcceptExternalDrop(evt)) {
        return;
    }
    evt.preventDefault();
    const text = evt.dataTransfer.getData("text/plain");
    postToHost({type: "externalDrop", text: text});
});

// Tell the host we are ready to receive renderGraph() calls.
postToHost({type: "ready"});
