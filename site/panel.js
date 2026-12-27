/* ==== THE PANEL ==============================================================================
   A push panel built around a pure finite-state layout machine (aligned with WHG panels.md
   DOCK-S1..S2, DOCK-T1..T5, DOCK-I1..I3) and viewport freeze/settle resize handling:
   - "wide"    (vw >= contentMax + panelW): panel stays docked beside the full sheet (0px gap/overlap).
   - "squeeze" (vw >= MIN_SQUEEZE_CENTER + panelW): when open, sheet squeezes cleanly so the panel
               stands flush against its edge (0px gap, 0px overlap, 0px off-screen).
   - "push"    (vw < MIN_SQUEEZE_CENTER + panelW): when open, the whole frame (bar included) slides
               aside by the panel width; no scrim, no overlay cover.
   - Fine-pointer horizontal drag-resize freezes layout width until RESIZE_IDLE_MS silence, then
     either glides to the new width (same mode) or snaps atomically (mode boundary crossed). */
const MIN_SQUEEZE_CENTER = 640;
const RESIZE_IDLE_MS = 160;
const MOTION_MS = 260;

function classifyResize(input) {
  if (!input.widthChanged && !input.zoomed) return "ignore";
  if (input.zoomed || !input.finePointer) return "reflow";
  return "freeze";
}

function settledViewportWidth(rootWidth, savedGutter, currentGutter = 0) {
  const missingGutter = Math.max(0, Math.max(0, savedGutter) - Math.max(0, currentGutter));
  return Math.max(0, rootWidth - missingGutter);
}

function computePanelLayout(vw, side, requestedOpen, contentMax = 920, panelW = 320) {
  const mode = vw >= contentMax + panelW
    ? "wide"
    : vw >= MIN_SQUEEZE_CENTER + panelW
      ? "squeeze"
      : "push";
  const open = mode === "wide" ? true : Boolean(requestedOpen);
  const effPanelW = mode === "push" ? Math.min(panelW, Math.round(vw * 0.85)) : panelW;
  const baseSheetW = Math.min(contentMax, vw);
  const gutter = Math.max(0, (vw - baseSheetW) / 2);

  if (!open) {
    const sheetX = Math.round(gutter);
    const sheetW = Math.round(baseSheetW);
    const panelX = side === "left"
      ? Math.max(0, sheetX)
      : Math.max(0, sheetX + sheetW - effPanelW);
    return { mode, side, open: false, sheetX, sheetW, shellShift: 0, panelX, panelW: effPanelW };
  }

  if (mode === "push") {
    const shellShift = side === "left" ? effPanelW : -effPanelW;
    const panelX = side === "left" ? 0 : vw - effPanelW;
    return { mode, side, open: true, sheetX: 0, sheetW: vw, shellShift, panelX, panelW: effPanelW };
  }

  const leftW = side === "left" ? effPanelW : 0;
  const rightW = side === "right" ? effPanelW : 0;
  const sheetW = Math.round(Math.min(contentMax, vw - leftW - rightW));
  const sheetX = Math.round(Math.min(Math.max(gutter, leftW), vw - rightW - sheetW));
  const panelX = side === "left" ? sheetX - effPanelW : sheetX + sheetW;
  return { mode, side, open: true, sheetX, sheetW, shellShift: 0, panelX, panelW: effPanelW };
}

function transitionPanel(state, event, env) {
  const vw = env.vw;
  const contentMax = env.contentMax;
  const panelW = env.panelW;
  const probe = computePanelLayout(vw, state.side, state.open, contentMax, panelW);
  const modeChanged = state.mode !== null && state.mode !== probe.mode;

  let side = state.side;
  let open = state.open;
  let snap = false;
  let persistOpen = false;
  let persistSide = false;

  switch (event.type) {
    case "INIT": {
      open = probe.open;
      snap = true;
      break;
    }
    case "OPEN": {
      if (probe.mode !== "wide") {
        open = true;
        persistOpen = true;
      }
      break;
    }
    case "TOGGLE": {
      if (probe.mode !== "wide") {
        open = !state.open;
        persistOpen = true;
      }
      break;
    }
    case "CLOSE": {
      if (probe.mode === "wide") break;
      // DOCK-T4 gate: outside clicks close the push drawer on narrow screens, never the docked squeeze panel.
      if (event.reason === "outside" && probe.mode === "squeeze") break;
      if (state.open) {
        open = false;
        persistOpen = true;
      }
      break;
    }
    case "SWAP": {
      side = state.side === "left" ? "right" : "left";
      snap = true;
      persistSide = true;
      break;
    }
    case "VIEWPORT_SETTLED": {
      if (probe.mode === "wide") {
        open = true;
      }
      // WHG DOCK-T5: wide <-> squeeze shares width+margin so it glides; crossing into/out of push snaps atomically.
      snap = modeChanged && (state.mode === "push" || probe.mode === "push");
      break;
    }
  }

  const layout = computePanelLayout(vw, side, open, contentMax, panelW);
  return {
    state: { side, open: layout.open, mode: layout.mode },
    layout,
    snap,
    persistOpen,
    persistSide,
  };
}

if (typeof module !== "undefined" && module.exports) {
  module.exports = {
    MIN_SQUEEZE_CENTER,
    RESIZE_IDLE_MS,
    MOTION_MS,
    classifyResize,
    settledViewportWidth,
    computePanelLayout,
    transitionPanel,
  };
}

if (typeof document !== "undefined" && typeof window !== "undefined") {
  const cssPx = (name, fallback) => {
    const v = getComputedStyle(document.documentElement).getPropertyValue(name);
    const n = parseFloat(v);
    return isNaN(n) ? fallback : n;
  };
  const readMetrics = (vwOverride) => ({
    vw: typeof vwOverride === "number" ? vwOverride : document.documentElement.clientWidth,
    contentMax: cssPx("--maxw", 920),
    panelW: cssPx("--panelw", 320),
  });

  /* What the browser remembers is kept under the site's own prefix (site/config.js): sites on one
     origin, such as two projects under one github.io account, would otherwise share each other's choices. */
  const KEY = (window.SITE && SITE.key) || "site";
  const SIDE_KEY = KEY + ".side";
  const OPEN_KEY = KEY + ".nav";
  const THEME_KEY = KEY + ".theme";
  const LANG_KEY = KEY + ".lang";

  const THEMES = ["auto", "light", "dark"];
  const THEME_FACE = {
    auto: ["◐", "Theme: follows the device"],
    light: ["☀", "Theme: light"],
    dark: ["☾", "Theme: dark"],
  };

  function applyTheme(name) {
    const theme = THEMES.includes(name) ? name : "auto";
    document.documentElement.setAttribute("data-theme", theme);
    const [face, title] = THEME_FACE[theme];
    const button = document.getElementById("side-theme");
    button.textContent = face;
    button.title = title;
    button.setAttribute("aria-label", title);
    try { localStorage.setItem(THEME_KEY, theme); } catch { /* private mode */ }
  }

  function cycleTheme() {
    const now = document.documentElement.getAttribute("data-theme") || "auto";
    applyTheme(THEMES[(THEMES.indexOf(now) + 1) % THEMES.length]);
  }

  /* ==== LANGUAGE ====
     Both languages are written into the page, and the stylesheet shows one of them; the switch only
     sets an attribute on the root, as the theme does. */
  const LANGS = ["en", "ru"];
  const LANG_FACE = { en: ["RU", "Читать по-русски"], ru: ["EN", "Read in English"] };

  function readStorage(key) {
    try { return localStorage.getItem(key); } catch { return null; }
  }

  function applyLang(name) {
    const lang = LANGS.includes(name) ? name : "en";
    document.documentElement.setAttribute("data-lang", lang);
    document.documentElement.lang = lang;
    const [face, title] = LANG_FACE[lang];
    const button = document.getElementById("side-lang");
    button.textContent = face;
    button.title = title;
    button.setAttribute("aria-label", title);
    try { localStorage.setItem(LANG_KEY, lang); } catch { /* private mode */ }
    const url = new URL(location.href);
    url.searchParams.set("lang", lang);
    history.replaceState(null, "", url);
    dispatchEvent(new Event("langchange"));
  }

  function toggleLang() {
    const now = document.documentElement.getAttribute("data-lang") || "en";
    applyLang(LANGS[(LANGS.indexOf(now) + 1) % LANGS.length]);
  }

  let st = {
    side: readStorage(SIDE_KEY) === "left" ? "left" : "right",
    open: readStorage(OPEN_KEY) === "1",
    mode: null,
  };

  const root = document.documentElement;
  const body = document.body;

  let lastPanelBottom = -1;
  let bottomRaf = 0;

  function syncPanelBottom() {
    bottomRaf = 0;
    const footer = document.querySelector("#main > footer");
    if (!footer || st.mode === "push") {
      if (lastPanelBottom !== 0) {
        lastPanelBottom = 0;
        root.style.setProperty("--panel-bottom", "0px");
      }
      return;
    }
    const overlap = Math.max(0, Math.min(window.innerHeight, Math.ceil(window.innerHeight - footer.getBoundingClientRect().top)));
    if (overlap !== lastPanelBottom) {
      lastPanelBottom = overlap;
      root.style.setProperty("--panel-bottom", overlap + "px");
    }
  }

  function schedulePanelBottom() {
    if (!bottomRaf) bottomRaf = requestAnimationFrame(syncPanelBottom);
  }

  function projectLayout(layout, metrics, snap) {
    const root = document.documentElement, body = document.body;
    if (snap) body.classList.add("no-anim");

    body.dataset.panelLayout = layout.mode;
    body.dataset.panelSide = layout.side;
    body.dataset.panelOpen = String(layout.open);

    root.style.setProperty("--vw", metrics.vw + "px");
    root.style.setProperty("--sheet-x", layout.sheetX + "px");
    root.style.setProperty("--sheet-mr", "0px");
    root.style.setProperty("--sheet-w", layout.sheetW + "px");
    root.style.setProperty("--shell-shift", layout.shellShift + "px");
    root.style.setProperty("--panel-x", layout.panelX + "px");
    root.style.setProperty("--panel-w", layout.panelW + "px");
    document.getElementById("burger").setAttribute("aria-expanded", String(layout.open));

    if (snap) {
      void body.offsetWidth;
      body.classList.remove("no-anim");
    }
    syncPanelBottom();
    return layout;
  }

  function dispatch(event, options) {
    if (event.type !== "SWAP") cancelSwap();
    const metrics = readMetrics(options && options.vw);
    const res = transitionPanel(st, event, metrics);
    st = res.state;
    if (res.persistOpen) {
      try { localStorage.setItem(OPEN_KEY, st.open ? "1" : "0"); } catch { /* private mode */ }
    }
    if (res.persistSide) {
      try { localStorage.setItem(SIDE_KEY, st.side); } catch { /* private mode */ }
    }
    const snap = Boolean((options && options.forceSnap) || res.snap);
    return projectLayout(res.layout, metrics, snap);
  }

  /* Two-phase side swap choreography: close with the normal animation behind the old edge,
     silently park behind the opposite edge while covered by the sheet, then open on the new side. */
  let swapTimer = null;
  let swapRaf = 0;

  function cancelSwap() {
    if (swapTimer) { clearTimeout(swapTimer); swapTimer = null; }
    if (swapRaf) { cancelAnimationFrame(swapRaf); swapRaf = 0; }
  }

  function closedPose(metrics, side) {
    const effPanelW = metrics.vw < MIN_SQUEEZE_CENTER + metrics.panelW
      ? Math.min(metrics.panelW, Math.round(metrics.vw * 0.85))
      : metrics.panelW;
    const sheetW = Math.round(Math.min(metrics.contentMax, metrics.vw));
    const sheetX = Math.round(Math.max(0, (metrics.vw - sheetW) / 2));
    const panelX = side === "left" ? Math.max(0, sheetX) : Math.max(0, sheetX + sheetW - effPanelW);
    return { mode: st.mode || "push", side, open: false, sheetX, sheetW, shellShift: 0, panelX, panelW: effPanelW };
  }

  function swapAnimated() {
    cancelSwap();
    const metrics = readMetrics();
    const oldSide = st.side;
    const newSide = oldSide === "left" ? "right" : "left";
    const reduced = window.matchMedia("(prefers-reduced-motion: reduce)").matches;
    if (!st.open || reduced) {
      dispatch({ type: "SWAP" }, { forceSnap: true });
      return;
    }
    // Phase 1: animate closing into the current edge (sheet glides back, covering the panel).
    projectLayout(closedPose(metrics, oldSide), metrics, false);
    swapTimer = setTimeout(() => {
      swapTimer = null;
      const m2 = readMetrics();
      st = { ...st, side: newSide };
      try { localStorage.setItem(SIDE_KEY, newSide); } catch { /* private mode */ }
      // Park panel behind the opposite edge with zero visual flash while sheet covers it.
      projectLayout(closedPose(m2, newSide), m2, true);
      swapRaf = requestAnimationFrame(() => {
        swapRaf = 0;
        const m3 = readMetrics();
        const layout = computePanelLayout(m3.vw, st.side, true, m3.contentMax, m3.panelW);
        st = { side: layout.side, open: layout.open, mode: layout.mode };
        // Phase 2: animate opening out from under the new edge.
        projectLayout(layout, m3, false);
      });
    }, MOTION_MS);
  }

  /* Viewport freeze/settle sync (adapted from WHG useViewportSync.ts):
     ignore height-only resizes, snap immediately on zoom/coarse pointer, freeze width during
     fine-pointer desktop drag-resize and settle smoothly (or snap on mode change) after idle. */
  const finePointer = window.matchMedia("(pointer: fine)");
  let idleTimer = null;
  let settlingTimer = null;
  let reflowTimer = null;
  let frozen = false;
  let lastDpr = window.devicePixelRatio || 1;
  let lastInnerW = window.innerWidth;
  let lastClientW = root.clientWidth;
  let lastGutter = Math.max(0, window.innerWidth - root.clientWidth);

  function captureGutter() {
    if (root.clientWidth > 0 && window.innerWidth >= root.clientWidth) {
      lastGutter = window.innerWidth - root.clientWidth;
    }
  }

  function reflowNow() {
    if (frozen) {
      frozen = false;
      delete body.dataset.viewportFrozen;
      if (idleTimer) clearTimeout(idleTimer);
      idleTimer = null;
    }
    if (settlingTimer) clearTimeout(settlingTimer);
    settlingTimer = null;
    delete body.dataset.viewportSettling;
    body.dataset.resizing = "true";
    captureGutter();
    lastClientW = root.clientWidth;
    dispatch({ type: "VIEWPORT_SETTLED" }, { forceSnap: true });
    if (reflowTimer) clearTimeout(reflowTimer);
    reflowTimer = setTimeout(() => {
      if (!frozen) delete body.dataset.resizing;
    }, RESIZE_IDLE_MS);
  }

  function settle() {
    idleTimer = null;
    const currentGutter = Math.max(0, window.innerWidth - root.clientWidth);
    const nextVw = settledViewportWidth(root.clientWidth, lastGutter, currentGutter);
    const nextMetrics = readMetrics(nextVw);
    const probe = computePanelLayout(nextVw, st.side, st.open, nextMetrics.contentMax, nextMetrics.panelW);
    const mechanismChanged = st.mode !== null && ((st.mode === "push") !== (probe.mode === "push"));
    if (mechanismChanged) {
      reflowNow();
      return;
    }
    frozen = false;
    delete body.dataset.viewportFrozen;
    delete body.dataset.resizing;
    body.dataset.viewportSettling = "true";
    dispatch({ type: "VIEWPORT_SETTLED" }, { vw: nextVw, forceSnap: false });
    if (settlingTimer) clearTimeout(settlingTimer);
    settlingTimer = setTimeout(() => {
      settlingTimer = null;
      delete body.dataset.viewportSettling;
      captureGutter();
      lastClientW = root.clientWidth;
      dispatch({ type: "VIEWPORT_SETTLED" }, { forceSnap: true });
    }, MOTION_MS + 80);
  }

  function freeze() {
    cancelSwap();
    if (!frozen) {
      captureGutter();
      frozen = true;
      if (settlingTimer) clearTimeout(settlingTimer);
      settlingTimer = null;
      delete body.dataset.viewportSettling;
      body.dataset.viewportFrozen = "true";
    }
    body.dataset.resizing = "true";
    if (idleTimer) clearTimeout(idleTimer);
    idleTimer = setTimeout(settle, RESIZE_IDLE_MS);
  }

  function onResize() {
    const dpr = window.devicePixelRatio || 1;
    const width = window.innerWidth;
    const action = classifyResize({
      zoomed: dpr !== lastDpr,
      widthChanged: width !== lastInnerW,
      finePointer: finePointer.matches,
    });
    lastDpr = dpr;
    lastInnerW = width;
    if (action === "reflow") reflowNow();
    else if (action === "freeze") freeze();
    else schedulePanelBottom();
  }

  const ro = typeof ResizeObserver !== "undefined"
    ? new ResizeObserver(() => {
        schedulePanelBottom();
        if (frozen || body.dataset.viewportSettling) return;
        const cw = root.clientWidth;
        if (cw === lastClientW) return;
        lastClientW = cw;
        captureGutter();
        dispatch({ type: "VIEWPORT_SETTLED" }, { forceSnap: true });
      })
    : null;
  if (ro) {
    ro.observe(root);
    const belowEl = document.getElementById("below");
    if (belowEl) ro.observe(belowEl);
  }
  addEventListener("scroll", schedulePanelBottom, { passive: true });

  function onOutsideTap(e) {
    if (st.mode !== "push" || !st.open) return;
    e.preventDefault(); e.stopPropagation();
    dispatch({ type: "CLOSE", reason: "outside" });
  }
  document.getElementById("below").addEventListener("click", onOutsideTap, true);
  const footerEl = document.querySelector("#main > footer");
  if (footerEl) footerEl.addEventListener("click", onOutsideTap, true);

  document.getElementById("sidebar").addEventListener("click", (e) => {
    if (st.mode !== "push" || !st.open) return;
    if (e.target.closest("a[href]")) dispatch({ type: "CLOSE", reason: "button" });
  });

  function closeWithFocus(reason) {
    const wasOpen = st.open && st.mode !== "wide";
    dispatch({ type: "CLOSE", reason });
    if (wasOpen && !st.open) document.getElementById("burger")?.focus();
  }

  document.getElementById("burger").onclick = () => dispatch({ type: "TOGGLE" });
  document.getElementById("side-theme").onclick = cycleTheme;
  document.getElementById("side-lang").onclick = toggleLang;
  document.getElementById("side-swap").onclick = swapAnimated;
  document.getElementById("side-close").onclick = () => closeWithFocus("button");
  addEventListener("keydown", (e) => {
    if (e.key !== "Escape") return;
    if (window.DOTSKIT_TYPOGRAPHY?.isOpen()) {
      window.DOTSKIT_TYPOGRAPHY.close(true);
      return;
    }
    closeWithFocus("escape");
  });
  addEventListener("resize", onResize, { passive: true });

  window.SitePanel = {
    computePanelLayout,
    transitionPanel,
    classifyResize,
    settledViewportWidth,
    open: () => dispatch({ type: "OPEN" }),
    close: (reason = "button") => dispatch({ type: "CLOSE", reason }),
    swap: swapAnimated,
    state: () => ({ ...st }),
  };

  window.DOTSKIT_TYPOGRAPHY?.mount();
  applyTheme(document.documentElement.getAttribute("data-theme"));
  applyLang(document.documentElement.getAttribute("data-lang"));
  dispatch({ type: "INIT" }, { forceSnap: true });
  document.fonts.ready.then(() => document.documentElement.classList.remove("unlaid"));
}
