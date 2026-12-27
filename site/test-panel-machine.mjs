import assert from "node:assert/strict";
import { createRequire } from "node:module";

const require = createRequire(import.meta.url);
const {
  MIN_SQUEEZE_CENTER,
  classifyResize,
  settledViewportWidth,
  computePanelLayout,
  transitionPanel,
} = require("./panel.js");

const VIEWPORTS = [320, 360, 390, 480, 640, 700, 959, 960, 1000, 1100, 1239, 1240, 1280, 1440, 1559, 1560, 1600, 1920, 2560];
const SIDES = ["left", "right"];
const PANEL_W = 320;

function contentMaxFor(vw) {
  return vw >= 1600 ? 1240 : 920;
}

function assertGeometryInvariants(vw, side, requestedOpen, contentMax) {
  const layout = computePanelLayout(vw, side, requestedOpen, contentMax, PANEL_W);
  const tag = `vw=${vw} side=${side} reqOpen=${requestedOpen} max=${contentMax} -> ${JSON.stringify(layout)}`;

  assert.ok(layout.panelW > 0 && layout.panelW <= PANEL_W, `panelW range: ${tag}`);
  assert.ok(layout.sheetW > 0 && layout.sheetW <= vw, `sheetW fits viewport: ${tag}`);
  assert.ok(layout.panelX >= 0 && layout.panelX + layout.panelW <= vw, `panel inside viewport: ${tag}`);

  if (vw >= contentMax + PANEL_W) {
    assert.equal(layout.mode, "wide", `expected wide: ${tag}`);
    assert.equal(layout.open, true, `wide always open: ${tag}`);
  } else if (vw >= MIN_SQUEEZE_CENTER + PANEL_W) {
    assert.equal(layout.mode, "squeeze", `expected squeeze: ${tag}`);
    assert.equal(layout.open, Boolean(requestedOpen), `squeeze respects open: ${tag}`);
  } else {
    assert.equal(layout.mode, "push", `expected push: ${tag}`);
    assert.equal(layout.open, Boolean(requestedOpen), `push respects open: ${tag}`);
  }

  if (!layout.open) {
    assert.equal(layout.shellShift, 0, `closed has zero shift: ${tag}`);
    assert.ok(layout.sheetX >= 0 && layout.sheetX + layout.sheetW <= vw, `closed sheet inside viewport: ${tag}`);
    // Closed panel sits physically tucked behind the sheet edge, never sticking outside it.
    assert.ok(
      layout.panelX >= layout.sheetX && layout.panelX + layout.panelW <= layout.sheetX + layout.sheetW,
      `closed panel tucked behind sheet: ${tag}`,
    );
    return;
  }

  const sheetLeft = layout.sheetX + layout.shellShift;
  const sheetRight = sheetLeft + layout.sheetW;
  const panelLeft = layout.panelX;
  const panelRight = layout.panelX + layout.panelW;

  // DOCK-I1: 0px gap and 0px overlap between panel and sheet in EVERY open mode.
  if (side === "left") {
    assert.equal(panelRight, sheetLeft, `left panel flush against sheet left edge: ${tag}`);
  } else {
    assert.equal(panelLeft, sheetRight, `right panel flush against sheet right edge: ${tag}`);
  }

  if (layout.mode === "wide" || layout.mode === "squeeze") {
    assert.equal(layout.shellShift, 0, `wide/squeeze uses width+margin, zero transform shift: ${tag}`);
    assert.ok(sheetLeft >= 0 && sheetRight <= vw, `wide/squeeze sheet stays fully on-screen: ${tag}`);
    if (layout.mode === "wide") {
      assert.equal(layout.sheetW, contentMax, `wide sheet preserves full contentMax: ${tag}`);
    } else {
      assert.ok(layout.sheetW >= MIN_SQUEEZE_CENTER, `squeeze sheet >= MIN_SQUEEZE_CENTER: ${tag}`);
    }
  } else {
    // Push mode: sheet keeps full width vw and translates aside by exact panelW (no scrim, no overlap).
    assert.equal(layout.sheetW, vw, `push sheet keeps full vw: ${tag}`);
    assert.equal(layout.sheetX, 0, `push sheet starts at 0: ${tag}`);
    assert.equal(layout.shellShift, side === "left" ? layout.panelW : -layout.panelW, `push shift matches panelW: ${tag}`);
    assert.equal(panelLeft, side === "left" ? 0 : vw - layout.panelW, `push panel sits at viewport edge: ${tag}`);
  }
}

let geometryCases = 0;
for (const vw of VIEWPORTS) {
  const cmax = contentMaxFor(vw);
  for (const side of SIDES) {
    for (const open of [false, true]) {
      assertGeometryInvariants(vw, side, open, cmax);
      geometryCases++;
    }
  }
}

// FSM transition matrix across every mode and event.
let transitionCases = 0;
for (const side of SIDES) {
  // 1. Wide: INIT -> always open, CLOSE/TOGGLE are no-ops, SWAP preserves open & snaps.
  let envWide = { vw: 1440, contentMax: 920, panelW: PANEL_W };
  let res = transitionPanel({ side, open: false, mode: null }, { type: "INIT" }, envWide);
  assert.equal(res.state.mode, "wide");
  assert.equal(res.state.open, true);
  assert.equal(res.snap, true);
  transitionCases++;

  for (const reason of ["button", "escape", "outside"]) {
    res = transitionPanel(res.state, { type: "CLOSE", reason }, envWide);
    assert.equal(res.state.open, true, `wide ignores CLOSE(${reason})`);
    transitionCases++;
  }
  res = transitionPanel(res.state, { type: "TOGGLE" }, envWide);
  assert.equal(res.state.open, true, "wide ignores TOGGLE");
  transitionCases++;

  res = transitionPanel(res.state, { type: "SWAP" }, envWide);
  assert.equal(res.state.side, side === "left" ? "right" : "left");
  assert.equal(res.state.open, true);
  assert.equal(res.snap, true);
  transitionCases++;

  // 2. Crossing wide -> squeeze keeps the panel open (WHG DOCK-T5) and glides smoothly (same width+margin mechanism).
  let envSqueeze = { vw: 1000, contentMax: 920, panelW: PANEL_W };
  res = transitionPanel(res.state, { type: "VIEWPORT_SETTLED" }, envSqueeze);
  assert.equal(res.state.mode, "squeeze");
  assert.equal(res.state.open, true);
  assert.equal(res.snap, false);
  transitionCases++;

  // 3. Squeeze: outside click does NOT close (DOCK-T4), Escape/button DO close, OPEN reopens.
  res = transitionPanel(res.state, { type: "CLOSE", reason: "outside" }, envSqueeze);
  assert.equal(res.state.open, true, "squeeze keeps panel open on outside click");
  transitionCases++;

  res = transitionPanel(res.state, { type: "CLOSE", reason: "escape" }, envSqueeze);
  assert.equal(res.state.open, false, "squeeze closes on Escape");
  transitionCases++;

  res = transitionPanel(res.state, { type: "OPEN" }, envSqueeze);
  assert.equal(res.state.open, true, "squeeze reopens on OPEN");
  transitionCases++;

  // 4. Crossing squeeze -> push keeps open state and snaps atomically (mechanism switch margin -> transform).
  let envPush = { vw: 390, contentMax: 920, panelW: PANEL_W };
  res = transitionPanel(res.state, { type: "VIEWPORT_SETTLED" }, envPush);
  assert.equal(res.state.mode, "push");
  assert.equal(res.state.open, true);
  assert.equal(res.snap, true);
  assert.equal(res.layout.shellShift, res.state.side === "left" ? PANEL_W : -PANEL_W);
  transitionCases++;

  res = transitionPanel(res.state, { type: "CLOSE", reason: "outside" }, envPush);
  assert.equal(res.state.open, false, "push closes on outside tap");
  transitionCases++;

  // Staying closed when resizing push -> squeeze preserves user's closed choice.
  res = transitionPanel(res.state, { type: "VIEWPORT_SETTLED" }, envSqueeze);
  assert.equal(res.state.mode, "squeeze");
  assert.equal(res.state.open, false, "push(closed) -> squeeze stays closed");
  assert.equal(res.snap, true);
  transitionCases++;

  // Expanding to wide always docks open.
  res = transitionPanel(res.state, { type: "VIEWPORT_SETTLED" }, envWide);
  assert.equal(res.state.mode, "wide");
  assert.equal(res.state.open, true);
  assert.equal(res.snap, false);
  transitionCases++;

  // 5. High-res 1920 -> 1250 shrink across @media (min-width: 1600px) boundary keeps wide cleanly.
  let env2k = { vw: 1920, contentMax: 1240, panelW: PANEL_W };
  res = transitionPanel({ side, open: true, mode: null }, { type: "INIT" }, env2k);
  assert.equal(res.layout.mode, "wide");
  assert.equal(res.layout.sheetW, 1240);
  res = transitionPanel(res.state, { type: "VIEWPORT_SETTLED" }, { vw: 1250, contentMax: 920, panelW: PANEL_W });
  assert.equal(res.layout.mode, "wide");
  assert.equal(res.layout.sheetW, 920);
  transitionCases += 2;
}

// classifyResize + settledViewportWidth checks.
assert.equal(classifyResize({ zoomed: false, widthChanged: false, finePointer: true }), "ignore");
assert.equal(classifyResize({ zoomed: false, widthChanged: false, finePointer: false }), "ignore");
assert.equal(classifyResize({ zoomed: true, widthChanged: false, finePointer: true }), "reflow");
assert.equal(classifyResize({ zoomed: true, widthChanged: true, finePointer: true }), "reflow");
assert.equal(classifyResize({ zoomed: false, widthChanged: true, finePointer: false }), "reflow");
assert.equal(classifyResize({ zoomed: false, widthChanged: true, finePointer: true }), "freeze");
assert.equal(settledViewportWidth(1200, 15, 0), 1185);
assert.equal(settledViewportWidth(1185, 15, 15), 1185);
assert.equal(settledViewportWidth(1200, 0, 0), 1200);

console.log(`panel-machine OK: ${geometryCases} geometry states, ${transitionCases} FSM transitions, 9 resize checks passed.`);
