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
// elk = Eclipse Layout Kernel, used here for its Sugiyama-style layered (hierarchical)
// layout, good for directed graphs; 'elk.direction' picks the flow direction.
const LAYOUTS = {
    "fcose": {
        name: "fcose",
        quality: "default",
        randomize: true,
        animate: false,
        nodeDimensionsIncludeLabels: true,
        nodeSeparation: 75,
        idealEdgeLength: 100,
        packComponents: true,
    },
    // ELK layered: hierarchical flow and genuinely compound-aware, so our nested
    // namespace/class/method containers keep their nesting. ELK-specific options
    // go under the `elk` key.
    "elk-down": {
        name: "elk",
        nodeDimensionsIncludeLabels: true,
        elk: {
            algorithm: "layered",
            "elk.direction": "DOWN",
            // Lay out the whole compound hierarchy as ONE layered run so the direction
            // threads through nested nodes. Without it cytoscape-elk's top-level edges
            // (whose endpoints are nested children) don't drive the layout and DOWN/RIGHT
            // come out identical.
            "elk.hierarchyHandling": "INCLUDE_CHILDREN",
            "elk.spacing.nodeNode": 50,
            "elk.spacing.edgeNode": 60,
            "elk.layered.nodePlacement.strategy": "NETWORK_SIMPLEX",
            "elk.layered.spacing.nodeNodeBetweenLayers": 60,
        },
    },
    "elk-right": {
        name: "elk",
        nodeDimensionsIncludeLabels: true,
        elk: {
            algorithm: "layered",
            "elk.direction": "RIGHT",
            "elk.hierarchyHandling": "INCLUDE_CHILDREN",
            "elk.spacing.nodeNode": 50,
            "elk.spacing.edgeNode": 60,
            "elk.layered.nodePlacement.strategy": "NETWORK_SIMPLEX",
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

// Gently cap automatic fit-to-graph zoom so 1-2 node graphs don't blow up to 600%+,
// while keeping small cycle groups (3-5 nodes) comfortably large and readable.
// Manual zooming via mouse wheel has its own limits, see "Mouse wheel zoom".
const MAX_AUTO_FIT_ZOOM = 3;

function clampAutoFitZoom() {
    if (cy.zoom() > MAX_AUTO_FIT_ZOOM) {
        cy.zoom(MAX_AUTO_FIT_ZOOM);
        cy.center();
    }
}

function fitCapped() {
    cy.fit(undefined, 30);
    clampAutoFitZoom();
}

// Upper limit for stretchToWindow, so that a narrow graph is not pulled apart completely.
const MAX_STRETCH = 3;

// The layouts do not know the shape of the window. When almost everything depends on each other,
// there is one node per layer, only slightly shifted sideways, and the edges lie on top of each
// other. This enlarges the existing distances along the axis that has room left. The other axis
// limits the zoom, so nothing gets smaller on screen.
// A plain chain (A -> B -> C) has no sideways distances. It stays a column, which is fine
// because no edges overlap there.
function stretchToWindow() {
    const leaves = cy.nodes().not(":parent");
    const box = cy.nodes().boundingBox({includeLabels: false});
    if (leaves.length < 2 || cy.width() <= 0 || cy.height() <= 0 || box.w <= 0 || box.h <= 0) {
        return;
    }

    const windowRatio = cy.width() / cy.height();
    const isTooNarrow = box.w / box.h < windowRatio;
    const axis = isTooNarrow ? "x" : "y";
    const missing = isTooNarrow ? box.h * windowRatio - box.w : box.w / windowRatio - box.h;

    let min = Infinity;
    let max = -Infinity;
    leaves.forEach(n => {
        min = Math.min(min, n.position(axis));
        max = Math.max(max, n.position(axis));
    });
    const span = max - min;
    if (span < 1) {
        return; // all nodes in one line, there is nothing to enlarge
    }

    // Only the distances between the nodes grow, the nodes keep their size and containers follow
    // their children. So "span" alone has to supply the missing length:
    // span * factor = span + missing.
    const factor = Math.min(MAX_STRETCH, 1 + missing / span);
    cy.batch(() => leaves.forEach(n => n.position(axis, min + (n.position(axis) - min) * factor)));
}

// Resolves the active layout config, falling back to fcose if the key is unknown
// (e.g. an extension whose offline lib was not bundled).
function getLayout() {
    return LAYOUTS[currentLayoutName] || LAYOUTS["fcose"];
}

// Builds an incremental layout config for updates to an existing graph: switches fcose from
// random restarts to incremental refinement from the existing positions.
function getIncrementalLayout() {
    const cfg = Object.assign({}, getLayout(), {animate: false});

    if (cfg.name === "fcose") {
        cfg.randomize = false;
        cfg.quality = "proof";
        cfg.packComponents = false;
        cfg.initialEnergyOnIncremental = 0.25;
    }

    return cfg;
}

// Starts the active layout, cancelling any in-flight run first.
// A full layout (the default) repositions everything and frames the whole graph. An incremental
// one updates an existing graph and leaves the camera to the caller.
// onStop (optional) runs once all positions are final.
function runLayout(onStop, incremental = false) {
    if (currentLayout) {
        currentLayout.stop();
    }
    cy.stop(true, false);
    cy.elements().stop(true, true);

    const gen = ++renderGeneration;

    const start = () => {
        const cfg = incremental ? getIncrementalLayout() : getLayout();

        // Cytoscape must not fit by itself, the positions are only final after the stretching.
        currentLayout = cy.layout(Object.assign({}, cfg, {fit: false}));

        // Attached BEFORE run() because discrete layouts (e.g. fcose) emit "layoutstop"
        // synchronously inside run().
        currentLayout.one("layoutstop", () => {
            if (gen !== renderGeneration) {
                return; // an obsolete async layout (ELK)
            }
            // ELK recomputes all positions even for an incremental update, so it has to be
            // stretched every time. An incremental fcose run starts from stretched positions.
            if (!incremental || cfg.name === "elk") {
                stretchToWindow();
            }
            if (!incremental) {
                fitCapped();
            }
            if (onStop) {
                onStop();
            }
        });
        currentLayout.run();
    };

    // Cytoscape throws when the layout extension is not registered (its offline lib was not
    // bundled). Fall back to fcose so rendering never breaks.
    try {
        start();
    } catch (err) {
        console.warn("Layout '" + currentLayoutName + "' failed, falling back to fcose:", err);
        currentLayoutName = "fcose";
        start();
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
// Helpers for position-preserving updates and viewport anchoring.

function isInViewport(modelPos, margin) {
    const pan = cy.pan();
    const zoom = cy.zoom();
    const x = modelPos.x * zoom + pan.x;
    const y = modelPos.y * zoom + pan.y;
    return x >= margin && x <= cy.width() - margin && y >= margin && y <= cy.height() - margin;
}

// Seeds a new node near its existing parent, anchor, or viewport center (fanned slightly
// so incremental fcose never gets two nodes on the exact same pixel).
function seedNewPosition(nodeDto, index, prevPositions, anchorPos) {
    const pan = cy.pan();
    const zoom = cy.zoom() || 1;
    const base = (nodeDto.parent && prevPositions.get(nodeDto.parent))
        || anchorPos
        || {x: (cy.width() / 2 - pan.x) / zoom, y: (cy.height() / 2 - pan.y) / zoom};
    const angle = index * 2.39996; // golden angle
    const radius = 55 + Math.floor(index / 6) * 40;
    return {x: base.x + Math.cos(angle) * radius, y: base.y + Math.sin(angle) * radius};
}

// Shifts a freshly computed layout so the anchor (or surviving centroid) stays put on screen,
// then smoothly animates leaf nodes from their previous / seeded positions to the targets.
function applyAnchoredTransition(startPositions, anchorBefore, survivingIds, addedIds, focusId) {
    const leaves = cy.nodes().not(":parent");
    const targets = new Map();
    leaves.forEach(n => targets.set(n.id(), {...n.position()}));

    const focusEle = focusId ? cy.getElementById(focusId) : null;
    const focusAfter = focusEle && focusEle.nonempty() ? {...focusEle.position()} : null;

    let dx = 0;
    let dy = 0;
    if (anchorBefore) {
        const nowEle = cy.getElementById(anchorBefore.id);
        if (nowEle.nonempty()) {
            dx = anchorBefore.pos.x - nowEle.position().x;
            dy = anchorBefore.pos.y - nowEle.position().y;
        }
    } else if (survivingIds.length > 0) {
        let count = 0;
        for (const id of survivingIds) {
            const oldP = startPositions.get(id);
            const newP = targets.get(id);
            if (oldP && newP) {
                dx += oldP.x - newP.x;
                dy += oldP.y - newP.y;
                count++;
            }
        }
        if (count > 0) {
            dx /= count;
            dy /= count;
        }
    }

    if (dx !== 0 || dy !== 0) {
        for (const p of targets.values()) {
            p.x += dx;
            p.y += dy;
        }
        if (focusAfter) {
            focusAfter.x += dx;
            focusAfter.y += dy;
        }
    }

    if (cy.nodes().length <= ANIMATE_NODE_LIMIT) {
        cy.batch(() => leaves.forEach(n => {
            const start = startPositions.get(n.id());
            if (start) n.position(start);
        }));
        leaves.forEach(n => {
            const target = targets.get(n.id());
            if (!target) return;
            const cur = n.position();
            if (Math.hypot(target.x - cur.x, target.y - cur.y) > 0.5) {
                n.animate({position: target}, {duration: TRANSITION_DURATION_MS, easing: "ease-out-cubic"});
            } else {
                n.position(target);
            }
        });
    } else {
        cy.batch(() => leaves.forEach(n => {
            const target = targets.get(n.id());
            if (target) n.position(target);
        }));
    }

    if (addedIds.length > 0) {
        const addedSet = new Set(addedIds);
        cy.nodes().filter(n => addedSet.has(n.id())).flashClass("newly-added", 900);
    }

    // Camera check: keep pan/zoom untouched during normal exploration.
    // Exceptions:
    //  1. We were zoomed in (> 1.15x, e.g. from auto-fitting a small collapsed cycle group)
    //     and newly expanded/added nodes overflow the viewport -> smoothly zoom out so they fit.
    //  2. The anchor itself or every new node landed off-screen -> gently pan to it.
    if (anchorBefore) {
        const addedTargets = addedIds.map(id => targets.get(id)).filter(Boolean);
        const anyNewOverflow = addedTargets.some(p => !isInViewport(p, 30));

        if (cy.zoom() > 1.15 && anyNewOverflow && addedTargets.length > 0) {
            let minX = anchorBefore.pos.x, maxX = anchorBefore.pos.x;
            let minY = anchorBefore.pos.y, maxY = anchorBefore.pos.y;
            for (const p of addedTargets) {
                if (p.x < minX) minX = p.x;
                if (p.x > maxX) maxX = p.x;
                if (p.y < minY) minY = p.y;
                if (p.y > maxY) maxY = p.y;
            }
            const bboxW = Math.max(1, (maxX - minX) + 180);
            const bboxH = Math.max(1, (maxY - minY) + 120);
            const fitZoom = Math.min((cy.width() - 60) / bboxW, (cy.height() - 60) / bboxH);
            const targetZoom = Math.max(0.8, Math.min(cy.zoom(), fitZoom));
            const center = {x: (minX + maxX) / 2, y: (minY + maxY) / 2};
            panToModelPoint(center, anchorBefore.id, targetZoom);
        } else {
            const anyNewVisible = addedTargets.length === 0
                || addedTargets.some(p => isInViewport(p, 10));
            if (!isInViewport(anchorBefore.pos, 30) || !anyNewVisible) {
                panToModelPoint(anchorBefore.pos, anchorBefore.id);
            }
        }
    } else if (focusAfter && !isInViewport(focusAfter, 40)) {
        panToModelPoint(focusAfter, focusId);
    }
}

function panToModelPoint(modelPos, flashId, explicitZoom) {
    const zoom = explicitZoom !== undefined ? explicitZoom : Math.max(cy.zoom(), 0.75);
    cy.animate(
        {pan: {x: cy.width() / 2 - modelPos.x * zoom, y: cy.height() / 2 - modelPos.y * zoom}, zoom},
        {duration: 300, easing: "ease-out-cubic"}
    );
    if (flashId) {
        cy.getElementById(flashId).flashClass("focus-flash", 700);
    }
}

// C# calls this via ExecuteScriptAsync with { nodes, edges }, an optional focusId, and
// resetLayout (true after Clear / loading a new cycle group or session).
// Rebuilds the Cytoscape elements cleanly while carrying over previous node positions and
// selection via a Map, skipping re-layout on pure removals and anchoring incremental layouts.
window.renderGraph = function (graph, focusId, resetLayout) {
    dismissHintIfGraph(graph);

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

    const freshStart = Boolean(resetLayout) || cy.nodes().length === 0;
    const prevPositions = new Map();
    const prevParents = new Map();
    const prevSelected = new Set();
    const prevEdgeIds = new Set();
    if (!freshStart) {
        cy.edges().forEach(e => prevEdgeIds.add(e.id()));
        cy.nodes().forEach(n => {
            prevPositions.set(n.id(), {...n.position()});
            prevParents.set(n.id(), n.data("parent") || null);
            if (n.selected()) prevSelected.add(n.id());
        });
    }

    // Pick anchor before mutating: explicit focusId, or a single surviving selected node.
    const nextNodeIds = new Set(nextNodes.map(n => n.id));
    let anchorBefore = null;
    const candidateAnchor = (focusId && prevPositions.has(focusId) && nextNodeIds.has(focusId))
        ? focusId
        : (!focusId && prevSelected.size === 1 ? [...prevSelected][0] : null);
    if (candidateAnchor && nextNodeIds.has(candidateAnchor) && prevPositions.has(candidateAnchor)) {
        anchorBefore = {id: candidateAnchor, pos: prevPositions.get(candidateAnchor)};
    }

    const survivingIds = [];
    const addedIds = [];
    let parentChanged = false;
    let newIndex = 0;
    const elements = [];

    for (const n of nextNodes) {
        const existed = prevPositions.has(n.id);
        if (existed) {
            survivingIds.push(n.id);
            if (prevParents.get(n.id) !== (n.parent || null)) {
                parentChanged = true;
            }
        } else {
            addedIds.push(n.id);
        }

        const ele = {
            data: {
                id: n.id,
                label: n.label,
                kind: n.kind,
                color: n.color,
                parent: n.parent || undefined,
                collapsed: n.collapsed,
                flagged: n.flagged,
                searchHighlighted: n.searchHighlighted,
                missingIn: n.missingIn || 0,
                missingOut: n.missingOut || 0,
            },
            classes: n.external ? "external" : "",
            selected: prevSelected.has(n.id),
        };
        if (!freshStart) {
            // A copy: Cytoscape keeps using the object it gets, so the layout would overwrite
            // the remembered position and the anchor would no longer stay in place.
            ele.position = existed
                ? {...prevPositions.get(n.id)}
                : seedNewPosition(n, newIndex++, prevPositions, anchorBefore?.pos);
        }
        elements.push(ele);
    }

    let addedEdgeCount = 0;
    const nextEdgeIds = new Set();
    for (const e of nextEdges) {
        nextEdgeIds.add(e.id);
        if (!prevEdgeIds.has(e.id)) addedEdgeCount++;
        elements.push({
            data: {
                id: e.id,
                source: e.source,
                target: e.target,
                kind: e.kind,
                count: e.count,
                color: e.color,
                flagged: e.flagged,
            },
        });
    }

    const removedNodeCount = prevPositions.size - survivingIds.length;
    let removedEdgeCount = 0;
    for (const id of prevEdgeIds) {
        if (!nextEdgeIds.has(id)) removedEdgeCount++;
    }

    cy.batch(() => {
        cy.elements().remove();
        cy.add(elements);
    });
    reportSelection();
    cy.resize();

    const isFullReset = freshStart || survivingIds.length === 0;
    const edgesReplacedInPlace = removedNodeCount === 0 && addedIds.length === 0
        && removedEdgeCount > 0 && addedEdgeCount > 0;

    if (isFullReset) {
        runLayout(focusId ? () => focusNode(focusId) : undefined);
    } else if (addedIds.length > 0 || parentChanged || edgesReplacedInPlace) {
        const startPositions = new Map();
        cy.nodes().not(":parent").forEach(n => startPositions.set(n.id(), {...n.position()}));
        runLayout(
            () => applyAnchoredTransition(startPositions, anchorBefore, survivingIds, addedIds, focusId),
            true
        );
    }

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
window.setMissingEdges = function (counts) {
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
    fitCapped();
};

// Re-run the layout on the current elements (full reposition). The ribbon "Layout"
// button calls this; unlike renderGraph it keeps the element set (and thus the
// selection) and just recomputes positions.
window.relayoutGraph = function () {
    cy.resize();
    runLayout();
};

// Switch the layout algorithm and re-run it on the current elements. C# pushes the
// key (e.g. "elk-down") from the ribbon ComboBox and at startup. Unknown keys fall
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

// ---- Mouse wheel zoom ---------------------------------------------------------
// Replaces the wheel handling of Cytoscape. That one guesses from the first four events whether
// a mouse or a touchpad is in use. When it guesses wrong, which happens with high-resolution
// wheels, a few notches shrink the graph to a dot until the application is restarted.
// Here the zoom depends only on the distance scrolled, whatever device it comes from.
const WHEEL_NOTCH_PX = 100;          // what a browser reports for one notch of a common mouse
const WHEEL_ZOOM_PER_NOTCH = 1.05;
const WHEEL_MAX_NOTCHES = 3;         // per event, a fast spin arrives as a few large ones
const WHEEL_LINE_PX = 33;            // deltaMode "line"
const PINCH_NOTCHES_PER_PX = 0.2;    // a touchpad pinch arrives as a wheel event with tiny deltas
const PINCH_MAX_NOTCHES = 1;         // per event
const MIN_WHEEL_ZOOM = 0.5;
const MAX_WHEEL_ZOOM = 10;

function wheelNotches(evt) {
    let px = evt.deltaY;
    if (evt.deltaMode === WheelEvent.DOM_DELTA_LINE) {
        px *= WHEEL_LINE_PX;
    } else if (evt.deltaMode === WheelEvent.DOM_DELTA_PAGE) {
        px *= WHEEL_NOTCH_PX; // Windows setting "one screen at a time": one page per notch
    }

    // ctrlKey is set for a pinch, but also for Ctrl + a real wheel. The two cannot be told apart,
    // so the low maximum has to keep the much larger deltas of a real wheel in check.
    if (evt.ctrlKey) {
        return clamp(px * PINCH_NOTCHES_PER_PX, -PINCH_MAX_NOTCHES, PINCH_MAX_NOTCHES);
    }
    return clamp(px / WHEEL_NOTCH_PX, -WHEEL_MAX_NOTCHES, WHEEL_MAX_NOTCHES);
}

function clamp(value, min, max) {
    return Math.max(min, Math.min(max, value));
}

// Zooming out ends when the whole graph takes up half of the window. A graph that fits at a
// large zoom may still be shrunk to MIN_WHEEL_ZOOM.
function minWheelZoom(box) {
    const fitZoom = Math.min(cy.width() / box.w, cy.height() / box.h);
    return Math.min(MIN_WHEEL_ZOOM, fitZoom / 2);
}

// Zooming out next to the graph could end with an empty window. Keep a part of it in view.
function keepGraphInView(box) {
    const zoom = cy.zoom();
    const pan = cy.pan();
    const clampPan = (value, start, size, windowSize) => {
        const visible = Math.min(80, size * zoom);
        const minPan = visible - (start + size) * zoom;      // right / bottom edge of the graph
        const maxPan = windowSize - visible - start * zoom;  // left / top edge of the graph
        return clamp(value, minPan, maxPan);
    };
    const x = clampPan(pan.x, box.x1, box.w, cy.width());
    const y = clampPan(pan.y, box.y1, box.h, cy.height());
    if (x !== pan.x || y !== pan.y) {
        cy.pan({x, y});
    }
}

// Cytoscape listens on its container in the capture phase. Only a capturing listener further up,
// on the document, runs before it and can keep the event away from it. Its own switch,
// userZoomingEnabled: false, is no alternative: it also turns off pinching on a touchscreen.
document.addEventListener("wheel", evt => {
    if (!cy.container().contains(evt.target)) {
        return; // e.g. the minimap, which has its own zoom
    }
    evt.preventDefault();
    evt.stopImmediatePropagation();
    if (evt.deltaY === 0 || evt.buttons !== 0 || cy.nodes().empty()) {
        return; // no zoom while dragging
    }

    // A running camera animation would overwrite the zoom with its next frame.
    cy.stop(true, false);

    const box = cy.nodes().boundingBox({includeLabels: false});
    const zoom = cy.zoom();
    const wanted = zoom * Math.pow(WHEEL_ZOOM_PER_NOTCH, -wheelNotches(evt));
    // A view that is already beyond a limit stays there, it must not jump back.
    const level = wanted < zoom
        ? Math.max(wanted, Math.min(zoom, minWheelZoom(box)))
        : Math.min(wanted, Math.max(zoom, MAX_WHEEL_ZOOM));

    const rect = cy.container().getBoundingClientRect();
    cy.zoom({level, renderedPosition: {x: evt.clientX - rect.left, y: evt.clientY - rect.top}});
    if (wanted < zoom) {
        keepGraphInView(box);
    }
}, {capture: true, passive: false});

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
