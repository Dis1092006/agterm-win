// The JS half of the agterm terminal bridge, v2: ONE page hosts MANY xterm.js panes keyed by
// paneId (see XtermPage.cs, the C# half). Protocol:
//   host → page  (PostWebMessageAsJson):  {type:'output', paneId, data:<base64 VT bytes>}
//                                         {type:'options', paneId, fontSize?}
//                                         {type:'replay', paneId, cols, rows, segments:[{cols, rows, data}]} recorded output
//   page → host  (chrome.webview.postMessage): {type:'ready'}                    page boot, once
//                                              {type:'data', paneId, data}       user keystrokes
//                                              {type:'binary', paneId, data}
//                                              {type:'userKeystroke', paneId, code, key, ctrl, alt, shift, meta}
//                                              {type:'resize', paneId, cols, rows}
//                                              {type:'title', paneId, title}     OSC 0/1/2
//                                              {type:'cwd', paneId, uri}         OSC 7 / OSC 9;9
//                                              {type:'replayedCwds', paneId, uris}  every directory report of a replay, the last one last
//                                              {type:'chord', paneId, generation, ctrl, alt, shift, key}
//                                              {type:'customHotkey', paneId, generation, customCommandId, ctrl, alt, shift, key}
//                                              {type:'builtinSequence', paneId, generation, action} a finished leader sequence
//                                                of a built-in action, named as in keymap.conf
//                                              {type:'pasteRequested', paneId}   right-click paste
//                                              {type:'layoutStep', paneId, generation, step:'convert'|'revert', textBeforeCursor, lineWrapped}
//                                                instead of 'chord' for a key of the manifest's layoutChords, and
//                                                instead of 'builtinSequence' for a sequence with a layoutStep
//                                              {type:'pasted', paneId}            before the data of every paste
//                                              {type:'bufferChanged', paneId, alternate}
//                                              {type:'terminalLink', paneId, url, allowPathFallback, browser} Ctrl+click,
//                                                host-validated; browser is true for Ctrl+Shift+click
//                                              {type:'switcher', paneId?, key}   Ctrl-Tab switcher: key is
//                                                tab|reverseTab|escape|controlReleased
//                                              {type:'textFieldFocus', focused} the search box or a question's field
//                                                took the page focus from the terminal, or lost it
//                                              {type:'dashboardHighlight'|'dashboardActivate', controlRef}
//                                              {type:'dashboardClose'}
//                                              {type:'hudMetrics', paneId, fontSize, cellWidth, cellHeight, session:{width,height}, left?, right?, pane?}
//   host-invoked (ExecuteScriptAsync, result = JSON): agterm.openPane(paneId, {fontSize, theme, readlineMarker, hidden}) → {cols,rows},
//     agterm.showPane(paneId), agterm.closePane(paneId), agterm.applyLayout(layout), and the per-pane reads/writes:
//     text/selection/selectAll/serialize/serializeForRestore/fit/search/searchClose/paste/setFontSize/getFontSize/focus —
//     each takes paneId first; every call on an unknown paneId returns null. Page-global:
//     agterm.setHotkeyManifest({generation,leaderTimeoutMs,repeatTimeoutMs?,builtinSingles,
//       customBindings:[{commandId,chords,repeats?}],
//       builtinSequences:[{action,chords,layoutStep?,repeats?}],zoomPassthroughSingles,dashboardPassthroughSingles,
//       layoutChords:[{ctrl,alt,shift,key,step}]}) — atomic hotkey table.
//     agterm.setChords([{ctrl,alt,shift,key}]) — compatibility built-in-only hotkey table.
//     agterm.setSwitcherActive(bool): whether the window's Ctrl-Tab switch is still in progress.
//     agterm.applyRendererSettings(settings), agterm.getRendererSettings(paneId),
//     agterm.applyPaneThemes({paneId: theme|null}): a pane's own colors (a workspace theme); null
//       returns the pane to the page settings, and panes not named keep their assignment.
//     agterm.applyPaneBackgrounds({paneId: {kind:'color'|'image'|'text', color, image, text, opacity,
//       size, position, repeat}|null}): the session background drawn under a pane; null removes it,
//       and panes not named keep theirs.
//     agterm.setTerminalBackground(color|null): the page, split gap and empty layout background
//       (the selected session's workspace theme); null returns to the page settings' background.
//     agterm.setSessionBackdrop(bool): the window floats a panel over the session, so every pane is muted.
//     agterm.getRendererCapabilities(paneId).
//     agterm.applyHud(payload|null): the session.hud panel, drawn as the host sized it.
//     layout schema:
//       {type:'single', generation, paneId, title} |
//       {type:'empty', generation} |
//       {type:'zoomed', generation, paneId} |
//       {type:'split', generation, leftPaneId, rightPaneId, ratio, focusedPaneId} |
//       {type:'dashboard', generation, cells:[{paneId,controlRef}], highlightedControlRef, fontSize?} |
//       {type:'layered', generation,
//          base:{type:'single', paneId} | {type:'split', leftPaneId, rightPaneId, ratio, focusedPaneId},
//          layer:{paneId, sizePercent?, width?, height?, backgroundColor?}}.
//          width/height (positive integer CSS px, only beside sizePercent) replace the percent on
//          their axis, capped at 80% of the panes area.
//     applyLayout rejects stale generations (< highest accepted) with false and does no DOM changes.
// The FIRST opened pane is shown automatically; window resizes refit all visible panes.
"use strict";

const panes = new Map(); // paneId → {term, fitAddon, searchAddon, serializeAddon, lastSearch, el, webgl2Available, webglAddonAvailable, rendererBackend, webglAddon?}
let visiblePaneId = null;
let visibleLayout = { type: "empty", paneIds: [] };
let sessionBackdropMuted = false;
let programmaticFocusPaneId = null;
let highestAcceptedLayoutGeneration = null;
let interceptChords = []; // [{ctrl, alt, shift, key}] — hotkeys the HOST owns; see 'chords' below
let hotkeyGeneration = 0;
let layoutChords = []; // [{ctrl, alt, shift, key, step}] — the builtin chords that run a layout step
// a Ctrl-Tab switch in progress: assumed from the page's own Ctrl+Tab, cleared by the Ctrl release or
// by the host (a switch that did not begin, or one that ended in the window)
let switcherActive = false;
let customHotkeyBindings = []; // [{commandId, chords, repeats}] and the builtin leader sequences, [{action, layoutStep, chords, repeats}]
let zoomPassthroughChords = [];
let dashboardPassthroughChords = [];
let armedCustomChords = [];
let customLeaderTimer = null; // of the armed leader or of the repeat window: only one of them is open
let customLeaderTimeoutMs = 1500;
// a fired --repeat sequence leaves its prefix here, so the last chord of any --repeat sequence under it
// fires again alone. The window times out only after the release of that key: the first autorepeat of a
// held key can come later than the timeout.
let repeatPrefix = null;
let repeatTimeoutMs = 500;
let heldRepeatKey = null;
// the keys whose press a leader, a sequence or a custom chord took, until their release
const consumedKeys = new Set();
// the keys whose fresh press a built-in chord or the session switcher took, until their release. Unlike
// consumedKeys, their repeats still reach the handler, because a held chord steps again (upstream #1343)
const chordKeys = new Set();
const container = document.getElementById("panes");
const searchBarEl = document.getElementById("search-bar");
const searchInputEl = document.getElementById("search-input");
const searchStatusEl = document.getElementById("search-status");
const searchPreviousEl = document.getElementById("search-previous");
const searchNextEl = document.getElementById("search-next");
const searchCloseEl = document.getElementById("search-close");
const SPLIT_MIN_RATIO = 0.05;
const SPLIT_MAX_RATIO = 0.95;
const SPLIT_DIVIDER_WIDTH_PX = 4;
// ConPTY answers every size change with a repaint of the whole screen. A repaint for more rows than the
// terminal still has scrolls it, and the top lines go to the scrollback once more, so a drag leaves this
// long between two sizes.
const LIVE_FIT_INTERVAL_MS = 100;
const OVERLAY_CATCHER_Z_INDEX = 10;
const OVERLAY_LAYER_Z_INDEX = 20;
// HudLayout.MaxSizePercent: the most of the panes area a point-sized layer axis takes
const OVERLAY_POINT_MAX_PERCENT = 80;
const HEX_COLOR_RE = /^#[0-9a-fA-F]{6}$/;
const HEX_DIGITS_RE = /^[0-9a-fA-F]{6}$/;
// HudLayout's panel constants in AgTerm.Core: the page draws the box the store measured
const HUD_PADDING_WIDTH_PX = 8;
const HUD_PADDING_HEIGHT_PX = 6;
const HUD_FRAME_COLUMNS = 2;
const HUD_FRAME_ROWS = 1;
const HUD_EDGE_MARGIN = 0.1;
const HUD_BORDER = "1px solid rgba(255, 255, 255, 0.3)";
const HUD_CORNER_RADIUS_PX = 8;
const HUD_BANDS = Object.freeze({ top: -1, left: -1, center: 0, bottom: 1, right: 1 });

let splitDividerEl = null;
let splitDragState = null;
let liveFitTimer = null;
let lastLiveFitAt = -Infinity;
let overlayCatcherEl = null;
let dashboardActivationTimer = null;
let askLayerEl = null;
let askResizeObserver = null;
let askState = null; // { askId, paneId, coveredPaneIds, releasedLayerPaneId, payload }
let hudLayerEl = null;
let hudState = null; // { revision, payload }
let hudSpinnerTimer = null;
let hudSpinnerFrame = 0;
let hudProbeEl = null;
let hudRefreshQueued = false;
let lastHudMetricsKey = null;
let lastPaneRectsKey = null;

function searchDecorations() {
  return {
    matchOverviewRuler: "#888888",
    activeMatchColorOverviewRuler: "#ffffff",
  };
}

function searchOptions(incremental = false) {
  return {
    caseSensitive: true,
    incremental,
    decorations: searchDecorations(),
  };
}

let textFieldFocused = false;

// xterm types into a textarea of its own, which is the terminal and not a text field. The browser sends no
// focus event when a field is hidden or removed, or while the page itself is in the background, so the code
// that moves the focus also calls this.
function reportTextFieldFocus() {
  const el = document.activeElement;
  const focused =
    el !== null &&
    el.matches("input, textarea") &&
    !el.classList.contains("xterm-helper-textarea") &&
    el.checkVisibility();
  if (focused === textFieldFocused) return;
  textFieldFocused = focused;
  post({ type: "textFieldFocus", focused });
}

document.addEventListener("focusin", reportTextFieldFocus);
// during focusout the active element is the body even when the focus moves to another field
document.addEventListener("focusout", () => setTimeout(reportTextFieldFocus, 0));

function openSearch(paneId, needle, displayText, focusInput = true) {
  const pane = panes.get(paneId);
  if (!pane || !searchBarEl || !searchInputEl || !searchStatusEl) return false;
  if (searchBarEl.parentElement !== pane.el) pane.el.appendChild(searchBarEl);
  searchBarEl.dataset.paneId = paneId;
  searchInputEl.value = typeof needle === "string" ? needle : "";
  searchStatusEl.textContent =
    typeof displayText === "string" ? displayText : "";
  searchBarEl.hidden = false;
  if (focusInput) {
    searchInputEl.focus();
    searchInputEl.select();
  }
  reportTextFieldFocus();
  return true;
}

function closeSearch(paneId, restoreFocus) {
  if (
    !searchBarEl ||
    searchBarEl.hidden ||
    searchBarEl.dataset.paneId !== paneId
  )
    return false;
  const pane = panes.get(paneId);
  if (pane) {
    pane.searchAddon.clearDecorations();
    pane.term.clearSelection();
    pane.lastSearch = { index: -1, count: 0 };
    pane.appliedSearch = { needle: "", selected: null };
  }
  searchBarEl.hidden = true;
  delete searchBarEl.dataset.paneId;
  if (restoreFocus) {
    const target = visibleFocusedPaneId();
    if (target) focusPane(target, false);
  }
  reportTextFieldFocus();
  return true;
}

function runSearchFromBar(direction, queryOnly) {
  if (!searchBarEl || searchBarEl.hidden || !searchInputEl) return false;
  const paneId = searchBarEl.dataset.paneId;
  const pane = panes.get(paneId);
  if (!pane) return false;
  const needle = searchInputEl.value;
  if (needle.length === 0) {
    pane.searchAddon.clearDecorations();
    pane.term.clearSelection();
    pane.lastSearch = { index: -1, count: 0 };
    pane.appliedSearch = { needle: "", selected: null };
    post({ type: "searchUpdated", paneId, needle, count: 0, selected: null });
    return true;
  }
  const opts = searchOptions(queryOnly);
  const found =
    direction === "prev"
      ? pane.searchAddon.findPrevious(needle, opts)
      : pane.searchAddon.findNext(needle, opts);
  const selected =
    !queryOnly && found && pane.lastSearch.index >= 0
      ? pane.lastSearch.index + 1
      : null;
  pane.appliedSearch = { needle, selected };
  post({
    type: "searchUpdated",
    paneId,
    needle,
    count: pane.lastSearch.count,
    selected,
  });
  return true;
}

function applySearch(state) {
  if (!state || typeof state.paneId !== "string") return false;
  const pane = panes.get(state.paneId);
  if (!pane) return false;
  const needle = typeof state.needle === "string" ? state.needle : "";
  const selected =
    Number.isInteger(state.selected) && state.selected > 0
      ? state.selected
      : null;
  const previous = pane.appliedSearch;

  if (needle !== previous.needle) {
    if (needle.length === 0) {
      pane.searchAddon.clearDecorations();
      pane.term.clearSelection();
      pane.lastSearch = { index: -1, count: 0 };
    } else {
      pane.searchAddon.findNext(needle, searchOptions(true));
    }
    pane.appliedSearch = { needle, selected: null };
  }

  if (needle.length > 0 && selected !== pane.appliedSearch.selected) {
    const count = pane.lastSearch.count;
    const current = pane.appliedSearch.selected;
    if (selected === null) {
      // The incremental query already highlights the first hit; model selection remains unset
      // until an explicit next/previous command.
    } else if (current === null && selected === 1) {
      // The addon's incremental query is already on the first hit.
    } else if (current === null && count > 0 && selected === count) {
      pane.searchAddon.findPrevious(needle, searchOptions());
    } else if (
      current !== null &&
      count > 0 &&
      selected === (current % count) + 1
    ) {
      pane.searchAddon.findNext(needle, searchOptions());
    } else if (
      current !== null &&
      count > 0 &&
      selected === (current <= 1 ? count : current - 1)
    ) {
      pane.searchAddon.findPrevious(needle, searchOptions());
    } else {
      pane.searchAddon.findNext(needle, searchOptions(true));
      for (let index = 1; index < selected; index += 1)
        pane.searchAddon.findNext(needle, searchOptions());
    }
    pane.appliedSearch = { needle, selected };
  }

  return openSearch(
    state.paneId,
    needle,
    typeof state.displayText === "string" ? state.displayText : "",
    state.focusInput === true,
  );
}

function hideSearch(state) {
  if (!state || !searchBarEl) return false;
  const displayedOwnerPaneId = searchBarEl.dataset.paneId;
  if (typeof state.clearOwnerPaneId === "string") {
    const owner = panes.get(state.clearOwnerPaneId);
    if (owner) {
      owner.searchAddon.clearDecorations();
      owner.term.clearSelection();
      owner.lastSearch = { index: -1, count: 0 };
      owner.appliedSearch = { needle: "", selected: null };
    }
  }
  const shouldHide =
    typeof state.clearOwnerPaneId !== "string" ||
    displayedOwnerPaneId === state.clearOwnerPaneId;
  if (shouldHide) {
    searchBarEl.hidden = true;
    delete searchBarEl.dataset.paneId;
    if (typeof state.restorePaneId === "string")
      focusPane(state.restorePaneId, false);
  }
  return true;
}

function getSearchState(paneId) {
  const pane = panes.get(paneId);
  if (!pane) return null;
  return {
    needle: pane.appliedSearch.needle,
    count: pane.lastSearch.count,
    selected: pane.appliedSearch.selected,
  };
}

const DEFAULT_RENDERER_SETTINGS = Object.freeze({
  fontFamily: "Cascadia Mono, Consolas, monospace",
  fontSize: 14,
  foregroundColor: "#CCCCCC",
  backgroundColor: "#0C0C0C",
  cursorColor: "#FFFFFF",
  selectionBackgroundColor: "#FFFFFF40",
  cursorTextColor: null,
  selectionForegroundColor: null,
  backgroundOpacity: 1,
  backgroundBlur: 0,
  cursorBlink: true,
  cursorBlinkProgramControlled: true,
  cursorStyle: "block",
  scrollSensitivity: 3,
  scrollback: 10000,
  rightClickPaste: true,
  copyOnSelect: "selection",
  screenReaderMode: false,
  ansiColors: null,
  preservePaneFontSizes: false,
  inactivePaneMuteOpacity: 0,
});

const ANSI_THEME_KEYS = Object.freeze([
  "black",
  "red",
  "green",
  "yellow",
  "blue",
  "magenta",
  "cyan",
  "white",
  "brightBlack",
  "brightRed",
  "brightGreen",
  "brightYellow",
  "brightBlue",
  "brightMagenta",
  "brightCyan",
  "brightWhite",
]);

let rendererSettings = { ...DEFAULT_RENDERER_SETTINGS };

// ConPTY repaints the whole screen for a new size. With the backend named, a taller pane gets
// blank rows; without it xterm.js pulls rows back from the scrollback, and the repaint covers
// them. The build decides reflow: xterm.js turns it off for ConPTY before build 21376.
const WINDOWS_PTY = windowsPtyFrom(new URLSearchParams(location.search).get("conptyBuild"));

function windowsPtyFrom(build) {
  const buildNumber = Number.parseInt(build ?? "", 10);
  return buildNumber > 0 ? { backend: "conpty", buildNumber } : { backend: "conpty" };
}

// the renderer settings a pane's own theme replaces; font, opacity, cursor and scroll stay global
const PANE_THEME_KEYS = Object.freeze([
  "foregroundColor",
  "backgroundColor",
  "cursorColor",
  "cursorTextColor",
  "selectionBackgroundColor",
  "selectionForegroundColor",
  "ansiColors",
]);

let terminalBackgroundColor = null;

function clampNumber(value, min, max) {
  return Math.min(max, Math.max(min, value));
}

function getVisiblePaneIds() {
  if (!visibleLayout || !Array.isArray(visibleLayout.paneIds)) return [];
  return visibleLayout.paneIds;
}

function scrollInactiveAt(xFraction, yFraction, wheelDelta) {
  const element = document.elementFromPoint(xFraction * innerWidth, yFraction * innerHeight);
  const paneId = element?.closest(".pane")?.dataset.paneId;
  if (!getVisiblePaneIds().includes(paneId)) return;
  const pane = panes.get(paneId);
  const amount = (pane.inactiveScrollRemainder ?? 0)
    - wheelDelta / 120 * pane.term.options.scrollSensitivity;
  const lines = Math.trunc(amount);
  pane.inactiveScrollRemainder = amount - lines;
  if (lines !== 0) pane.term.scrollLines(lines);
}

function emitPaneFocus(paneId) {
  if (!panes.has(paneId)) return;
  post({ type: "paneFocus", paneId });
  if (visibleLayout && visibleLayout.type === "split") {
    visibleLayout.focusedPaneId = paneId;
    refreshPaneWashes();
  }
}

function terminalHasKeyboardFocus(paneId) {
  const pane = panes.get(paneId);
  return !externalInputOwner && document.hasFocus() &&
    getVisiblePaneIds().includes(paneId) &&
    pane?.term.textarea === document.activeElement;
}

function reportTerminalFocus() {
  for (const paneId of getVisiblePaneIds()) {
    if (terminalHasKeyboardFocus(paneId)) {
      post({ type: "terminalFocused", paneId });
      return;
    }
  }
}

window.addEventListener("focus", reportTerminalFocus);

function focusPane(paneId, emitEvent) {
  if (externalInputOwner) return false;
  const pane = panes.get(paneId);
  if (!pane) return false;
  if (askCovers(paneId)) {
    focusAskLayer();
    if (emitEvent) emitPaneFocus(paneId);
    return true;
  }
  programmaticFocusPaneId = paneId;
  try {
    pane.term.focus();
  } finally {
    programmaticFocusPaneId = null;
  }
  reportTextFieldFocus();
  if (emitEvent) emitPaneFocus(paneId);
  return true;
}

function setVisibleLayout(nextLayout) {
  visibleLayout = nextLayout;
  const paneIds = getVisiblePaneIds();
  visiblePaneId = paneIds.length > 0 ? paneIds[0] : null;
  refreshPaneWashes();
  // the empty page and the dashboard fit no session pane, so no HUD refresh reports their rects
  queueMicrotask(reportPaneRects);
}

// The panes to mute (upstream paneDim and backdropWash): everything under a floating panel, or else
// the pane of a split that is not focused.
function mutedPaneIds() {
  const layout = visibleLayout;
  if (layout.type === "layered") {
    if (layout.sizePercent !== null) return layout.base.paneIds;
    return sessionBackdropMuted ? [layout.layerPaneId] : [];
  }
  if (layout.type !== "single" && layout.type !== "split") return [];
  if (sessionBackdropMuted) return getVisiblePaneIds();
  return layout.type === "split"
    ? getVisiblePaneIds().filter((paneId) => paneId !== layout.focusedPaneId)
    : [];
}

// The wash has the color of the pane's own background, so only the text fades.
function refreshPaneWashes() {
  const opacity = rendererSettings.inactivePaneMuteOpacity;
  const muted = opacity > 0 ? mutedPaneIds() : [];
  for (const [paneId, pane] of panes) {
    const shown = muted.includes(paneId);
    pane.washEl.style.display = shown ? "block" : "none";
    if (!shown) continue;
    pane.washEl.style.opacity = String(opacity);
    pane.washEl.style.backgroundColor =
      pane.watermark?.kind === "color"
        ? pane.watermark.color
        : paneSettings(pane, rendererSettings).backgroundColor;
  }
  if (splitDividerEl)
    splitDividerEl.style.opacity = muted.length > 1 ? String(1 - opacity) : "";
}

function setSessionBackdrop(muted) {
  sessionBackdropMuted = muted === true;
  refreshPaneWashes();
}

function visibleFocusedPaneId() {
  if (!visibleLayout) return null;
  if (visibleLayout.type === "single" || visibleLayout.type === "zoomed")
    return visibleLayout.paneId;
  if (visibleLayout.type === "split") return visibleLayout.focusedPaneId;
  if (visibleLayout.type === "layered") return visibleLayout.layerPaneId;
  if (visibleLayout.type === "dashboard")
    return visibleLayout.highlightedPaneId;
  return null;
}

function hideAllPanes() {
  for (const [, pane] of panes) pane.el.style.display = "none";
}

function stopSplitDrag(postResize) {
  if (!splitDragState || !splitDragState.active) {
    splitDragState = null;
    return;
  }

  const state = splitDragState;
  splitDragState = null;

  if (
    splitDividerEl &&
    typeof splitDividerEl.releasePointerCapture === "function"
  ) {
    try {
      if (splitDividerEl.hasPointerCapture(state.pointerId))
        splitDividerEl.releasePointerCapture(state.pointerId);
    } catch {
      // Ignore pointer capture release failures.
    }
  }

  window.removeEventListener("pointermove", onSplitDragPointerMove);
  window.removeEventListener("pointerup", onSplitDragPointerUp);
  window.removeEventListener("pointercancel", onSplitDragPointerCancel);

  if (postResize) {
    fitAndReportPaneIds([state.leftPaneId, state.rightPaneId]);
    post({
      type: "splitResize",
      leftPaneId: state.leftPaneId,
      rightPaneId: state.rightPaneId,
      ratio: state.ratio,
    });
  }
}

function removeSplitDivider() {
  stopSplitDrag(false);
  if (splitDividerEl) {
    splitDividerEl.removeEventListener(
      "pointerdown",
      onSplitDividerPointerDown,
    );
    splitDividerEl.remove();
    splitDividerEl = null;
  }
}

function clearSplitPresentation() {
  cancelLiveFit();
  removeSplitDivider();
  container.style.display = "";
  container.style.gridTemplateColumns = "";
  container.style.gridTemplateRows = "";
}

function clearDashboardPresentation() {
  if (dashboardActivationTimer !== null) {
    clearTimeout(dashboardActivationTimer);
    dashboardActivationTimer = null;
  }
  container.classList.remove("dashboard-layout");
  container.style.gridTemplateColumns = "";
  container.style.gridTemplateRows = "";
  for (const [, pane] of panes) {
    if (typeof pane.sessionFontSize === "number")
      pane.term.options.fontSize = pane.sessionFontSize;
    pane.el.classList.remove("dashboard-cell", "dashboard-highlighted");
    delete pane.el.dataset.dashboardControlRef;
    pane.el.style.gridColumn = "";
    pane.el.style.gridRow = "";
  }
}

function removeOverlayCatcher() {
  if (!overlayCatcherEl) return;
  overlayCatcherEl.removeEventListener(
    "pointerdown",
    onOverlayCatcherPointerDown,
  );
  overlayCatcherEl.removeEventListener("click", onOverlayCatcherClick);
  overlayCatcherEl.remove();
  overlayCatcherEl = null;
}

function clearPaneOverlayStyles(pane) {
  if (pane.overlayBackgroundColor !== null) {
    pane.overlayBackgroundColor = null;
    applyRendererSettingsToPane(pane, rendererSettings);
  }
  pane.el.classList.remove("overlay-base-pane", "overlay-layer-pane");
  pane.el.style.position = "";
  pane.el.style.inset = "";
  pane.el.style.top = "";
  pane.el.style.left = "";
  pane.el.style.transform = "";
  pane.el.style.width = "";
  pane.el.style.height = "";
  pane.el.style.zIndex = "";
  pane.el.style.background = "";
  pane.el.style.borderRadius = "";
  pane.el.style.boxShadow = "";
  pane.el.style.border = "";
  pane.el.style.pointerEvents = "";
  pane.el.style.visibility = "";
}

function clearLayeredPresentationStyles() {
  removeOverlayCatcher();
  container.classList.remove("layered-layout");
  container.style.position = "";
  for (const [, pane] of panes) clearPaneOverlayStyles(pane);
}

function onOverlayCatcherPointerDown(ev) {
  if (!visibleLayout || visibleLayout.type !== "layered") return;
  if (ev.preventDefault) ev.preventDefault();
  if (ev.stopPropagation) ev.stopPropagation();
  focusPane(visibleLayout.layerPaneId, false);
}

function onOverlayCatcherClick(ev) {
  if (!visibleLayout || visibleLayout.type !== "layered") return;
  if (ev.preventDefault) ev.preventDefault();
  if (ev.stopPropagation) ev.stopPropagation();
  focusPane(visibleLayout.layerPaneId, true);
}

function ensureOverlayCatcher() {
  if (!overlayCatcherEl) {
    const catcher = document.createElement("div");
    catcher.className = "overlay-catcher";
    catcher.addEventListener("pointerdown", onOverlayCatcherPointerDown);
    catcher.addEventListener("click", onOverlayCatcherClick);
    overlayCatcherEl = catcher;
  }

  if (overlayCatcherEl.parentElement !== container)
    container.appendChild(overlayCatcherEl);

  overlayCatcherEl.style.display = "block";
  overlayCatcherEl.style.position = "absolute";
  overlayCatcherEl.style.inset = "0";
  overlayCatcherEl.style.zIndex = String(OVERLAY_CATCHER_Z_INDEX);
  overlayCatcherEl.style.pointerEvents = "auto";
  overlayCatcherEl.style.background = "transparent";

  return overlayCatcherEl;
}

function hasOnlyKeys(value, keys) {
  if (!value || typeof value !== "object" || Array.isArray(value)) return false;
  const allowed = new Set(keys);
  for (const key of Object.keys(value)) {
    if (!allowed.has(key)) return false;
  }
  return true;
}

function normalizeKnownPaneId(value) {
  if (typeof value !== "string") return null;
  const paneId = value.trim();
  if (paneId.length === 0) return null;
  if (!panes.has(paneId)) return null;
  return paneId;
}

function validateLayeredBaseLayout(baseLayout) {
  if (
    !hasOnlyKeys(baseLayout, [
      "type",
      "paneId",
      "leftPaneId",
      "rightPaneId",
      "ratio",
      "focusedPaneId",
      "axis",
    ])
  ) {
    return null;
  }

  if (typeof baseLayout.type !== "string") return null;

  if (baseLayout.type === "empty") {
    if (!hasOnlyKeys(baseLayout, ["type"])) return null;
    return { type: "empty", paneIds: [] };
  }

  if (baseLayout.type === "single") {
    if (!hasOnlyKeys(baseLayout, ["type", "paneId"])) return null;
    const paneId = normalizeKnownPaneId(baseLayout.paneId);
    if (!paneId) return null;
    return { type: "single", paneIds: [paneId], paneId };
  }

  if (baseLayout.type === "split") {
    if (
      !hasOnlyKeys(baseLayout, [
        "type",
        "leftPaneId",
        "rightPaneId",
        "ratio",
        "focusedPaneId",
        "axis",
      ])
    ) {
      return null;
    }

    const validSplitLayout = validateSplitLayout(baseLayout);
    if (!validSplitLayout) return null;
    return {
      type: "split",
      paneIds: [validSplitLayout.leftPaneId, validSplitLayout.rightPaneId],
      split: validSplitLayout,
    };
  }

  return null;
}

function validateLayeredLayout(layout) {
  if (!hasOnlyKeys(layout, ["type", "generation", "base", "layer"]))
    return null;

  const base = validateLayeredBaseLayout(layout.base);
  if (!base) return null;

  if (!hasOnlyKeys(layout.layer, ["paneId", "sizePercent", "width", "height", "backgroundColor"]))
    return null;

  const layerPaneId = normalizeKnownPaneId(layout.layer.paneId);
  if (!layerPaneId) return null;
  if (base.paneIds.includes(layerPaneId)) return null;

  let sizePercent = null;
  if (
    layout.layer.sizePercent !== undefined &&
    layout.layer.sizePercent !== null
  ) {
    if (
      typeof layout.layer.sizePercent !== "number" ||
      !Number.isFinite(layout.layer.sizePercent) ||
      !Number.isInteger(layout.layer.sizePercent)
    ) {
      return null;
    }

    if (layout.layer.sizePercent < 1 || layout.layer.sizePercent > 100)
      return null;
    sizePercent = layout.layer.sizePercent;
  }

  // point axes size a floating layer in CSS px; a full layer has none
  const width = layerPointSize(layout.layer.width);
  const height = layerPointSize(layout.layer.height);
  if (width === undefined || height === undefined) return null;
  if ((width !== null || height !== null) && sizePercent === null) return null;

  let backgroundColor = null;
  if (
    layout.layer.backgroundColor !== undefined &&
    layout.layer.backgroundColor !== null
  ) {
    if (typeof layout.layer.backgroundColor !== "string") return null;
    if (!HEX_COLOR_RE.test(layout.layer.backgroundColor)) return null;
    backgroundColor = layout.layer.backgroundColor;
  }

  return {
    base,
    layerPaneId,
    sizePercent,
    width,
    height,
    backgroundColor,
  };
}

// null when absent, undefined when invalid, else a positive integer
function layerPointSize(value) {
  if (value === undefined || value === null) return null;
  if (typeof value !== "number" || !Number.isInteger(value) || value < 1)
    return undefined;
  return value;
}

function applyLayeredPresentation(validLayered, shouldFocusLayer) {
  if (validLayered.base.type === "single") {
    if (!applySinglePresentation(validLayered.base.paneId, false, false))
      return false;
  } else if (validLayered.base.type === "split") {
    if (!applySplitPresentation(validLayered.base.split, false, false))
      return false;
  } else {
    applyEmptyPresentation();
  }

  const layerPane = panes.get(validLayered.layerPaneId);
  if (!layerPane) return false;

  container.classList.add("layered-layout");
  container.style.position = "relative";
  ensureOverlayCatcher();

  for (const basePaneId of validLayered.base.paneIds) {
    const basePane = panes.get(basePaneId);
    if (!basePane) return false;
    basePane.el.classList.add("overlay-base-pane");
    // Full cover keeps base xterms mounted and sized so output continues without a remount.
    // visibility, unlike opacity, lets a pane question inside the base pane show itself again.
    basePane.el.style.visibility = validLayered.sizePercent === null ? "hidden" : "";
    basePane.el.style.pointerEvents =
      validLayered.sizePercent === null ? "none" : "auto";
  }

  layerPane.el.classList.add("overlay-layer-pane");
  layerPane.el.style.display = "block";
  layerPane.el.style.gridColumn = "";
  layerPane.el.style.gridRow = "";
  layerPane.el.style.position = "absolute";
  layerPane.el.style.pointerEvents = "auto";
  layerPane.el.style.zIndex = String(OVERLAY_LAYER_Z_INDEX);

  if (validLayered.sizePercent === null) {
    layerPane.el.style.inset = "0";
    layerPane.el.style.width = "100%";
    layerPane.el.style.height = "100%";
  } else {
    const size = `${validLayered.sizePercent}%`;
    layerPane.el.style.top = "50%";
    layerPane.el.style.left = "50%";
    layerPane.el.style.transform = "translate(-50%, -50%)";
    // a point axis is capped at OVERLAY_POINT_MAX_PERCENT so some of the session stays in view
    layerPane.el.style.width = validLayered.width === null
      ? size
      : `min(${validLayered.width}px, ${OVERLAY_POINT_MAX_PERCENT}%)`;
    layerPane.el.style.height = validLayered.height === null
      ? size
      : `min(${validLayered.height}px, ${OVERLAY_POINT_MAX_PERCENT}%)`;
    layerPane.el.style.borderRadius = "10px";
    layerPane.el.style.border = "1px solid rgba(255, 255, 255, 0.2)";
    layerPane.el.style.boxShadow = "0 16px 48px rgba(0, 0, 0, 0.45)";
  }

  layerPane.overlayBackgroundColor = validLayered.backgroundColor;
  applyRendererSettingsToPane(layerPane, rendererSettings);

  setVisibleLayout({
    type: "layered",
    paneIds: [...validLayered.base.paneIds, validLayered.layerPaneId],
    base: validLayered.base,
    layerPaneId: validLayered.layerPaneId,
    sizePercent: validLayered.sizePercent,
    width: validLayered.width,
    height: validLayered.height,
    backgroundColor: validLayered.backgroundColor,
  });

  fitAndReportPaneIds([...validLayered.base.paneIds, validLayered.layerPaneId]);
  if (shouldFocusLayer) focusPane(validLayered.layerPaneId, true);

  return true;
}

function liveFitWaitMs() {
  return Math.max(0, lastLiveFitAt + LIVE_FIT_INTERVAL_MS - performance.now());
}

/// fits the visible panes while the user drags the divider or the window edge
function scheduleLiveFit() {
  if (liveFitTimer !== null) return;
  liveFitTimer = setTimeout(() => {
    liveFitTimer = null;
    lastLiveFitAt = performance.now();
    fitAndReportVisiblePanes();
  }, liveFitWaitMs());
}

function cancelLiveFit() {
  if (liveFitTimer === null) return;
  clearTimeout(liveFitTimer);
  liveFitTimer = null;
}

function setSplitGrid(ratio, axis) {
  const track = `${ratio}fr ${SPLIT_DIVIDER_WIDTH_PX}px ${1 - ratio}fr`;
  if (axis === "horizontal") {
    container.style.gridTemplateRows = track;
    container.style.gridTemplateColumns = "100%";
  } else {
    container.style.gridTemplateColumns = track;
    container.style.gridTemplateRows = "100%";
  }
}

function ensureSplitDivider() {
  if (splitDividerEl) return splitDividerEl;

  const divider = document.createElement("div");
  divider.className = "split-divider";
  divider.setAttribute("role", "separator");
  divider.setAttribute("tabindex", "0");
  divider.setAttribute("aria-orientation", "vertical");
  divider.setAttribute("aria-valuemin", String(SPLIT_MIN_RATIO * 100));
  divider.setAttribute("aria-valuemax", String(SPLIT_MAX_RATIO * 100));
  divider.addEventListener("pointerdown", onSplitDividerPointerDown);
  divider.addEventListener("dblclick", onSplitDividerDoubleClick);
  splitDividerEl = divider;
  return divider;
}

function updateSplitDividerAxis(axis) {
  if (!splitDividerEl) return;
  const horizontal = axis === "horizontal";
  splitDividerEl.classList.toggle("horizontal", horizontal);
  splitDividerEl.setAttribute(
    "aria-orientation",
    horizontal ? "horizontal" : "vertical",
  );
}

function updateSplitDividerAriaRatio(ratio) {
  if (!splitDividerEl) return;
  splitDividerEl.setAttribute("aria-valuenow", String(Math.round(ratio * 100)));
}

function validateSplitLayout(layout) {
  if (typeof layout.leftPaneId !== "string") return null;
  if (typeof layout.rightPaneId !== "string") return null;
  if (typeof layout.focusedPaneId !== "string") return null;
  if (typeof layout.ratio !== "number" || !Number.isFinite(layout.ratio))
    return null;
  if (
    layout.axis !== undefined &&
    layout.axis !== "vertical" &&
    layout.axis !== "horizontal"
  )
    return null;

  const leftPaneId = layout.leftPaneId.trim();
  const rightPaneId = layout.rightPaneId.trim();
  const focusedPaneId = layout.focusedPaneId.trim();
  if (leftPaneId.length === 0 || rightPaneId.length === 0) return null;
  if (leftPaneId === rightPaneId) return null;
  if (!panes.has(leftPaneId) || !panes.has(rightPaneId)) return null;

  if (focusedPaneId !== leftPaneId && focusedPaneId !== rightPaneId)
    return null;

  return {
    leftPaneId,
    rightPaneId,
    ratio: clampNumber(layout.ratio, SPLIT_MIN_RATIO, SPLIT_MAX_RATIO),
    focusedPaneId,
    axis: layout.axis === "horizontal" ? "horizontal" : "vertical",
  };
}

function applySinglePresentation(paneId, shouldFitAndReport, shouldFocus) {
  const pane = panes.get(paneId);
  if (!pane) return false;

  clearLayeredPresentationStyles();
  clearSplitPresentation();
  clearDashboardPresentation();
  for (const [id, p] of panes)
    p.el.style.display = id === paneId ? "block" : "none";
  pane.el.style.gridColumn = "";
  pane.el.style.gridRow = "";

  setVisibleLayout({ type: "single", paneIds: [paneId], paneId });

  if (shouldFitAndReport) fitAndReport(paneId);
  if (shouldFocus) focusPane(paneId, true);
  return true;
}

function applyEmptyPresentation() {
  clearLayeredPresentationStyles();
  clearSplitPresentation();
  clearDashboardPresentation();
  hideAllPanes();
  setVisibleLayout({ type: "empty", paneIds: [] });
}

function applySplitPresentation(splitLayout, shouldFitAndReport, shouldFocus) {
  const leftPane = panes.get(splitLayout.leftPaneId);
  const rightPane = panes.get(splitLayout.rightPaneId);
  if (!leftPane || !rightPane) return false;

  clearLayeredPresentationStyles();
  clearSplitPresentation();
  clearDashboardPresentation();
  const divider = ensureSplitDivider();

  container.style.display = "grid";
  const horizontal = splitLayout.axis === "horizontal";
  setSplitGrid(splitLayout.ratio, splitLayout.axis);

  if (divider.parentElement !== container) container.appendChild(divider);
  divider.style.display = "block";
  divider.style.gridColumn = horizontal ? "1" : "2";
  divider.style.gridRow = horizontal ? "2" : "1";
  updateSplitDividerAxis(splitLayout.axis);
  updateSplitDividerAriaRatio(splitLayout.ratio);

  for (const [id, pane] of panes) {
    const visible =
      id === splitLayout.leftPaneId || id === splitLayout.rightPaneId;
    pane.el.style.display = visible ? "block" : "none";
    if (id === splitLayout.leftPaneId) {
      pane.el.style.gridColumn = "1";
      pane.el.style.gridRow = "1";
    } else if (id === splitLayout.rightPaneId) {
      pane.el.style.gridColumn = horizontal ? "1" : "3";
      pane.el.style.gridRow = horizontal ? "3" : "1";
    } else {
      pane.el.style.gridColumn = "";
      pane.el.style.gridRow = "";
    }
  }

  setVisibleLayout({
    type: "split",
    paneIds: [splitLayout.leftPaneId, splitLayout.rightPaneId],
    leftPaneId: splitLayout.leftPaneId,
    rightPaneId: splitLayout.rightPaneId,
    focusedPaneId: splitLayout.focusedPaneId,
    ratio: splitLayout.ratio,
    axis: splitLayout.axis,
  });

  // the end of a drag, and the layout the host sends back for it, come right after a live fit
  if (shouldFitAndReport) {
    if (liveFitWaitMs() > 0) scheduleLiveFit();
    else fitAndReportPaneIds([splitLayout.leftPaneId, splitLayout.rightPaneId]);
  }
  if (shouldFocus) focusPane(splitLayout.focusedPaneId, true);

  return true;
}

function validateDashboardLayout(layout) {
  if (
    !hasOnlyKeys(layout, [
      "type",
      "generation",
      "cells",
      "highlightedControlRef",
      "fontSize",
    ]) ||
    !Array.isArray(layout.cells) ||
    layout.cells.length < 1 ||
    layout.cells.length > 9 ||
    typeof layout.highlightedControlRef !== "string" ||
    layout.highlightedControlRef.length === 0
  ) {
    return null;
  }

  if (
    layout.fontSize !== undefined &&
    (typeof layout.fontSize !== "number" ||
      !Number.isFinite(layout.fontSize) ||
      layout.fontSize <= 0)
  ) {
    return null;
  }

  const seenPaneIds = new Set();
  const seenControlRefs = new Set();
  const cells = [];
  for (const cell of layout.cells) {
    if (!hasOnlyKeys(cell, ["paneId", "controlRef", "fontSize"])) return null;
    const paneId = normalizeKnownPaneId(cell.paneId);
    if (
      !paneId ||
      typeof cell.controlRef !== "string" ||
      cell.controlRef.length === 0
    )
      return null;
    if (
      cell.fontSize !== undefined &&
      (typeof cell.fontSize !== "number" ||
        !Number.isFinite(cell.fontSize) ||
        cell.fontSize <= 0)
    )
      return null;
    if (seenPaneIds.has(paneId) || seenControlRefs.has(cell.controlRef))
      return null;
    seenPaneIds.add(paneId);
    seenControlRefs.add(cell.controlRef);
    cells.push({
      paneId,
      controlRef: cell.controlRef,
      fontSize: cell.fontSize ?? null,
    });
  }

  const highlighted = cells.find(
    (cell) => cell.controlRef === layout.highlightedControlRef,
  );
  if (!highlighted) return null;
  return {
    cells,
    highlightedControlRef: layout.highlightedControlRef,
    highlightedPaneId: highlighted.paneId,
    fontSize: layout.fontSize ?? null,
  };
}

function applyDashboardPresentation(dashboard) {
  clearLayeredPresentationStyles();
  clearSplitPresentation();
  clearDashboardPresentation();

  const count = dashboard.cells.length;
  const columns = Math.ceil(Math.sqrt(count));
  const rows = Math.ceil(count / columns);
  container.classList.add("dashboard-layout");
  container.style.gridTemplateColumns = `repeat(${columns}, minmax(0, 1fr))`;
  container.style.gridTemplateRows = `repeat(${rows}, minmax(0, 1fr))`;

  const paneIds = dashboard.cells.map((cell) => cell.paneId);
  for (const [id, pane] of panes) {
    const index = paneIds.indexOf(id);
    pane.el.style.display = index >= 0 ? "block" : "none";
    if (index < 0) continue;
    const cell = dashboard.cells[index];
    pane.el.classList.add("dashboard-cell");
    pane.el.classList.toggle(
      "dashboard-highlighted",
      cell.controlRef === dashboard.highlightedControlRef,
    );
    pane.el.dataset.dashboardControlRef = cell.controlRef;
    // a tile resized by a font chord on the dashboard keeps its own size
    const fontSize = cell.fontSize ?? dashboard.fontSize;
    if (fontSize !== null) pane.term.options.fontSize = fontSize;
  }

  setVisibleLayout({
    type: "dashboard",
    paneIds,
    cells: dashboard.cells,
    highlightedControlRef: dashboard.highlightedControlRef,
    highlightedPaneId: dashboard.highlightedPaneId,
    fontSize: dashboard.fontSize,
  });
  fitAndReportPaneIds(paneIds);
  focusPane(dashboard.highlightedPaneId, false);
  return true;
}

function setDashboardHighlight(controlRef, emitEvent) {
  if (!visibleLayout || visibleLayout.type !== "dashboard") return false;
  const cell = visibleLayout.cells.find(
    (candidate) => candidate.controlRef === controlRef,
  );
  if (!cell) return false;

  visibleLayout.highlightedControlRef = cell.controlRef;
  visibleLayout.highlightedPaneId = cell.paneId;
  for (const candidate of visibleLayout.cells) {
    panes
      .get(candidate.paneId)
      ?.el.classList.toggle(
        "dashboard-highlighted",
        candidate.controlRef === controlRef,
      );
  }
  if (emitEvent) post({ type: "dashboardHighlight", controlRef });
  return true;
}

function moveDashboardHighlight(direction) {
  if (!visibleLayout || visibleLayout.type !== "dashboard") return false;
  const cells = visibleLayout.cells;
  const from = cells.findIndex(
    (cell) => cell.controlRef === visibleLayout.highlightedControlRef,
  );
  if (from < 0) return false;
  const columns = Math.ceil(Math.sqrt(cells.length));
  const column = from % columns;
  const row = Math.floor(from / columns);
  let to = from;
  if (direction === "left" && column > 0) to = from - 1;
  if (direction === "right" && column + 1 < columns && from + 1 < cells.length)
    to = from + 1;
  if (direction === "up" && row > 0) to = from - columns;
  if (direction === "down" && (row + 1) * columns + column < cells.length)
    to = (row + 1) * columns + column;
  return setDashboardHighlight(cells[to].controlRef, to !== from);
}

function onDashboardKeyDown(ev) {
  if (!visibleLayout || visibleLayout.type !== "dashboard") return;
  const directions = {
    ArrowLeft: "left",
    ArrowRight: "right",
    ArrowUp: "up",
    ArrowDown: "down",
  };
  // upstream CustomCommandRunner's key monitor runs first: Escape only drops an armed leader, and a
  // custom chord or leader fires with no surface (the host runs it in the selected session). A
  // window chord the dashboard keeps enabled wins over the grid keys (upstream menu key
  // equivalents run before the key catcher), so Alt+Enter is full screen, not activate.
  const key = keymapKey(ev);
  const chord = key
    ? { ctrl: ev.ctrlKey, alt: ev.altKey, shift: ev.shiftKey, key }
    : null;
  const paneId = visibleLayout.highlightedPaneId;
  const customFirst = armedCustomChords.length > 0 || repeatPrefix !== null;
  let handled = false;
  if (abandonLeader(ev)) {
    handled = true;
  } else if (chord && customFirst) {
    handled = processCustomChord(ev, paneId, chord, true);
  }
  if (
    !handled &&
    chord &&
    dashboardPassthroughChords.some((candidate) =>
      samePhysicalChord(candidate, chord),
    )
  ) {
    resetCustomLeader();
    post({
      type: "chord",
      paneId,
      generation: hotkeyGeneration,
      ctrl: chord.ctrl,
      alt: chord.alt,
      shift: chord.shift,
      key: chord.key,
    });
    takeChordKey(ev);
    handled = true;
  } else if (!handled && chord && !customFirst) {
    handled = processCustomChord(ev, paneId, chord, true);
  }
  if (!handled && directions[ev.key]) {
    moveDashboardHighlight(directions[ev.key]);
  } else if (!handled && ev.key === "Enter") {
    post({
      type: "dashboardActivate",
      controlRef: visibleLayout.highlightedControlRef,
    });
  } else if (!handled && ev.key === "Escape") {
    post({ type: "dashboardClose" });
  }
  if (ev.preventDefault) ev.preventDefault();
  if (ev.stopImmediatePropagation) ev.stopImmediatePropagation();
}

function onDashboardClick(ev) {
  if (!visibleLayout || visibleLayout.type !== "dashboard") return;
  const cellElement = ev.target?.closest?.("[data-dashboard-control-ref]");
  const controlRef = cellElement?.dataset?.dashboardControlRef;
  if (!controlRef || !setDashboardHighlight(controlRef, true)) return;
  if (ev.preventDefault) ev.preventDefault();
  if (ev.stopImmediatePropagation) ev.stopImmediatePropagation();

  if (dashboardActivationTimer !== null) clearTimeout(dashboardActivationTimer);
  const expectedLayout = visibleLayout;
  dashboardActivationTimer = setTimeout(() => {
    dashboardActivationTimer = null;
    if (
      visibleLayout === expectedLayout &&
      visibleLayout.highlightedControlRef === controlRef
    ) {
      post({ type: "dashboardActivate", controlRef });
    }
  }, 180);
}

function onDashboardPointerDown(ev) {
  if (!visibleLayout || visibleLayout.type !== "dashboard") return;
  if (ev.preventDefault) ev.preventDefault();
  if (ev.stopImmediatePropagation) ev.stopImmediatePropagation();
}

function ratioFromClient(ev, axis) {
  const rect = container.getBoundingClientRect();
  const horizontal = axis === "horizontal";
  const size = horizontal ? rect.height : rect.width;
  if (!Number.isFinite(size) || size <= 0) return null;
  const offset = horizontal ? ev.clientY - rect.top : ev.clientX - rect.left;
  return clampNumber(offset / size, SPLIT_MIN_RATIO, SPLIT_MAX_RATIO);
}

function onSplitDividerPointerDown(ev) {
  if (!visibleLayout || visibleLayout.type !== "split") return;

  const axis = visibleLayout.axis;
  const ratio = ratioFromClient(ev, axis);
  const startRatio = ratio === null ? visibleLayout.ratio : ratio;
  splitDragState = {
    active: true,
    pointerId: ev.pointerId,
    leftPaneId: visibleLayout.leftPaneId,
    rightPaneId: visibleLayout.rightPaneId,
    ratio: startRatio,
    axis,
  };

  if (
    splitDividerEl &&
    typeof splitDividerEl.setPointerCapture === "function"
  ) {
    try {
      splitDividerEl.setPointerCapture(ev.pointerId);
    } catch {
      // Ignore capture failures and continue with window listeners.
    }
  }

  setSplitGrid(startRatio, axis);
  updateSplitDividerAriaRatio(startRatio);
  if (ev.preventDefault) ev.preventDefault();

  window.addEventListener("pointermove", onSplitDragPointerMove);
  window.addEventListener("pointerup", onSplitDragPointerUp);
  window.addEventListener("pointercancel", onSplitDragPointerCancel);
}

function onSplitDragPointerMove(ev) {
  if (!splitDragState || !splitDragState.active) return;
  const ratio = ratioFromClient(ev, splitDragState.axis);
  if (ratio === null) return;

  splitDragState.ratio = ratio;
  setSplitGrid(ratio, splitDragState.axis);
  updateSplitDividerAriaRatio(ratio);
  scheduleLiveFit();
}

function onSplitDragPointerUp(ev) {
  if (!splitDragState || !splitDragState.active) return;
  if (splitDragState.pointerId !== ev.pointerId) return;

  const ratio = ratioFromClient(ev, splitDragState.axis);
  if (ratio !== null) splitDragState.ratio = ratio;

  const dragState = {
    leftPaneId: splitDragState.leftPaneId,
    rightPaneId: splitDragState.rightPaneId,
    ratio: splitDragState.ratio,
    axis: splitDragState.axis,
  };

  stopSplitDrag(false);

  const nextLayout = {
    leftPaneId: dragState.leftPaneId,
    rightPaneId: dragState.rightPaneId,
    ratio: dragState.ratio,
    focusedPaneId: visibleLayout.focusedPaneId,
    axis: dragState.axis,
  };

  applySplitPresentation(nextLayout, true, false);
  post({
    type: "splitResize",
    leftPaneId: dragState.leftPaneId,
    rightPaneId: dragState.rightPaneId,
    ratio: dragState.ratio,
  });
}

function onSplitDividerDoubleClick(ev) {
  if (!visibleLayout || visibleLayout.type !== "split") return;
  if (ev.preventDefault) ev.preventDefault();

  const nextLayout = {
    leftPaneId: visibleLayout.leftPaneId,
    rightPaneId: visibleLayout.rightPaneId,
    ratio: 0.5,
    focusedPaneId: visibleLayout.focusedPaneId,
    axis: visibleLayout.axis,
  };

  applySplitPresentation(nextLayout, true, false);
  post({
    type: "splitResize",
    leftPaneId: nextLayout.leftPaneId,
    rightPaneId: nextLayout.rightPaneId,
    ratio: nextLayout.ratio,
  });
}

function onSplitDragPointerCancel(ev) {
  if (!splitDragState || !splitDragState.active) return;
  if (splitDragState.pointerId !== ev.pointerId) return;
  stopSplitDrag(false);
}

function normalizeNonEmptyString(value, fallback) {
  if (typeof value !== "string") return fallback;
  const trimmed = value.trim();
  return trimmed.length > 0 ? trimmed : fallback;
}

function normalizeFiniteNumber(value, fallback, min, max) {
  if (typeof value !== "number" || !Number.isFinite(value)) return fallback;
  return clampNumber(value, min, max);
}

function normalizeInteger(value, fallback, min, max) {
  if (typeof value !== "number" || !Number.isFinite(value)) return fallback;
  return Math.trunc(clampNumber(value, min, max));
}

function normalizeBoolean(value, fallback) {
  if (typeof value !== "boolean") return fallback;
  return value;
}

function normalizeCursorStyle(value, fallback) {
  if (value === "block" || value === "underline" || value === "bar")
    return value;
  return fallback;
}

function normalizeAnsiColors(value, fallback) {
  // C# sends every key and writes null for "this theme has none"; a key missing from a partial
  // payload (tests, older callers) keeps the previous value instead
  if (value === null) return null;
  if (
    !Array.isArray(value) ||
    value.length !== ANSI_THEME_KEYS.length ||
    value.some(
      (color) => typeof color !== "string" || color.trim().length === 0,
    )
  )
    return fallback;
  return value.map((color) => color.trim());
}

function normalizeOptionalColor(value, fallback) {
  if (value === null) return null;
  return normalizeNonEmptyString(value, fallback);
}

function normalizeRendererSettings(payload, fallback) {
  const source = payload && typeof payload === "object" ? payload : {};
  return {
    fontFamily: normalizeNonEmptyString(source.fontFamily, fallback.fontFamily),
    fontSize: normalizeFiniteNumber(source.fontSize, fallback.fontSize, 6, 72),
    foregroundColor: normalizeNonEmptyString(
      source.foregroundColor,
      fallback.foregroundColor,
    ),
    backgroundColor: normalizeNonEmptyString(
      source.backgroundColor,
      fallback.backgroundColor,
    ),
    cursorColor: normalizeNonEmptyString(
      source.cursorColor,
      fallback.cursorColor,
    ),
    selectionBackgroundColor: normalizeNonEmptyString(
      source.selectionBackgroundColor,
      fallback.selectionBackgroundColor,
    ),
    cursorTextColor: normalizeOptionalColor(
      source.cursorTextColor,
      fallback.cursorTextColor,
    ),
    selectionForegroundColor: normalizeOptionalColor(
      source.selectionForegroundColor,
      fallback.selectionForegroundColor,
    ),
    backgroundOpacity: normalizeFiniteNumber(
      source.backgroundOpacity,
      fallback.backgroundOpacity,
      0,
      1,
    ),
    backgroundBlur: normalizeInteger(
      source.backgroundBlur,
      fallback.backgroundBlur,
      0,
      100,
    ),
    cursorBlink: normalizeBoolean(source.cursorBlink, fallback.cursorBlink),
    cursorBlinkProgramControlled: normalizeBoolean(
      source.cursorBlinkProgramControlled,
      fallback.cursorBlinkProgramControlled,
    ),
    cursorStyle: normalizeCursorStyle(source.cursorStyle, fallback.cursorStyle),
    scrollSensitivity: normalizeFiniteNumber(
      source.scrollSensitivity,
      fallback.scrollSensitivity,
      0.1,
      10,
    ),
    scrollback: normalizeInteger(
      source.scrollback,
      fallback.scrollback,
      0,
      200000,
    ),
    rightClickPaste: normalizeBoolean(
      source.rightClickPaste,
      fallback.rightClickPaste,
    ),
    copyOnSelect: ["selection", "clipboard", "off"].includes(source.copyOnSelect)
      ? source.copyOnSelect
      : fallback.copyOnSelect,
    screenReaderMode: normalizeBoolean(
      source.screenReaderMode,
      fallback.screenReaderMode,
    ),
    ansiColors: normalizeAnsiColors(source.ansiColors, fallback.ansiColors),
    preservePaneFontSizes: normalizeBoolean(
      source.preservePaneFontSizes,
      fallback.preservePaneFontSizes,
    ),
    inactivePaneMuteOpacity: normalizeFiniteNumber(
      source.inactivePaneMuteOpacity,
      fallback.inactivePaneMuteOpacity,
      0,
      1,
    ),
  };
}

function normalizePaneTheme(theme) {
  if (theme === null || typeof theme !== "object") return null;
  const normalized = normalizeRendererSettings(theme, rendererSettings);
  return Object.fromEntries(PANE_THEME_KEYS.map((key) => [key, normalized[key]]));
}

function paneSettings(pane, settings) {
  return pane && pane.themeOverride ? { ...settings, ...pane.themeOverride } : settings;
}

function parseHexRgb(color) {
  if (typeof color !== "string") return null;
  const m = /^#([0-9a-fA-F]{6})$/.exec(color.trim());
  if (!m) return null;
  const hex = m[1];
  return {
    r: parseInt(hex.slice(0, 2), 16),
    g: parseInt(hex.slice(2, 4), 16),
    b: parseInt(hex.slice(4, 6), 16),
  };
}

function effectiveThemeBackground(backgroundColor, backgroundOpacity) {
  if (backgroundOpacity >= 1) return backgroundColor;
  const rgb = parseHexRgb(backgroundColor);
  if (!rgb) return backgroundColor;
  return `rgba(${rgb.r}, ${rgb.g}, ${rgb.b}, ${backgroundOpacity})`;
}

function buildTheme(settings) {
  const theme = {
    foreground: settings.foregroundColor,
    background: effectiveThemeBackground(
      settings.backgroundColor,
      settings.backgroundOpacity,
    ),
    cursor: settings.cursorColor,
    selectionBackground: settings.selectionBackgroundColor,
  };
  if (settings.cursorTextColor !== null)
    theme.cursorAccent = settings.cursorTextColor;
  if (settings.selectionForegroundColor !== null)
    theme.selectionForeground = settings.selectionForegroundColor;
  if (settings.ansiColors !== null) {
    ANSI_THEME_KEYS.forEach((key, index) => {
      theme[key] = settings.ansiColors[index];
    });
  }
  return theme;
}

// US scan codes of the letter keys, the same table xterm.js's win32-input-mode encoder uses
const LETTER_SCAN_CODES = {
  A: 30, B: 48, C: 46, D: 32, E: 18, F: 33, G: 34, H: 35, I: 23, J: 36, K: 37, L: 38, M: 50,
  N: 49, O: 24, P: 25, Q: 16, R: 19, S: 31, T: 20, U: 22, V: 47, W: 17, X: 45, Y: 21, Z: 44,
};

// The lowercase Latin letter of a letter key ("KeyZ"): the typed one when the layout types a
// Latin letter (Dvorak), else the key's own
function latinLetterOf(code, typed) {
  return /^[a-zA-Z]$/.test(typed || "") ? typed.toLowerCase() : code.slice(3).toLowerCase();
}

// A win32-input-mode record (ESC [ Vk ; Sc ; Uc ; Kd ; Cs ; Rc _) for Ctrl and a letter key
// ("KeyZ"), with its Latin letter (see latinLetterOf) as the character. PSReadLine names a key
// whose character is a control character through the layout of the console window, which under
// ConPTY stays the one active when the shell started: in a shell started on Russian 0x1a becomes
// Ctrl+я. With the letter it is Ctrl+z on any layout. The other fields copy xterm's own encoder:
// Vk and Sc follow the key position, Cs is LEFT_CTRL (xterm sets RIGHT_CTRL only for the
// ControlRight key itself, and PowerShell sees Control either way), and no lock flags.
function win32CtrlLetter(code, keyDown, typed) {
  const position = code.slice(3);
  return `\x1b[${position.charCodeAt(0)};${LETTER_SCAN_CODES[position]};`
    + `${latinLetterOf(code, typed).charCodeAt(0)};${keyDown ? 1 : 0};8;1_`;
}

// Chromium derives event.code from the scan code, and a key injected with only a virtual key
// (Wispr Flow pastes with Ctrl+V sent that way) has none, so code is empty. On a Cyrillic layout
// key is then Cyrillic too, and every check that falls back to the key's Latin position misses.
// The virtual keys of letters and digits follow the US positions on a Cyrillic layout, so there
// the virtual key names the position. On a Latin layout they follow the character instead (the
// key that types "c" on Dvorak is at KeyI), and there the typed Latin letter already serves every
// check. This listener runs before every other key listener of the page.
function positionCodeOfVirtualKey(keyCode) {
  if (keyCode >= 65 && keyCode <= 90) return `Key${String.fromCharCode(keyCode)}`;
  if (keyCode >= 48 && keyCode <= 57) return `Digit${String.fromCharCode(keyCode)}`;
  return "";
}

function restoreScanlessKeyCode(ev) {
  if (ev.code || typeof ev.key !== "string" || !/^[^\x00-\x7f]$/u.test(ev.key)) return;
  const code = positionCodeOfVirtualKey(ev.keyCode);
  if (code) Object.defineProperty(ev, "code", { value: code });
}

for (const type of ["keydown", "keyup"]) window.addEventListener(type, restoreScanlessKeyCode, true);

// the event.code a physical key reports, for the keys tests drive (letters/digits are positional
// names, not the produced character; the rest are named after the key itself)
function syntheticCodeFromKey(key) {
  if (typeof key !== "string" || key.length === 0) return "";
  if (key.length === 1) {
    const c = key.toUpperCase();
    if (c >= "A" && c <= "Z") return `Key${c}`;
    if (c >= "0" && c <= "9") return `Digit${c}`;
    switch (key) {
      case " ":
        return "Space";
      case "`":
      case "~":
        return "Backquote";
      default:
        return "";
    }
  }
  switch (key) {
    case "Enter":
    case "return":
      return "Enter";
    case "Tab":
    case "tab":
      return "Tab";
    case "Backspace":
    case "delete":
      return "Backspace";
    case "Escape":
      return "Escape";
    case "ArrowLeft":
    case "left":
      return "ArrowLeft";
    case "ArrowUp":
    case "up":
      return "ArrowUp";
    case "ArrowRight":
    case "right":
      return "ArrowRight";
    case "ArrowDown":
    case "down":
      return "ArrowDown";
    case "Space":
    case "space":
      return "Space";
    default:
      return FUNCTION_KEY.test(key) ? key : "";
  }
}

function buildTerminalOptions(settings, fontSizeOverride) {
  const fontSize =
    typeof fontSizeOverride === "number" && Number.isFinite(fontSizeOverride)
      ? fontSizeOverride
      : settings.fontSize;
  return {
    allowProposedApi: true,
    allowTransparency: true,
    cursorBlink: settings.cursorBlink,
    cursorStyle: settings.cursorStyle,
    fontFamily: settings.fontFamily,
    fontSize,
    scrollSensitivity: settings.scrollSensitivity,
    scrollback: settings.scrollback,
    screenReaderMode: settings.screenReaderMode,
    theme: buildTheme(settings),
    // xterm.js ignores DEC mode 12 without this; an explicit blink setting keeps it ignored
    quirks: { allowSetCursorBlink: settings.cursorBlinkProgramControlled },
    // Ghostty reports these on macOS; on Windows they are the engine's, and an app that never
    // asks for them still gets the legacy encoding. Without the kitty protocol Enter and
    // Shift+Enter are both CR, so Claude Code cannot bind newline-without-submit.
    vtExtensions: { kittyKeyboard: true, win32InputMode: true },
    windowsPty: WINDOWS_PTY,
  };
}

function probeWebgl2Availability() {
  try {
    const canvas = document.createElement("canvas");
    const context = canvas.getContext("webgl2");
    return !!context;
  } catch {
    return false;
  }
}

function getWebglAddonConstructor() {
  const addonNamespace = window.WebglAddon;
  if (!addonNamespace || typeof addonNamespace !== "object") return null;
  const ctor = addonNamespace.WebglAddon;
  return typeof ctor === "function" ? ctor : null;
}

function applyPageBackground(settings) {
  const background =
    settings.backgroundOpacity < 1
      ? "transparent"
      : terminalBackgroundColor ?? settings.backgroundColor;
  document.documentElement.style.background = background;
  document.body.style.background = background;
}

function setTerminalBackground(color) {
  terminalBackgroundColor =
    typeof color === "string" && color.trim().length > 0 ? color.trim() : null;
  applyPageBackground(rendererSettings);
  return true;
}

// a question or a HUD without a pane covers the whole session; the focused pane carries the
// session's theme
function colorsForPane(paneId) {
  const id = paneId ?? visibleFocusedPaneId();
  return paneSettings(id ? panes.get(id) : null, rendererSettings);
}

function cursorBlinkSettingOf(settings) {
  return {
    blink: settings.cursorBlink,
    programControlled: settings.cursorBlinkProgramControlled,
  };
}

function applyRendererSettingsToPane(pane, settings, fontSizeOverride) {
  const effective = paneSettings(pane, settings);
  const opts = buildTerminalOptions(effective, fontSizeOverride);
  if (pane.overlayBackgroundColor !== null)
    opts.theme.background = pane.overlayBackgroundColor;
  else if (pane.watermark)
    opts.theme.background = transparentOf(
      pane.watermark.kind === "color" ? pane.watermark.color : effective.backgroundColor,
    );
  renderPaneWatermark(pane, effective);
  // xterm fills only whole rows; the strip below the last row must not show the pane under the layer
  if (pane.el.classList.contains("overlay-layer-pane"))
    pane.el.style.background = opts.theme.background;
  pane.term.options.allowTransparency = true;
  // a program's DEC mode 12 writes the same option, so only a changed setting overwrites it
  if (
    pane.cursorBlinkSetting?.blink !== effective.cursorBlink ||
    pane.cursorBlinkSetting.programControlled !== effective.cursorBlinkProgramControlled
  ) {
    pane.cursorBlinkSetting = cursorBlinkSettingOf(effective);
    pane.term.options.quirks = opts.quirks;
    pane.term.options.cursorBlink = opts.cursorBlink;
  }
  pane.term.options.cursorStyle = opts.cursorStyle;
  pane.term.options.fontFamily = opts.fontFamily;
  pane.term.options.fontSize = opts.fontSize;
  pane.term.options.scrollSensitivity = opts.scrollSensitivity;
  pane.term.options.scrollback = opts.scrollback;
  pane.term.options.screenReaderMode = opts.screenReaderMode;
  pane.term.options.theme = opts.theme;
}

function paneFontSize(paneId, pane) {
  if (
    visibleLayout?.type !== "dashboard" ||
    !visibleLayout.paneIds.includes(paneId) ||
    visibleLayout.fontSize === null
  )
    return pane.sessionFontSize;
  const cell = visibleLayout.cells.find((c) => c.paneId === paneId);
  return cell?.fontSize ?? visibleLayout.fontSize;
}

function applyRendererSettings(settings) {
  rendererSettings = normalizeRendererSettings(settings, rendererSettings);
  for (const [paneId, pane] of panes) {
    if (!rendererSettings.preservePaneFontSizes)
      pane.sessionFontSize = rendererSettings.fontSize;
    applyRendererSettingsToPane(pane, rendererSettings, paneFontSize(paneId, pane));
  }
  applyPageBackground(rendererSettings);
  refreshPaneWashes();
  if (hudState) renderHud();
  fitAndReportVisiblePanes();
  return panes.size;
}

function applyPaneThemes(assignments) {
  if (!assignments || typeof assignments !== "object") return 0;
  let applied = 0;
  for (const [paneId, theme] of Object.entries(assignments)) {
    const pane = panes.get(paneId);
    if (!pane) continue;
    pane.themeOverride = normalizePaneTheme(theme);
    applyRendererSettingsToPane(pane, rendererSettings, paneFontSize(paneId, pane));
    applied++;
  }
  refreshPaneWashes();
  if (hudState) renderHud();
  return applied;
}

// The color with alpha 0: the terminal shows the background layer through, and xterm still has
// the rgb for inverse text, which it draws on the opaque form of the theme background
function transparentOf(color) {
  const rgb = parseHexRgb(color);
  return rgb ? `rgba(${rgb.r}, ${rgb.g}, ${rgb.b}, 0)` : "rgba(0, 0, 0, 0)";
}

function normalizePaneWatermark(mark) {
  if (!mark || typeof mark !== "object") return null;
  const kind = mark.kind;
  if (kind === "color") return parseHexRgb(mark.color) ? { kind, color: mark.color } : null;
  if (kind !== "image" && kind !== "text") return null;
  if (kind === "image" && (typeof mark.image !== "string" || mark.image.length === 0)) return null;
  if (kind === "text" && (typeof mark.text !== "string" || mark.text.length === 0)) return null;
  const opacity = Number.isFinite(mark.opacity) ? Math.min(1, Math.max(0, mark.opacity)) : 1;
  return {
    kind,
    color: typeof mark.color === "string" ? mark.color : null,
    image: kind === "image" ? mark.image : null,
    text: kind === "text" ? mark.text : null,
    opacity,
    size: typeof mark.size === "string" ? mark.size : "contain",
    position: typeof mark.position === "string" ? mark.position : "center center",
    repeat: mark.repeat === "repeat" ? "repeat" : "no-repeat",
  };
}

const WATERMARK_FONT_SIZE = 256;
// the largest canvas side and area the page draws text into
const WATERMARK_MAX_SIDE = 32767;
const WATERMARK_MAX_PIXELS = 64 * 1024 * 1024;
const watermarkTextImages = new Map();

// The text as a png, the way upstream draws it: bold system font at 256 points, with a margin of
// 0.3 of the font size around it, on a transparent background
function watermarkTextImage(text, color) {
  const key = `${color}\u0000${text}`;
  const cached = watermarkTextImages.get(key);
  if (cached) return cached;
  const font = `bold ${WATERMARK_FONT_SIZE}px system-ui, sans-serif`;
  const canvas = document.createElement("canvas");
  let context = canvas.getContext("2d");
  context.font = font;
  const metrics = context.measureText(text);
  const ascent = metrics.fontBoundingBoxAscent || WATERMARK_FONT_SIZE * 0.8;
  const descent = metrics.fontBoundingBoxDescent || WATERMARK_FONT_SIZE * 0.2;
  const padding = WATERMARK_FONT_SIZE * 0.3;
  const width = Math.ceil(metrics.width + padding * 2);
  const height = Math.ceil(ascent + descent + padding * 2);
  const scale = Math.min(
    1,
    WATERMARK_MAX_SIDE / width,
    WATERMARK_MAX_SIDE / height,
    Math.sqrt(WATERMARK_MAX_PIXELS / (width * height)),
  );
  canvas.width = Math.max(1, Math.floor(width * scale));
  canvas.height = Math.max(1, Math.floor(height * scale));
  // a resized canvas forgets its state
  context = canvas.getContext("2d");
  context.scale(scale, scale);
  context.font = font;
  context.fillStyle = color;
  context.textBaseline = "alphabetic";
  context.fillText(text, padding, padding + ascent);
  const url = canvas.toDataURL("image/png");
  if (watermarkTextImages.size >= 16)
    watermarkTextImages.delete(watermarkTextImages.keys().next().value);
  watermarkTextImages.set(key, url);
  return url;
}

// The layer under the terminal: it fills the whole pane, the strip below the last row too. A
// color follows the window opacity; an image or text sits on the opaque theme background, as
// upstream draws them. An overlay's own background color wins over it.
function renderPaneWatermark(pane, settings) {
  const mark = pane.watermark;
  if (!mark) {
    if (pane.watermarkEl) pane.watermarkEl.remove();
    pane.watermarkEl = null;
    return;
  }
  let layer = pane.watermarkEl;
  if (!layer) {
    layer = document.createElement("div");
    layer.className = "pane-watermark";
    pane.el.prepend(layer);
    pane.watermarkEl = layer;
  }
  layer.style.display = pane.overlayBackgroundColor !== null ? "none" : "";
  if (mark.kind === "color") {
    layer.style.backgroundColor = effectiveThemeBackground(mark.color, settings.backgroundOpacity);
    layer.replaceChildren();
    return;
  }
  layer.style.backgroundColor = settings.backgroundColor;
  let image = layer.firstElementChild;
  if (!image) {
    image = document.createElement("div");
    image.className = "pane-watermark-image";
    layer.appendChild(image);
  }
  const url =
    mark.kind === "text"
      ? watermarkTextImage(mark.text, mark.color ?? settings.foregroundColor ?? "#ffffff")
      : mark.image;
  image.style.backgroundImage = `url(${JSON.stringify(url)})`;
  image.style.backgroundSize = mark.size;
  image.style.backgroundPosition = mark.position;
  image.style.backgroundRepeat = mark.repeat;
  image.style.opacity = String(mark.opacity);
}

function applyPaneBackgrounds(backgrounds) {
  if (!backgrounds || typeof backgrounds !== "object") return 0;
  let applied = 0;
  for (const [paneId, mark] of Object.entries(backgrounds)) {
    const pane = panes.get(paneId);
    if (!pane) continue;
    pane.watermark = normalizePaneWatermark(mark);
    applyRendererSettingsToPane(pane, rendererSettings, paneFontSize(paneId, pane));
    applied++;
  }
  refreshPaneWashes();
  return applied;
}

function getRendererSettings(paneId) {
  const pane = panes.get(paneId);
  if (!pane) return null;
  const termOptions = pane.term.options;
  const theme = termOptions.theme || {};
  const effective = paneSettings(pane, rendererSettings);
  return {
    fontFamily: termOptions.fontFamily,
    fontSize: termOptions.fontSize,
    foregroundColor: theme.foreground || effective.foregroundColor,
    backgroundColor:
      theme.background ||
      effectiveThemeBackground(
        effective.backgroundColor,
        rendererSettings.backgroundOpacity,
      ),
    cursorColor: theme.cursor || effective.cursorColor,
    selectionBackgroundColor:
      theme.selectionBackground || effective.selectionBackgroundColor,
    cursorTextColor: theme.cursorAccent ?? null,
    selectionForegroundColor: theme.selectionForeground ?? null,
    backgroundOpacity: rendererSettings.backgroundOpacity,
    backgroundBlur: rendererSettings.backgroundBlur,
    cursorBlink: !!termOptions.cursorBlink,
    cursorStyle: termOptions.cursorStyle,
    scrollSensitivity: termOptions.scrollSensitivity,
    scrollback: termOptions.scrollback,
    rightClickPaste: rendererSettings.rightClickPaste,
    copyOnSelect: rendererSettings.copyOnSelect,
    screenReaderMode: !!termOptions.screenReaderMode,
    ansiColors:
      effective.ansiColors === null
        ? null
        : ANSI_THEME_KEYS.map((key) => theme[key]),
  };
}

function getRendererCapabilities(paneId) {
  const pane = panes.get(paneId);
  if (!pane) return null;
  return {
    webgl2Available: !!pane.webgl2Available,
    webglAddonAvailable: !!pane.webglAddonAvailable,
    rendererBackend: pane.rendererBackend || "builtIn",
    windowsPty: pane.term.options.windowsPty,
  };
}

// e.key → the keymap key name (lowercased char or a named key); null = not interceptable
function normalizeKey(key) {
  if (typeof key !== "string") return null;
  if (key.length === 1) return key === " " ? "space" : key.toLowerCase();
  switch (key) {
    case "Tab":
      return "tab";
    case "Enter":
      return "return";
    case "Backspace":
      return "delete";
    case "ArrowLeft":
      return "left";
    case "ArrowRight":
      return "right";
    case "ArrowUp":
      return "up";
    case "ArrowDown":
      return "down";
    case "Pause":
      return "pause";
    default:
      return FUNCTION_KEY.test(key) ? key.toLowerCase() : null;
  }
}

// the function keys keymap.conf can name
const FUNCTION_KEY = /^F([1-9]|1[0-9]|20)$/;

// keymap.conf names the unshifted US key (shift+9, not "("), so a chord is matched on the key's
// position wherever Shift or the layout changes the character it types
const BASE_KEY_BY_CODE = {
  Digit0: "0", Digit1: "1", Digit2: "2", Digit3: "3", Digit4: "4",
  Digit5: "5", Digit6: "6", Digit7: "7", Digit8: "8", Digit9: "9",
  Minus: "-", Equal: "=", BracketLeft: "[", BracketRight: "]", Backslash: "\\",
  Semicolon: ";", Quote: "'", Comma: ",", Period: ".", Slash: "/", Backquote: "`",
};

function keymapKey(ev) {
  const key = normalizeKey(ev.key);
  // Ctrl+Alt is AltGr on European layouts: the character it gives is text, not the key under it
  if (typeof ev.key !== "string" || ev.key.length !== 1 || (ev.ctrlKey && ev.altKey)) return key;
  // a typed Latin letter wins over the position, as on Dvorak, where the slash key types "z"
  if (/^[a-zA-Z]$/.test(ev.key)) return key;
  // a layout can also move ASCII punctuation: the Russian slash key types "."
  const base = BASE_KEY_BY_CODE[ev.code];
  if (base !== undefined) return base;
  if (!/^[\x00-\x7f]$/.test(ev.key) && /^Key[A-Z]$/.test(ev.code || "")) return ev.code.slice(3).toLowerCase();
  return key;
}

// Terminal-style ask (upstream AskDialogView, terminal style). The host owns the highlight and the
// answer; the page draws the payload and reports intents, so both dialog styles share one model.
function rgbaFromHex(color, alpha) {
  const rgb = parseHexRgb(color);
  return rgb ? `rgba(${rgb.r}, ${rgb.g}, ${rgb.b}, ${alpha})` : color;
}

function askIntentFromKey(ev) {
  if (ev.ctrlKey || ev.altKey || ev.metaKey) return null;
  switch (ev.key) {
    case "Tab":
      return { intent: ev.shiftKey ? "backward" : "forward" };
    case "ArrowRight":
      return { intent: "forward" };
    case "ArrowLeft":
      return { intent: "backward" };
    // upstream AskKey: Up and Down move a list's cursor, or the highlight when there is no list
    case "ArrowDown":
      return { intent: "down" };
    case "ArrowUp":
      return { intent: "up" };
    case " ":
      return { intent: "toggle" };
    case "Enter":
      return { intent: "activate" };
    case "Escape":
      return { intent: "cancel" };
  }
  // the virtual-key rule: on a non-Latin layout the key's Latin position names the hotkey
  const letter = /^[a-zA-Z]$/.test(ev.key)
    ? ev.key.toLowerCase()
    : /^Key[A-Z]$/.test(ev.code || "")
      ? ev.code.slice(3).toLowerCase()
      : null;
  return letter ? { intent: "hotkey", letter } : null;
}

// the layer sits inside its pane element, whose focusin would report a pane focus nobody asked for
function focusAskLayer() {
  if (externalInputOwner) return;
  programmaticFocusPaneId = askState.paneId;
  try {
    askFocusTarget().focus();
  } finally {
    programmaticFocusPaneId = null;
  }
  reportTextFieldFocus();
}

// Upstream editorActive: an input field always holds the keys, a list's free-form field only while
// the cursor is on its row.
function askFocusTarget() {
  const other = askLayerEl.querySelector(".ask-other .ask-input");
  if (other) return askCursorOnOther(askState.payload) ? other : askLayerEl;
  return askLayerEl.querySelector(".ask-input") ?? askLayerEl;
}

function askCursorOnOther(payload) {
  const list = payload?.choices;
  return list?.other != null && list.cursor === list.items.length;
}

function askCovers(paneId) {
  return (
    askLayerEl !== null &&
    askState.coveredPaneIds.includes(paneId) &&
    askState.releasedLayerPaneId !== paneId
  );
}

function askCoversLayer(paneId) {
  return (
    askState?.paneId != null &&
    visibleLayout?.type === "layered" &&
    visibleLayout.layerPaneId === paneId &&
    askCovers(paneId)
  );
}

// Upstream deferMouseToAsk: a click on the program outside a pane question gives the program the
// keys. Over a split the session's focus moves to the other side, as upstream flips splitFocused,
// and the host republishes the question without the layer; the release holds until then. A pane
// shown alone has no other side, so the release holds until the user clicks the question or a new
// one arrives.
function releaseAskLayer(layerPaneId) {
  askState.releasedLayerPaneId = layerPaneId;
  const base = visibleLayout.base;
  const otherSide =
    base.type === "split" ? base.paneIds.find((id) => id !== askState.paneId) : undefined;
  if (otherSide) emitPaneFocus(otherSide);
}

// Upstream wantsFocus turns true when the focused pane becomes covered, for example when the
// overlay opens over a pending question or the session's focus comes back to the question's side.
function updateAskCoverage(coveredPaneIds) {
  const focusedPaneId = visibleFocusedPaneId();
  const wasCovered = askCovers(focusedPaneId);
  askState.coveredPaneIds = coveredPaneIds;
  if (!coveredPaneIds.includes(askState.releasedLayerPaneId)) askState.releasedLayerPaneId = null;
  if (!wasCovered && askCovers(focusedPaneId)) focusAskLayer();
}

// The pane that takes the keys after the answer, and that window chords over the question come
// from. A session-wide question uses the pane the layout focuses: the split's right pane, or the
// scratch or overlay drawn over the main pane. A pane question under a layer gives way to the layer,
// as upstream releases focus to the topmost surface: a full-size layer hides its base pane, which
// cannot take focus, and a partial one would send the keys to a shell drawn under it.
function askOwnerPaneId() {
  if (!askState) return null;
  const underLayer =
    visibleLayout?.type === "layered" && askState.paneId !== visibleLayout.layerPaneId;
  if (underLayer) return visibleFocusedPaneId();
  return askState.paneId ?? visibleFocusedPaneId();
}

// window chords keep working over a question; only built-in chords, as the menu would. True when
// the chord went to the host.
function routeAskChord(ev) {
  const key = keymapKey(ev);
  const paneId = askOwnerPaneId();
  if (key === null || paneId === null) return false;
  const chord = { ctrl: ev.ctrlKey, alt: ev.altKey, shift: ev.shiftKey, key };
  if (!interceptChords.some((c) => samePhysicalChord(c, chord))) return false;
  post({ type: "chord", paneId, generation: hotkeyGeneration, ...chord });
  takeChordKey(ev);
  return true;
}

function onAskKeyDown(ev) {
  if (!askState) return;
  ev.stopPropagation();
  if (ev.target instanceof Element && ev.target.classList.contains("ask-input")) {
    onAskInputKeyDown(ev);
    return;
  }
  ev.preventDefault();
  const intent = askIntentFromKey(ev);
  if (intent) post({ type: "askIntent", askId: askState.askId, ...intent });
  else routeAskChord(ev);
}

// Upstream AskTextEditor: Tab and Shift+Tab move the highlight with the caret kept in the field,
// Esc escapes, and Return answers a line field; a multiline field takes Return as a newline and
// answers on Cmd-Return, here Ctrl+Enter. A list's free-form field sends Up and Down to the list.
// Nothing resolves while an IME composes.
function onAskInputKeyDown(ev) {
  if (ev.isComposing || ev.keyCode === 229) return;
  const multiline = ev.target.tagName === "TEXTAREA";
  const plain = !ev.ctrlKey && !ev.altKey && !ev.metaKey;
  const other = ev.target.closest(".ask-other") !== null;
  let intent = null;
  if (other && plain && !ev.shiftKey && (ev.key === "ArrowUp" || ev.key === "ArrowDown"))
    intent = ev.key === "ArrowUp" ? "up" : "down";
  else if (ev.key === "Tab" && plain) intent = ev.shiftKey ? "backward" : "forward";
  else if (ev.key === "Escape" && plain) intent = "cancel";
  else if (
    ev.key === "Enter" &&
    !ev.altKey &&
    !ev.metaKey &&
    (multiline ? ev.ctrlKey && !ev.shiftKey : !ev.ctrlKey)
  )
    intent = "activate";
  if (intent) {
    ev.preventDefault();
    post({ type: "askIntent", askId: askState.askId, intent });
    return;
  }
  if (!ev.ctrlKey && !ev.altKey) return;
  if (isAskInputEditChord(ev)) return;
  if (routeAskChord(ev)) ev.preventDefault();
}

// the field's own clipboard, undo, select-all and word-wise caret chords win over window chords
function isAskInputEditChord(ev) {
  if (!ev.ctrlKey || ev.altKey || ev.metaKey) return false;
  if (/^Key[CVXZYA]$/.test(ev.code || "")) return true;
  return [
    "Insert",
    "Backspace",
    "Delete",
    "ArrowLeft",
    "ArrowRight",
    "ArrowUp",
    "ArrowDown",
    "Home",
    "End",
  ].includes(ev.key);
}

const ASK_INPUT_MAX_BYTES = 65536;
const askTextEncoder = new TextEncoder();

// upstream AskInputForm.hasForbiddenControls: a C0 control or DEL; a multiline field allows newline and tab
function askInputForbidden(text, mode) {
  for (const ch of text) {
    const code = ch.charCodeAt(0);
    if ((code < 0x20 || code === 0x7f) && (mode === "line" || (ch !== "\n" && ch !== "\t")))
      return true;
  }
  return false;
}

// a Windows clipboard ends its lines with CRLF; a multiline field keeps each as one newline
function askInputInsertion(text, mode) {
  return mode === "multiline" ? text.replace(/\r\n/g, "\n") : text;
}

function askInputFits(text) {
  return askTextEncoder.encode(text).length <= ASK_INPUT_MAX_BYTES;
}

function askInputAfterInsert(field, text) {
  const start = field.selectionStart ?? field.value.length;
  const end = field.selectionEnd ?? start;
  return field.value.slice(0, start) + text + field.value.slice(end);
}

// A multiline field shows five to fifteen lines of its text, soft wraps included, as upstream sizes it.
function growAskInput(field) {
  if (field.tagName !== "TEXTAREA") return;
  const style = getComputedStyle(field);
  const line = parseFloat(style.lineHeight) || parseFloat(style.fontSize) * 1.2;
  const padding = parseFloat(style.paddingTop) + parseFloat(style.paddingBottom);
  const chrome = padding + parseFloat(style.borderTopWidth) + parseFloat(style.borderBottomWidth);
  field.style.height = "auto";
  const lines = Math.min(Math.max(Math.ceil((field.scrollHeight - padding) / line), 5), 15);
  field.style.height = `${lines * line + chrome}px`;
}

// The field holds what the user types; the host gets every accepted change. An edit with a
// forbidden control or past the cap is refused whole and the old text stays, as upstream's field
// refuses it; a composition is checked once it commits.
function buildAskInput(payload, fg, cell) {
  const input = payload.input;
  return buildAskField(payload.askId, input.mode, input.placeholder, input.value, fg, cell);
}

function buildAskField(askId, mode, placeholder, value, fg, cell) {
  const multiline = mode === "multiline";
  const field = document.createElement(multiline ? "textarea" : "input");
  field.className = "ask-input";
  if (multiline) field.rows = 5;
  else field.type = "text";
  field.spellcheck = false;
  field.placeholder = placeholder ?? "";
  field.value = value;
  field.style.color = fg;
  field.style.caretColor = fg;
  field.style.borderColor = rgbaFromHex(fg, 0.2);
  field.style.padding = `${0.5 * cell}px`;
  field.style.setProperty("--ask-placeholder", rgbaFromHex(fg, 0.45));

  let accepted = field.value;
  let composing = false;
  let selection = [field.value.length, field.value.length];
  const commit = () => {
    const value = field.value;
    if (value === accepted) return;
    if (askInputForbidden(value, mode) || !askInputFits(value)) {
      field.value = accepted;
      field.setSelectionRange(selection[0], selection[1]);
      return;
    }
    accepted = value;
    growAskInput(field);
    post({ type: "askDraft", askId, text: value });
  };
  field.addEventListener("beforeinput", (ev) => {
    if (composing || ev.inputType === "insertCompositionText") return;
    selection = [field.selectionStart, field.selectionEnd];
    if (!ev.inputType.startsWith("insert")) return;
    const text =
      ev.inputType === "insertLineBreak" || ev.inputType === "insertParagraph"
        ? "\n"
        : askInputInsertion(ev.data ?? ev.dataTransfer?.getData("text/plain") ?? "", mode);
    if (askInputForbidden(text, mode) || !askInputFits(askInputAfterInsert(field, text)))
      ev.preventDefault();
  });
  // the browser would drop the newlines of a paste into a line field; upstream refuses the paste
  field.addEventListener("paste", (ev) => {
    ev.preventDefault();
    const text = askInputInsertion(ev.clipboardData?.getData("text/plain") ?? "", mode);
    if (text === "" || askInputForbidden(text, mode)) return;
    if (!askInputFits(askInputAfterInsert(field, text))) return;
    document.execCommand("insertText", false, text);
  });
  field.addEventListener("compositionstart", () => {
    composing = true;
    selection = [field.selectionStart, field.selectionEnd];
  });
  field.addEventListener("compositionend", () => {
    composing = false;
    commit();
  });
  field.addEventListener("input", (ev) => {
    if (!composing && !ev.isComposing) commit();
  });
  return field;
}

function askFontSize(paneId) {
  const pane = paneId ? panes.get(paneId) : null;
  return pane ? pane.term.options.fontSize : rendererSettings.fontSize;
}

// Upstream AskChoiceList, terminal style: a "( )"/"(•)" or "[ ]"/"[x]" marker and a one-line label,
// with the cursor row's marker and label filled in the foreground; a subtitle wraps under the
// label, dimmed and never filled. A click on a row toggles it; the layer's pointerdown keeps the
// focus on the question. The rows' state comes from applyAskChoices. The free-form row follows the
// items: its marker toggles it, its field edits the text without toggling, and focusing the field
// moves the cursor onto the row.
function buildAskChoices(payload, fg, cell) {
  const list = document.createElement("div");
  list.className = "ask-choices";
  list.style.gap = `${0.6 * cell}px`;
  payload.choices.items.forEach((item, index) => {
    const row = document.createElement("div");
    row.className = "ask-choice";
    row.setAttribute("role", payload.choices.multiple ? "checkbox" : "radio");
    row.style.gap = `${0.2 * cell}px`;
    const line = document.createElement("div");
    line.className = "ask-choice-line";
    line.style.gap = `${cell}px`;
    line.style.padding = `${0.15 * cell}px ${0.5 * cell}px`;
    const marker = document.createElement("span");
    marker.className = "ask-choice-marker";
    const label = document.createElement("span");
    label.className = "ask-choice-label";
    label.textContent = item.label;
    line.append(marker, label);
    row.appendChild(line);
    if (item.subtitle) {
      const subtitle = document.createElement("div");
      subtitle.className = "ask-choice-subtitle";
      subtitle.style.paddingLeft = `calc(${1.5 * cell}px + 3ch)`;
      subtitle.textContent = item.subtitle;
      row.appendChild(subtitle);
    }
    row.addEventListener("click", () =>
      post({ type: "askIntent", askId: payload.askId, intent: "toggleAt", index }),
    );
    list.appendChild(row);
  });
  const other = payload.choices.other;
  if (other) {
    const index = payload.choices.items.length;
    const row = document.createElement("div");
    row.className = "ask-other";
    row.setAttribute("role", payload.choices.multiple ? "checkbox" : "radio");
    row.style.gap = `${cell}px`;
    const marker = document.createElement("span");
    marker.className = "ask-choice-marker";
    marker.style.padding = `${0.15 * cell}px ${0.5 * cell}px`;
    marker.addEventListener("click", () =>
      post({ type: "askIntent", askId: payload.askId, intent: "toggleAt", index }),
    );
    const field = buildAskField(payload.askId, "line", other.placeholder, other.text, fg, cell);
    field.addEventListener("focus", () => {
      if (askState?.askId === payload.askId && !askCursorOnOther(askState.payload))
        post({ type: "askIntent", askId: payload.askId, intent: "editOther" });
    });
    row.append(marker, field);
    list.appendChild(row);
  }
  return list;
}

function applyAskChoices(payload) {
  if (!askLayerEl || !payload.choices) return;
  const colors = colorsForPane(payload.paneId);
  const fg = colors.foregroundColor;
  const bg = colors.backgroundColor;
  const { multiple, cursor, items } = payload.choices;
  askLayerEl.querySelectorAll(".ask-choice").forEach((row, index) => {
    const checked = items[index]?.checked === true;
    const current = index === cursor;
    row.classList.toggle("ask-choice-current", current);
    row.setAttribute("aria-checked", checked ? "true" : "false");
    row.querySelector(".ask-choice-marker").textContent = multiple
      ? checked
        ? "[x]"
        : "[ ]"
      : checked
        ? "(•)"
        : "( )";
    const line = row.querySelector(".ask-choice-line");
    line.style.background = current ? fg : "transparent";
    line.style.color = current ? bg : fg;
    const subtitle = row.querySelector(".ask-choice-subtitle");
    if (subtitle) subtitle.style.color = rgbaFromHex(fg, 0.7);
  });
  const otherRow = askLayerEl.querySelector(".ask-other");
  if (otherRow && payload.choices.other) {
    const { selected, enabled } = payload.choices.other;
    const current = cursor === items.length;
    otherRow.classList.toggle("ask-choice-current", current);
    otherRow.setAttribute("aria-checked", selected ? "true" : "false");
    const marker = otherRow.querySelector(".ask-choice-marker");
    marker.textContent = multiple ? (selected ? "[x]" : "[ ]") : selected ? "(•)" : "( )";
    marker.style.background = current ? fg : "transparent";
    marker.style.color = current ? bg : fg;
    marker.style.opacity = enabled ? "1" : "0.4";
  }
}

// the list scrolls the least that shows the cursor row, as upstream's scrollTo does
function scrollAskCursorIntoView() {
  const list = askLayerEl?.querySelector(".ask-choices");
  const row = list?.querySelector(".ask-choice-current");
  if (!row) return;
  const area = list.getBoundingClientRect();
  const box = row.getBoundingClientRect();
  if (box.top < area.top) list.scrollTop -= area.top - box.top;
  else if (box.bottom > area.bottom) list.scrollTop += Math.min(box.bottom - area.bottom, box.top - area.top);
}

function buildAskLayer(payload) {
  const layer = document.createElement("div");
  layer.className = payload.paneId ? "ask-layer" : "ask-layer ask-session";
  layer.tabIndex = 0;
  layer.dataset.askId = payload.askId;
  layer.setAttribute("role", "dialog");
  layer.setAttribute("aria-label", payload.title);
  layer.addEventListener("keydown", onAskKeyDown);
  // focus moving between the layer and its field stays inside the question; a layer being removed
  // is reported by removeAsk, so a focusout fired during removal must stay silent
  layer.addEventListener("focusin", (ev) => {
    if (!layer.contains(ev.relatedTarget)) post({ type: "askFocus", askId: payload.askId });
  });
  layer.addEventListener("focusout", (ev) => {
    if (askLayerEl === layer && !layer.contains(ev.relatedTarget))
      post({ type: "askFocus", askId: null });
  });
  layer.addEventListener("pointerdown", (ev) => {
    if (ev.target.closest(".ask-button")) return;
    askState.releasedLayerPaneId = null;
    // a click in the field places the caret, and its focusin reports the pane as any click does
    if (ev.target.closest(".ask-input")) return;
    ev.preventDefault();
    focusAskLayer();
    if (payload.paneId) emitPaneFocus(payload.paneId);
  });

  const colors = colorsForPane(payload.paneId);
  const fg = colors.foregroundColor;
  const bg = colors.backgroundColor;
  const fontSize = askFontSize(payload.paneId);
  const cell = Math.max(8, fontSize * 0.6);

  const panel = document.createElement("div");
  panel.className = "ask-panel";
  panel.style.background = bg;
  panel.style.color = fg;
  panel.style.borderColor = rgbaFromHex(fg, 0.3);
  panel.style.fontFamily = rendererSettings.fontFamily;
  panel.style.fontSize = `${fontSize}px`;
  panel.style.padding = `${2 * cell}px`;
  panel.style.gap = `${1.5 * cell}px`;

  const title = document.createElement("div");
  title.className = "ask-title";
  title.textContent = payload.title;
  panel.appendChild(title);
  if (payload.message) {
    const message = document.createElement("div");
    message.className = "ask-message";
    message.style.color = rgbaFromHex(fg, 0.7);
    message.textContent = payload.message;
    panel.appendChild(message);
  }
  if (payload.input) panel.appendChild(buildAskInput(payload, fg, cell));
  if (payload.choices) panel.appendChild(buildAskChoices(payload, fg, cell));

  const row = document.createElement("div");
  row.className = "ask-buttons-row";
  row.style.justifyContent =
    payload.align === "left" ? "flex-start" : payload.align === "center" ? "center" : "flex-end";
  const buttons = document.createElement("div");
  buttons.className = "ask-buttons";
  buttons.style.gap = `${cell}px`;
  payload.buttons.forEach((choice, index) => {
    const button = document.createElement("button");
    button.className = choice.destructive ? "ask-button ask-destructive" : "ask-button";
    button.tabIndex = -1;
    button.style.padding = `${0.4 * cell}px ${0.5 * cell}px`;
    for (const run of choice.runs) {
      const node = run.underline ? document.createElement("u") : document.createElement("span");
      node.textContent = run.text;
      button.appendChild(node);
    }
    // answering with the mouse must not move focus
    button.addEventListener("pointerdown", (ev) => ev.preventDefault());
    button.addEventListener("click", () =>
      post({ type: "askIntent", askId: payload.askId, intent: "press", index }),
    );
    buttons.appendChild(button);
  });
  row.appendChild(buttons);
  panel.appendChild(row);
  layer.appendChild(panel);
  return layer;
}

function applyAskHighlight(payload) {
  if (!askLayerEl) return;
  const colors = colorsForPane(payload.paneId);
  const fg = colors.foregroundColor;
  const bg = colors.backgroundColor;
  askLayerEl.querySelectorAll(".ask-button").forEach((button, index) => {
    const on = index === payload.highlighted;
    button.classList.toggle("ask-highlighted", on);
    button.style.background = on ? fg : rgbaFromHex(fg, 0.12);
    button.style.color = on ? bg : fg;
  });
}

function layoutAsk(payload) {
  if (!askLayerEl) return;
  const panel = askLayerEl.querySelector(".ask-panel");
  const buttons = askLayerEl.querySelector(".ask-buttons");
  const cell = Math.max(8, askFontSize(payload.paneId) * 0.6);
  const area = askLayerEl.getBoundingClientRect();
  const maxWidth =
    typeof payload.width === "number"
      ? (area.width * payload.width) / 100
      : Math.min(area.width * 0.9, 72 * cell);
  // a question with a field takes the whole width, as upstream sizes an input form
  const fixed = typeof payload.width === "number" || payload.input != null;
  panel.style.maxWidth = `${Math.max(0, maxWidth)}px`;
  panel.style.width = fixed ? `${Math.max(0, maxWidth)}px` : "max-content";
  panel.style.maxHeight = `${Math.max(0, area.height - 2 * cell)}px`;
  buttons.classList.remove("ask-column");
  if (buttons.scrollWidth > buttons.parentElement.clientWidth + 0.5)
    buttons.classList.add("ask-column");
  const field = askLayerEl.querySelector(".ask-input");
  if (field) growAskInput(field);
}

function removeAsk() {
  if (!askLayerEl) return;
  const hadFocus = askLayerEl.contains(document.activeElement);
  const paneId = askOwnerPaneId();
  if (askResizeObserver) askResizeObserver.disconnect();
  askResizeObserver = null;
  const layer = askLayerEl;
  askLayerEl = null;
  askState = null;
  layer.remove();
  if (hadFocus) post({ type: "askFocus", askId: null });
  if (hadFocus && paneId) focusPane(paneId, false);
  reportTextFieldFocus();
}

function applyAsk(payload) {
  if (!payload) {
    removeAsk();
    return true;
  }
  const sameAsk = askState && askState.askId === payload.askId && askState.paneId === payload.paneId;
  if (!sameAsk) {
    const coveredFocus = visibleFocusedPaneId();
    removeAsk();
    const host = payload.paneId ? panes.get(payload.paneId)?.el : document.body;
    if (!host) return false;
    askLayerEl = buildAskLayer(payload);
    host.appendChild(askLayerEl);
    askState = {
      askId: payload.askId,
      paneId: payload.paneId,
      coveredPaneIds: payload.coveredPaneIds,
      releasedLayerPaneId: null,
      payload,
    };
    askResizeObserver = new ResizeObserver(() => {
      if (askState && askState.payload) layoutAsk(askState.payload);
    });
    askResizeObserver.observe(host);
    if (payload.coveredPaneIds.includes(coveredFocus)) focusAskLayer();
  } else {
    askState.payload = payload;
    updateAskCoverage(payload.coveredPaneIds);
  }
  applyAskHighlight(payload);
  applyAskChoices(payload);
  // the cursor crossing onto or off the free-form row hands the keys between its field and the layer
  if (payload.choices?.other && askLayerEl.contains(document.activeElement) && document.activeElement !== askFocusTarget())
    focusAskLayer();
  layoutAsk(payload);
  scrollAskCursorIntoView();
  return true;
}

window.addEventListener("resize", () => {
  if (askState && askState.payload) layoutAsk(askState.payload);
});

// session.hud (upstream WindowContentView+Detail.swift and hud.sh). The host wraps and sizes the
// panel; the page draws the rows it gets and reports the cell and the pane sizes the host measures
// with, so the panel on screen and the sizes `tree` reads back come from the same numbers. The panel
// is passive: it takes no focus and no pointer input.
const hudGeometryObserver = new ResizeObserver(() => scheduleHudRefresh());
hudGeometryObserver.observe(container);

// the store keeps a color as the caller sent it, and the #rrggbb rule lets the hash be left out
function hudColor(color, fallback) {
  if (typeof color !== "string") return fallback;
  if (HEX_COLOR_RE.test(color)) return color;
  return HEX_DIGITS_RE.test(color) ? `#${color}` : fallback;
}

// The store fixes a panel's font at open, as upstream reads it once, so a later session zoom does
// not resize it. Before any panel is up the host scales the renderer-font cell to the font it opens with.
function hudFontSize(payload) {
  if (payload && typeof payload.fontSize === "number" && Number.isFinite(payload.fontSize))
    return payload.fontSize;
  return rendererSettings.fontSize;
}

// HudLayout counts columns and rows in this cell: the advance of one digit and its line box
function measureHudCell(fontSize) {
  if (!hudProbeEl) {
    hudProbeEl = document.createElement("span");
    hudProbeEl.className = "hud-probe";
    hudProbeEl.setAttribute("aria-hidden", "true");
    hudProbeEl.textContent = "0";
    document.body.appendChild(hudProbeEl);
  }
  hudProbeEl.style.fontFamily = rendererSettings.fontFamily;
  hudProbeEl.style.fontSize = `${fontSize}px`;
  const rect = hudProbeEl.getBoundingClientRect();
  return { width: rect.width, height: rect.height };
}

// The panes of the base layout the page shows. The page does not know pane roles: a hidden split
// shows its right pane alone, so a single pane is reported as `pane` and the host names its role.
// Zoom and the dashboard draw no panel, and their cells are not the session's panes, so they report
// nothing.
function hudMeasuredPanes() {
  const layout = visibleLayout?.type === "layered" ? visibleLayout.base : visibleLayout;
  if (!layout || (layout.type !== "single" && layout.type !== "split")) return null;
  const [firstPaneId, rightPaneId = null] = layout.paneIds;
  return { firstPaneId, rightPaneId };
}

function hudRect(el) {
  const rect = el.getBoundingClientRect();
  return { width: rect.width, height: rect.height };
}

function hudMetricsMessage() {
  const shown = hudMeasuredPanes();
  const first = shown ? panes.get(shown.firstPaneId) : null;
  if (!first) return null;
  const right = shown.rightPaneId ? panes.get(shown.rightPaneId) : null;
  if (shown.rightPaneId && !right) return null;
  const fontSize = hudFontSize(hudState ? hudState.payload : null);
  const cell = measureHudCell(fontSize);
  const message = {
    type: "hudMetrics",
    paneId: shown.firstPaneId,
    fontSize,
    // the probe font is the drawn panel's, and the page posts nothing when the panel closes, so the
    // store reads the font of a HUD with none of its own from here
    baseFontSize: rendererSettings.fontSize,
    cellWidth: cell.width,
    cellHeight: cell.height,
    session: hudRect(container),
  };
  if (right) {
    message.left = hudRect(first.el);
    message.right = hudRect(right.el);
  } else {
    message.pane = hudRect(first.el);
  }
  return message;
}

// equal values are not posted again: the host answers new metrics with a redraw, which measures again
function reportHudMetrics() {
  const message = hudMetricsMessage();
  if (!message) return;
  const key = JSON.stringify(message);
  if (key === lastHudMetricsKey) return;
  lastHudMetricsKey = key;
  post(message);
}

// fitAndReport runs once per pane on a layout change; one refresh after the last of them is enough
function scheduleHudRefresh() {
  if (hudRefreshQueued) return;
  hudRefreshQueued = true;
  queueMicrotask(() => {
    hudRefreshQueued = false;
    if (hudState) renderHud();
    reportHudMetrics();
    reportPaneRects();
  });
}

// The window draws a page on a pane natively, over the rect this reports for the pane it covers. The
// panes are those of the base layout the page shows, or the zoomed one; the dashboard and an empty
// page show none. A pane not laid out yet has no size and is left out.
function paneRectsMessage() {
  const layout = visibleLayout?.type === "layered" ? visibleLayout.base : visibleLayout;
  const shown =
    layout && (layout.type === "single" || layout.type === "split" || layout.type === "zoomed")
      ? layout.paneIds
      : [];
  const origin = container.getBoundingClientRect();
  const rects = [];
  for (const paneId of shown) {
    const pane = panes.get(paneId);
    if (!pane) continue;
    const rect = pane.el.getBoundingClientRect();
    if (rect.width <= 0 || rect.height <= 0) continue;
    rects.push({
      paneId,
      x: rect.left - origin.left,
      y: rect.top - origin.top,
      width: rect.width,
      height: rect.height,
    });
  }
  return { type: "paneRects", panes: rects };
}

function reportPaneRects() {
  const message = paneRectsMessage();
  const key = JSON.stringify(message);
  if (key === lastPaneRectsKey) return;
  lastPaneRectsKey = key;
  post(message);
}

function hudBands(position) {
  const [vertical, horizontal] =
    position === "center" ? ["center", "center"] : String(position).split("-");
  return { vertical: HUD_BANDS[vertical] ?? 0, horizontal: HUD_BANDS[horizontal] ?? 0 };
}

// upstream OverlayPanelStyle.offset: half the room the panel and its edge margin leave on the axis,
// toward the anchor's edge
function hudOffset(extent, fraction, band, margin) {
  return band * Math.max(0, extent * ((1 - fraction) / 2 - margin));
}

function layoutHud() {
  const host = hudLayerEl.parentElement;
  if (!host) return;
  const payload = hudState.payload;
  const area = host.getBoundingClientRect();
  const width = (area.width * payload.widthPercent) / 100;
  const height =
    typeof payload.heightPoints === "number"
      ? payload.heightPoints
      : (area.height * payload.heightPercent) / 100;
  const margin = payload.sticky ? 0 : HUD_EDGE_MARGIN;
  const bands = hudBands(payload.position);
  const left =
    (area.width - width) / 2 +
    hudOffset(area.width, payload.widthPercent / 100, bands.horizontal, margin);
  const top =
    (area.height - height) / 2 +
    hudOffset(area.height, height / Math.max(area.height, 1), bands.vertical, margin);
  hudLayerEl.style.left = `${left}px`;
  hudLayerEl.style.top = `${top}px`;
  hudLayerEl.style.width = `${width}px`;
  hudLayerEl.style.height = `${height}px`;
}

function hudSpinnerGlyph() {
  const frames = hudState.payload.spinnerFrames;
  return Array.isArray(frames) && frames.length > 0
    ? frames[hudSpinnerFrame % frames.length]
    : null;
}

function buildHudRow(row, glyph, cell) {
  const el = document.createElement("div");
  el.className = row.dim ? "hud-row hud-dim" : "hud-row";
  el.style.height = `${cell.height}px`;
  el.style.lineHeight = `${cell.height}px`;
  if (glyph !== null) {
    const spinner = document.createElement("span");
    spinner.className = "hud-spinner";
    spinner.textContent = glyph;
    el.appendChild(spinner);
  }
  const text = document.createElement("span");
  text.className = "hud-text";
  text.textContent = glyph !== null ? ` ${row.text}` : row.text;
  el.appendChild(text);
  return el;
}

function renderHud() {
  const payload = hudState.payload;
  const fontSize = hudFontSize(payload);
  const cell = measureHudCell(fontSize);
  const frameRows = payload.frame ? HUD_FRAME_ROWS : 0;
  const style = hudLayerEl.style;
  style.fontFamily = rendererSettings.fontFamily;
  style.fontSize = `${fontSize}px`;
  const colors = colorsForPane(payload.paneId ?? null);
  style.background = hudColor(payload.background, colors.backgroundColor);
  style.color = hudColor(payload.foreground, colors.foregroundColor);
  style.border = payload.frame ? HUD_BORDER : "0";
  style.borderRadius = payload.frame ? `${HUD_CORNER_RADIUS_PX}px` : "0";
  style.padding =
    `${HUD_PADDING_HEIGHT_PX + frameRows * cell.height}px ` +
    `${HUD_PADDING_WIDTH_PX + HUD_FRAME_COLUMNS * cell.width}px`;
  const glyph = hudSpinnerGlyph();
  if (payload.markdown === true)
    hudLayerEl.replaceChildren(buildHudMarkdownBlock(payload.rows, glyph, cell));
  else
    hudLayerEl.replaceChildren(
      ...payload.rows.map((row, index) => buildHudRow(row, index === 0 ? glyph : null, cell)),
    );
  layoutHud();
}

function stopHudSpinner() {
  if (hudSpinnerTimer !== null) clearInterval(hudSpinnerTimer);
  hudSpinnerTimer = null;
  hudSpinnerFrame = 0;
}

function startHudSpinner() {
  const frames = hudState.payload.spinnerFrames;
  const interval = hudState.payload.spinnerInterval;
  if (!Array.isArray(frames) || frames.length < 2 || !(interval > 0)) return;
  hudSpinnerTimer = setInterval(() => {
    hudSpinnerFrame = (hudSpinnerFrame + 1) % frames.length;
    const glyph = hudLayerEl ? hudLayerEl.querySelector(".hud-spinner") : null;
    if (glyph) glyph.textContent = frames[hudSpinnerFrame];
  }, interval * 1000);
}

function removeHud() {
  stopHudSpinner();
  if (hudLayerEl) hudLayerEl.remove();
  hudLayerEl = null;
  hudState = null;
  setHudLinkHover(false);
}

function sameHudSpinnerFrames(left, right) {
  if (!Array.isArray(left) || !Array.isArray(right)) return left === right;
  return left.length === right.length && left.every((frame, index) => frame === right[index]);
}

// The revision is counted per session and this page serves every session of its window, so an
// equal revision alone can come from another session's panel. The timer is kept only when it
// would write the same frames at the same pace into the same host.
function keepsHudSpinner(payload) {
  if (hudState === null) return false;
  const shown = hudState.payload;
  return (
    hudState.revision === payload.revision &&
    (shown.paneId ?? null) === (payload.paneId ?? null) &&
    shown.spinnerInterval === payload.spinnerInterval &&
    sameHudSpinnerFrames(shown.spinnerFrames, payload.spinnerFrames)
  );
}

function applyHud(payload) {
  if (!payload) {
    removeHud();
    return true;
  }
  const host = payload.paneId ? panes.get(payload.paneId)?.el : container;
  if (!host) {
    removeHud();
    return false;
  }
  // a re-measure of the same panel keeps the spinner turning; an open or an update brings a new
  // revision and restarts it with that revision's frames
  const samePanel = keepsHudSpinner(payload);
  if (!samePanel) stopHudSpinner();
  if (!hudLayerEl) {
    hudLayerEl = document.createElement("div");
    hudLayerEl.className = "hud-layer";
  }
  if (hudLayerEl.parentElement !== host) host.appendChild(hudLayerEl);
  hudState = { revision: payload.revision, payload };
  renderHud();
  if (!samePanel) startHudSpinner();
  reportHudMetrics();
  return true;
}

// Markdown HUD rows (spec 5.3). The host lays the rows out; the page only turns runs into spans.
const HUD_RUN_CLASSES = [
  ["bold", "hud-run-bold"],
  ["italic", "hud-run-italic"],
  ["strike", "hud-run-strike"],
  ["dim", "hud-run-dim"],
  ["underline", "hud-run-underline"],
];

function buildHudRun(run) {
  const span = document.createElement("span");
  span.className = [
    "hud-run",
    ...HUD_RUN_CLASSES.filter(([key]) => run[key] === true).map(([, name]) => name),
  ].join(" ");
  if (typeof run.link === "string") {
    span.classList.add("hud-link");
    span.dataset.link = run.link;
  }
  span.textContent = run.text;
  return span;
}

// The host indents every row after the first by the spinner gutter, so only the first row gets the
// glyph and its space, as buildHudRow does for a plain row. The space is a span of its own: a row is
// a flex box, which drops a text node that holds only white space.
function buildHudMarkdownBlock(rows, glyph, cell) {
  const block = document.createElement("div");
  block.className = "hud-block";
  rows.forEach((row, index) => {
    const line = document.createElement("div");
    line.className = "hud-row";
    line.style.height = `${cell.height}px`;
    line.style.lineHeight = `${cell.height}px`;
    if (index === 0 && glyph !== null) {
      const spinner = document.createElement("span");
      spinner.className = "hud-spinner";
      spinner.textContent = glyph;
      const gap = document.createElement("span");
      gap.textContent = " ";
      line.append(spinner, gap);
    }
    for (const run of Array.isArray(row.runs) ? row.runs : []) line.appendChild(buildHudRun(run));
    block.appendChild(line);
  });
  return block;
}

// Ctrl+click stands in for upstream's command-click (HudLinkClick.swift). The panel keeps
// pointer-events: none, so hit testing never finds it: the panel and its links are found by rectangle.
// As upstream, the press is consumed with its release anywhere over the panel, link or not.
let hudPressState = null; // "down" until the release, then "up" until the click that follows it
let hudPointer = null; // the last pointer position, for the cursor when only Ctrl changes

function insideRect(rect, x, y) {
  return x >= rect.left && x < rect.right && y >= rect.top && y < rect.bottom;
}

// the layer is the panel itself, so its rectangle is the panel's
function hudPanelContains(x, y) {
  return hudLayerEl !== null && insideRect(hudLayerEl.getBoundingClientRect(), x, y);
}

function hudLinkAt(x, y) {
  if (!hudLayerEl) return null;
  for (const span of hudLayerEl.querySelectorAll(".hud-link")) {
    for (const rect of span.getClientRects()) if (insideRect(rect, x, y)) return span.dataset.link;
  }
  return null;
}

function isHudLinkChord(ev) {
  return ev.ctrlKey && !ev.shiftKey && !ev.altKey && !ev.metaKey;
}

// a question drawn above the HUD and the search bar keep their own clicks
function hudOwnsPointAt(target, x, y) {
  return (
    target instanceof Element &&
    target.closest(".ask-layer, #search-bar") === null &&
    hudPanelContains(x, y)
  );
}

function consumeHudEvent(ev) {
  ev.preventDefault();
  ev.stopPropagation();
}

function onHudPointerDown(ev) {
  hudPressState = null;
  if (ev.button !== 0 || !isHudLinkChord(ev) || !hudOwnsPointAt(ev.target, ev.clientX, ev.clientY)) return;
  consumeHudEvent(ev);
  hudPressState = "down";
  const url = hudLinkAt(ev.clientX, ev.clientY);
  if (url) post({ type: "hudLink", url });
}

function onHudPointerUp(ev) {
  if (hudPressState !== "down") return;
  consumeHudEvent(ev);
  hudPressState = "up";
}

function onHudClick(ev) {
  if (hudPressState !== "up") return;
  consumeHudEvent(ev);
  hudPressState = null;
}

function setHudLinkHover(on) {
  document.documentElement.classList.toggle("hud-link-hover", on);
}

function updateHudLinkHover(chordHeld) {
  if (!chordHeld || !hudLayerEl || hudPointer === null) {
    setHudLinkHover(false);
    return;
  }
  const { x, y } = hudPointer;
  setHudLinkHover(hudOwnsPointAt(document.elementFromPoint(x, y), x, y) && hudLinkAt(x, y) !== null);
}

document.addEventListener("pointerdown", onHudPointerDown, true);
document.addEventListener("pointerup", onHudPointerUp, true);
document.addEventListener("pointercancel", () => { hudPressState = null; }, true);
document.addEventListener("click", onHudClick, true);
document.addEventListener(
  "pointermove",
  (ev) => {
    hudPointer = { x: ev.clientX, y: ev.clientY };
    updateHudLinkHover(isHudLinkChord(ev));
  },
  { capture: true, passive: true },
);
document.addEventListener(
  "keydown",
  (ev) => {
    if (ev.key === "Control") updateHudLinkHover(isHudLinkChord(ev));
  },
  true,
);
document.addEventListener(
  "keyup",
  (ev) => {
    if (ev.key === "Control") updateHudLinkHover(false);
  },
  true,
);
window.addEventListener("blur", () => setHudLinkHover(false));

// upstream SessionSwitcher's key monitor: Ctrl+Tab and Ctrl+Shift+Tab are always the switcher's
// (keymap.conf cannot bind them), Esc only while a switch is in progress
function routeSwitcherKey(paneId, ev) {
  if (ev.key === "Tab" && ev.ctrlKey) {
    switcherActive = true;
    post({ type: "switcher", paneId, key: ev.shiftKey ? "reverseTab" : "tab" });
    return true;
  }
  if (ev.key === "Escape" && switcherActive) {
    switcherActive = false;
    post({ type: "switcher", paneId, key: "escape" });
    return true;
  }
  return false;
}

// releasing Ctrl commits the switch; on the document, so it is seen whichever pane has the keys
document.addEventListener(
  "keyup",
  (ev) => {
    if (ev.key !== "Control" || !switcherActive) return;
    switcherActive = false;
    post({ type: "switcher", key: "controlReleased" });
  },
  true,
);

function samePhysicalChord(left, right) {
  return (
    left.ctrl === right.ctrl &&
    left.alt === right.alt &&
    left.shift === right.shift &&
    left.key === right.key
  );
}

function routeKeyboardShortcuts(ev) {
  if (ev.key !== "F1" || !ev.ctrlKey || !ev.shiftKey || ev.altKey || ev.metaKey)
    return false;
  resetCustomLeader();
  post({ type: "keyboardShortcuts" });
  ev.preventDefault();
  ev.stopPropagation();
  return true;
}

document.addEventListener("keydown", routeKeyboardShortcuts, true);

function isChordPrefix(prefix, chords) {
  if (prefix.length > chords.length) return false;
  return prefix.every((chord, index) =>
    samePhysicalChord(chord, chords[index]),
  );
}

// Drops the half-typed leader and closes the repeat window.
function resetCustomLeader() {
  armedCustomChords = [];
  repeatPrefix = null;
  heldRepeatKey = null;
  if (customLeaderTimer !== null) clearTimeout(customLeaderTimer);
  customLeaderTimer = null;
}

function armCustomLeader(chords) {
  resetCustomLeader();
  armedCustomChords = chords;
  customLeaderTimer = setTimeout(resetCustomLeader, customLeaderTimeoutMs);
}

const keyId = (ev) => ev.code || ev.key;

// Only a fresh press: the program saw the press of a key held before the modifier went down, so it gets
// that key's release.
function takeChordKey(ev) {
  if (!ev.repeat) chordKeys.add(keyId(ev));
}

// a key a chord took goes on repeating after its modifier is up, in whichever pane the chord moved to
const isChordKeyRepeat = (ev) => ev.repeat && chordKeys.has(keyId(ev));

// Escape drops a half-typed leader and goes no further.
function abandonLeader(ev) {
  if (ev.key !== "Escape" || armedCustomChords.length === 0) return false;
  resetCustomLeader();
  consumedKeys.add(keyId(ev));
  return true;
}

function isRepeatTail(ev) {
  const key = keymapKey(ev);
  if (repeatPrefix === null || key === null) return false;
  const candidate = [...repeatPrefix, { ctrl: ev.ctrlKey, alt: ev.altKey, shift: ev.shiftKey, key }];
  return customHotkeyBindings.some(
    (binding) =>
      binding.repeats &&
      binding.chords.length === candidate.length &&
      isChordPrefix(candidate, binding.chords),
  );
}

const MODIFIER_KEYS = new Set(["Control", "Shift", "Alt", "AltGraph", "Meta", "CapsLock"]);

// Runs before every other key handler, whichever element has the keys. After it an open repeat window
// means that the key is a live tail or a bare modifier.
document.addEventListener(
  "keydown",
  (ev) => {
    const inTerminal =
      visibleLayout?.type === "dashboard" ||
      !!ev.target?.classList?.contains("xterm-helper-textarea");
    if (!inTerminal) resetCustomLeader();
    const liveTail = isRepeatTail(ev);
    if (ev.repeat && consumedKeys.has(keyId(ev))) {
      if (liveTail) return;
      ev.preventDefault();
      ev.stopImmediatePropagation();
      return;
    }
    // a release can happen outside the page, so a fresh press starts anew
    consumedKeys.delete(keyId(ev));
    if (!ev.repeat) chordKeys.delete(keyId(ev));
    if (repeatPrefix !== null && !liveTail && !MODIFIER_KEYS.has(ev.key)) resetCustomLeader();
  },
  true,
);

document.addEventListener(
  "keyup",
  (ev) => {
    if (heldRepeatKey === null || heldRepeatKey !== keyId(ev)) return;
    heldRepeatKey = null;
    customLeaderTimer = setTimeout(resetCustomLeader, repeatTimeoutMs);
  },
  true,
);

// the release of a held tail never arrives from another window
window.addEventListener("blur", () => {
  if (repeatPrefix !== null) resetCustomLeader();
});

function processCustomChord(ev, paneId, chord, dashboard = false) {
  const handled = matchCustomChord(ev, paneId, chord, true, dashboard);
  if (handled) consumedKeys.add(keyId(ev));
  return handled;
}

function matchCustomChord(ev, paneId, chord, allowRootRetry, dashboard) {
  const candidate = [...(repeatPrefix ?? armedCustomChords), chord];
  const exact = customHotkeyBindings.find(
    (binding) =>
      binding.chords.length === candidate.length &&
      isChordPrefix(candidate, binding.chords),
  );
  if (exact) {
    resetCustomLeader();
    if (exact.repeats && candidate.length > 1) {
      repeatPrefix = candidate.slice(0, -1);
      heldRepeatKey = keyId(ev);
    }
    if (exact.action) {
      const term = panes.get(paneId)?.term;
      if (exact.layoutStep && term && !dashboard) postLayoutStep(paneId, term, exact.layoutStep);
      else post({ type: "builtinSequence", paneId, generation: hotkeyGeneration, action: exact.action });
      return true;
    }
    const message = {
      type: "customHotkey",
      paneId,
      generation: hotkeyGeneration,
      customCommandId: exact.commandId,
      ctrl: chord.ctrl,
      alt: chord.alt,
      shift: chord.shift,
      key: chord.key,
    };
    if (dashboard) message.dashboard = true;
    post(message);
    return true;
  }

  if (
    customHotkeyBindings.some(
      (binding) =>
        candidate.length < binding.chords.length &&
        isChordPrefix(candidate, binding.chords),
    )
  ) {
    armCustomLeader(candidate);
    return true;
  }

  const wasArmed = armedCustomChords.length > 0;
  resetCustomLeader();
  return wasArmed && allowRootRetry
    ? matchCustomChord(ev, paneId, chord, false, dashboard)
    : false;
}

function validatePhysicalChord(chord) {
  return (
    chord &&
    typeof chord === "object" &&
    typeof chord.ctrl === "boolean" &&
    typeof chord.alt === "boolean" &&
    typeof chord.shift === "boolean" &&
    typeof chord.key === "string" &&
    chord.key.length > 0
  );
}

function validateLayoutChord(chord) {
  return (
    validatePhysicalChord(chord) &&
    (chord.step === "convert" || chord.step === "revert")
  );
}

const validateRepeats = (binding) =>
  [undefined, null, true, false].includes(binding.repeats);

function validateBuiltinSequence(sequence) {
  return (
    sequence &&
    typeof sequence.action === "string" &&
    sequence.action.length > 0 &&
    Array.isArray(sequence.chords) &&
    sequence.chords.length > 0 &&
    sequence.chords.every(validatePhysicalChord) &&
    validateRepeats(sequence) &&
    [undefined, null, "convert", "revert"].includes(sequence.layoutStep)
  );
}

function setHotkeyManifest(manifest) {
  if (!manifest || typeof manifest !== "object") return false;
  if (!Number.isSafeInteger(manifest.generation) || manifest.generation < 0)
    return false;
  if (manifest.generation < hotkeyGeneration) return false;
  if (
    !Number.isSafeInteger(manifest.leaderTimeoutMs) ||
    manifest.leaderTimeoutMs <= 0 ||
    (manifest.repeatTimeoutMs !== undefined &&
      (!Number.isSafeInteger(manifest.repeatTimeoutMs) ||
        manifest.repeatTimeoutMs <= 0)) ||
    !Array.isArray(manifest.builtinSingles) ||
    !manifest.builtinSingles.every(validatePhysicalChord) ||
    (manifest.zoomPassthroughSingles !== undefined &&
      (!Array.isArray(manifest.zoomPassthroughSingles) ||
        !manifest.zoomPassthroughSingles.every(validatePhysicalChord))) ||
    (manifest.dashboardPassthroughSingles !== undefined &&
      (!Array.isArray(manifest.dashboardPassthroughSingles) ||
        !manifest.dashboardPassthroughSingles.every(validatePhysicalChord))) ||
    (manifest.layoutChords !== undefined &&
      (!Array.isArray(manifest.layoutChords) ||
        !manifest.layoutChords.every(validateLayoutChord))) ||
    (manifest.builtinSequences !== undefined &&
      (!Array.isArray(manifest.builtinSequences) ||
        !manifest.builtinSequences.every(validateBuiltinSequence))) ||
    !Array.isArray(manifest.customBindings)
  )
    return false;

  const customBindings = [];
  for (const binding of manifest.customBindings) {
    if (
      !binding ||
      typeof binding.commandId !== "string" ||
      binding.commandId.length === 0 ||
      !Array.isArray(binding.chords) ||
      binding.chords.length === 0 ||
      !binding.chords.every(validatePhysicalChord) ||
      !validateRepeats(binding)
    )
      return false;
    customBindings.push({
      commandId: binding.commandId,
      repeats: !!binding.repeats,
      chords: binding.chords.map((chord) => ({ ...chord })),
    });
  }

  const bindings = customBindings.concat(
    (manifest.builtinSequences || []).map(({ action, chords, layoutStep, repeats }) => ({
      action,
      layoutStep,
      repeats: !!repeats,
      chords: chords.map((chord) => ({ ...chord })),
    })),
  );
  // the host also sends the manifest when an action enters or leaves the zoom: such an action keeps
  // its repeat window
  if (repeatPrefix === null || JSON.stringify(bindings) !== JSON.stringify(customHotkeyBindings))
    resetCustomLeader();
  hotkeyGeneration = manifest.generation;
  customLeaderTimeoutMs = manifest.leaderTimeoutMs;
  repeatTimeoutMs = manifest.repeatTimeoutMs ?? 500;
  interceptChords = manifest.builtinSingles.map((chord) => ({ ...chord }));
  zoomPassthroughChords = (manifest.zoomPassthroughSingles || []).map(
    (chord) => ({ ...chord }),
  );
  dashboardPassthroughChords = (manifest.dashboardPassthroughSingles || []).map(
    (chord) => ({ ...chord }),
  );
  layoutChords = (manifest.layoutChords || []).map((chord) => ({ ...chord }));
  customHotkeyBindings = bindings;
  return true;
}

const post = (msg) => window.chrome.webview.postMessage(msg);

function layoutStepOf(chord) {
  return layoutChords.find((candidate) => samePhysicalChord(candidate, chord))?.step;
}

// The line is read at the key press, untrimmed: a trailing space is part of the word's end on screen.
function postLayoutStep(paneId, term, step) {
  const buffer = term.buffer.active;
  const line = buffer.getLine(buffer.baseY + buffer.cursorY);
  post({
    type: "layoutStep",
    paneId,
    generation: hotkeyGeneration,
    step,
    textBeforeCursor: line ? line.translateToString(false, 0, buffer.cursorX) : "",
    lineWrapped: line ? line.isWrapped : false,
  });
}

// The host clears the typing journal on it: it arrives before the data of the paste it announces.
const postPasted = (paneId) => post({ type: "pasted", paneId });

// Copy on select (docs/PLATFORM-NOTES.md "Selection buffer and middle-click paste"): a left press
// in a pane arms it, and the release - anywhere, a drag can leave the pane - hands the finished
// selection to the host. The copy waits a tick so xterm has settled the selection on its own
// mouseup. A search match also selects text but never passes through here, so it is not copied.
let selectionPressPaneId = null;

function postSelectionCopied(paneId) {
  if (rendererSettings.copyOnSelect === "off") return;
  const pane = panes.get(paneId);
  const text = pane ? pane.term.getSelection() : "";
  if (text) post({ type: "selectionCopied", paneId, text });
}

// The program gets the mouse while it has reporting on; Shift takes it back for the terminal,
// the same override xterm applies to selection.
function mouseReported(term, ev) {
  return term.modes.mouseTrackingMode !== "none" && !ev.shiftKey;
}

document.addEventListener(
  "mouseup",
  (ev) => {
    if (ev.button !== 0 || selectionPressPaneId === null) return;
    const paneId = selectionPressPaneId;
    selectionPressPaneId = null;
    setTimeout(() => postSelectionCopied(paneId), 0);
  },
  true,
);

document.addEventListener("keydown", onDashboardKeyDown, true);
container.addEventListener("pointerdown", onDashboardPointerDown, true);
container.addEventListener("click", onDashboardClick, true);

if (searchInputEl) {
  searchInputEl.addEventListener("input", () => runSearchFromBar("next", true));
  searchInputEl.addEventListener("keydown", (ev) => {
    if (ev.key === "Escape") {
      const paneId = searchBarEl ? searchBarEl.dataset.paneId : null;
      if (paneId && closeSearch(paneId, true))
        post({ type: "searchClosed", paneId });
      ev.preventDefault();
      ev.stopPropagation();
      return;
    }
    if (ev.key === "Enter") {
      runSearchFromBar(ev.shiftKey ? "prev" : "next", false);
      ev.preventDefault();
      ev.stopPropagation();
    }
  });
}
if (searchPreviousEl)
  searchPreviousEl.addEventListener("click", () =>
    runSearchFromBar("prev", false),
  );
if (searchNextEl)
  searchNextEl.addEventListener("click", () => runSearchFromBar("next", false));
if (searchCloseEl) {
  searchCloseEl.addEventListener("click", () => {
    const paneId = searchBarEl ? searchBarEl.dataset.paneId : null;
    if (paneId && closeSearch(paneId, true))
      post({ type: "searchClosed", paneId });
  });
}

const b64ToBytes = (b64) => {
  const bin = atob(b64);
  const bytes = new Uint8Array(bin.length);
  for (let i = 0; i < bin.length; i++) bytes[i] = bin.charCodeAt(i);
  return bytes;
};

// Ctrl+click opens a link; Ctrl+Shift+click opens a web link in the browser whatever the link mode
function terminalLinkModifier(ev) {
  return ev.ctrlKey && !ev.altKey && !ev.metaKey;
}

function activateTerminalLink(paneId, ev, target, allowPathFallback = false) {
  if (ev.button !== 0 || !terminalLinkModifier(ev) || !panes.has(paneId)) return;
  post({ type: "terminalLink", paneId, url: target, allowPathFallback, browser: ev.shiftKey });
}

// Match Ghostty's explicit-scheme branch, including its optional bracketed suffix and
// trailing-punctuation rule. The host rejects schemes outside the open/reveal allowlist.
const TERMINAL_URL_RE = /(https?:\/\/|mailto:|ftp:\/\/|file:|ssh:|git:\/\/|ssh:\/\/|tel:|magnet:|ipfs:\/\/|ipns:\/\/|gemini:\/\/|gopher:\/\/|news:)(?:\[[0-9a-fA-F:]+\](?::[0-9]+)?|[\p{L}\p{N}_\-.~:/?#@!$&*+,;=%]+(?:[([][\p{L}\p{N}_]*[)\]])?)+/gu;
// A drive path, or a path from the home directory as upstream LinkPolicy.isBarePath (#844) reads one. The
// tilde starts a word, so `archive-~\readme.md` stays one relative path.
const TERMINAL_DRIVE_RE = /(?:(?<![\p{L}\p{N}_\\/:])[A-Za-z]:|(?<![^\s"'`(\[<])~)[\\/]/gu;
// The colon of the next drive ends an unquoted path; a home path has none, so the space before it, or
// before its opening bracket, does.
const TERMINAL_UNQUOTED_PATH_END_RE = / {2,}|["'`<>|?*:\t\r\n]|[.,;!?](?=\s|$)|\s(?=[(\[]?~[\\/])/u;
// Unlike a drive path, an unquoted relative path ends at any space: `src/a.cs docs/b.cs` is two links.
const TERMINAL_RELATIVE_PATH_END_RE = /[\s"'`<>|?*:]|[.,;!?](?=\s|$)/gu;
// A relative path as upstream LinkPolicy.isRelativeSpelling (#874) reads one: a first segment before a
// separator, with no colon and no leading tilde. It starts a word, or follows a quote or an opening bracket
// that itself starts a word, so `packages(v2)/readme.md` does not link `v2)/readme.md`. The first segment
// holds no opening bracket either, so a line of `f(f(f(` is not rescanned from each one.
const TERMINAL_RELATIVE_RE = /(?<![^\s"'`(\[<])(?<![^\s"'`<][(\[])[^\s\\/:"'`<>|?*~(\[][^\s\\/:"'`<>|?*(\[]*[\\/]/gu;
// A quoted relative path keeps the spaces after its first separator, and the other two quote characters.
// Its quotes stand apart from words, so the apostrophes of "don't" and "it's" do not pair up.
const TERMINAL_QUOTED_RE = /(?<![^\s(\[<])(["'`])((?:(?!\1)[^\r\n])+)\1(?=$|[\s.,;:!?)\]>])/gu;

function isRelativeSpelling(text) {
  const separator = text.search(/[\\/]/u);
  return separator > 0 && separator < text.length - 1
    && !text.slice(0, separator).includes(":") && text[0] !== "~";
}

function insideMatch(matches, index) {
  return matches.some(link => index >= link.start && index < link.end);
}

// A comma or semicolon between a file name and a relative path with its own name separates a list; in
// "notes, draft.md", "docs\, draft\notes.md" or "notes, draft\" it is part of a name.
const TERMINAL_RELATIVE_LIST_RE = /[^\s\\/][,;]\s+[^\s\\/:"'`<>|?*~(\[][^\s\\/:"'`<>|?*(\[]*[\\/][^\s\\/,;"'`]/u;

// A quoted phrase such as `cat inbox\x.md` or a list such as "src/a.cs, docs/b.cs" is prose, not a
// path: the paths in it are found on their own. nextStart is where the next earlier link starts.
function isQuotedRelativePath(start, content, nextStart) {
  const separator = content.search(/[\\/]/u);
  return isRelativeSpelling(content) && !/\s/u.test(content.slice(0, separator))
    && !TERMINAL_RELATIVE_LIST_RE.test(content) && nextStart >= start + content.length;
}

// Walks links sorted by start for tokens that come in start order: each link is passed once.
function earlierLinks(matches) {
  const sorted = matches.slice().sort((a, b) => a.start - b.start);
  let next = 0;
  return start => {
    while (next < sorted.length && sorted[next].end <= start) next++;
    return sorted[next];
  };
}

// prefixLength is the part of the path that is always kept: a drive, or a relative first segment, with
// its separator.
function unquotedPathEnd(text, start, prefixLength, matches) {
  const rest = text.slice(start + prefixLength);
  const boundary = rest.search(TERMINAL_UNQUOTED_PATH_END_RE);
  let end = boundary < 0 ? text.length : start + prefixLength + boundary;
  for (const link of matches) {
    if (link.start >= start + prefixLength && link.start < end) end = link.start;
  }
  const lastSep = Math.max(
    text.lastIndexOf("\\", end - 1),
    text.lastIndexOf("/", end - 1),
  );
  const leafSpace = text.slice(lastSep + 1, end).search(/\s/u);
  if (leafSpace >= 0) end = lastSep + 1 + leafSpace;
  return trimUnquotedPathEnd(text, start, end, prefixLength);
}

// limit is where the next link of an earlier pass starts. The end is searched from the token on, so a
// line of thousands of paths costs time in its length, not in its length times the number of paths.
function relativePathEnd(text, start, prefixLength, limit) {
  TERMINAL_RELATIVE_PATH_END_RE.lastIndex = start + prefixLength;
  const boundary = TERMINAL_RELATIVE_PATH_END_RE.exec(text);
  const end = Math.min(boundary ? boundary.index : text.length, limit);
  return trimUnquotedPathEnd(text, start, end, prefixLength);
}

function trimUnquotedPathEnd(text, start, end, prefixLength) {
  let openParens = 0, closeParens = 0, openBrackets = 0, closeBrackets = 0;
  for (let i = start; i < end; i++) {
    const ch = text[i];
    if (ch === "(") openParens++;
    else if (ch === ")") closeParens++;
    else if (ch === "[") openBrackets++;
    else if (ch === "]") closeBrackets++;
  }
  while (end > start + prefixLength) {
    const last = text[end - 1];
    if (/[\s,.;:!?]/u.test(last)) {
      end--;
    } else if (last === ")" && closeParens > openParens) {
      closeParens--;
      end--;
    } else if (last === "]" && closeBrackets > openBrackets) {
      closeBrackets--;
      end--;
    } else {
      break;
    }
  }
  return end;
}

function terminalLinkMatches(text) {
  const matches = [];
  for (const match of text.matchAll(TERMINAL_URL_RE)) {
    const start = match.index;
    const body = start + match[1].length;
    let end = start + match[0].length;
    // Reject punctuation-only bodies without making nested regex repetitions backtrack.
    while (end > body && (text[end - 1] === "," || text[end - 1] === ".")) end--;
    if (end > body) matches.push({ start, end, text: text.slice(start, end) });
  }
  for (const match of text.matchAll(TERMINAL_DRIVE_RE)) {
    const start = match.index;
    if (insideMatch(matches, start)) continue;
    const quote = text[start - 1];
    const quoted = quote === '"' || quote === "'" || quote === "`";
    let end;
    if (quoted) {
      end = text.indexOf(quote, start);
      if (end < 0) continue;
    } else {
      end = unquotedPathEnd(text, start, match[0].length, matches);
    }
    if (end >= start + match[0].length)
      matches.push({ start, end, text: text.slice(start, end), allowPathFallback: !quoted });
  }
  const beforeQuoted = earlierLinks(matches);
  for (const match of text.matchAll(TERMINAL_QUOTED_RE)) {
    const start = match.index + 1;
    const following = beforeQuoted(start);
    if (!(following && following.start <= start)
        && isQuotedRelativePath(start, match[2], following ? following.start : text.length))
      matches.push({ start, end: start + match[2].length, text: match[2], allowPathFallback: false });
  }
  const beforeRelative = earlierLinks(matches);
  let lastEnd = 0;
  for (const match of text.matchAll(TERMINAL_RELATIVE_RE)) {
    const start = match.index;
    const following = beforeRelative(start);
    if (start < lastEnd || (following && following.start <= start)) continue;
    const end = relativePathEnd(text, start, match[0].length, following ? following.start : text.length);
    if (end > start + match[0].length) {
      matches.push({ start, end, text: text.slice(start, end), allowPathFallback: true });
      lastEnd = end;
    }
  }
  return matches.sort((a, b) => a.start - b.start);
}

function terminalLineLinks(term, y, activate, hover, leave) {
  const buffer = term.buffer.active;
  let first = y - 1;
  if (!buffer.getLine(first)) return [];
  while (first > 0 && buffer.getLine(first).isWrapped) first--;
  let last = y - 1;
  while (last + 1 < buffer.length && buffer.getLine(last + 1).isWrapped) last++;
  let text = "";
  const cells = [];
  for (let row = first; row <= last; row++) {
    const line = buffer.getLine(row);
    for (let col = 0; col < line.length; col++) {
      const cell = line.getCell(col);
      const width = cell.getWidth();
      if (width === 0) continue;
      // A wide glyph pushed to the next row leaves an empty padding cell, not a space.
      if (col === line.length - 1 && cell.getChars() === "" && row < last
          && buffer.getLine(row + 1).getCell(0).getWidth() === 2) continue;
      const chars = cell.getChars() || " ";
      for (let i = 0; i < chars.length; i++)
        cells.push({ x: col + 1, y: row + 1, endX: col + width });
      text += chars;
    }
  }
  return terminalLinkMatches(text).flatMap(match => {
    const start = cells[match.start];
    const end = cells[match.end - 1];
    if (y < start.y || y > end.y) return [];
    const link = {
      text: match.text,
      allowPathFallback: match.allowPathFallback === true,
      range: { start: { x: start.x, y: start.y }, end: { x: end.endX, y: end.y } },
      decorations: { underline: false, pointerCursor: false },
      activate: activate && ((ev, target) => activate(ev, target, match.allowPathFallback === true)),
      hover: (ev, target) => hover(ev, target, link),
      leave,
    };
    return [link];
  });
}

function terminalLinkAtPointer(pane, ev) {
  const term = pane.term;
  const screen = term.element.querySelector(".xterm-screen");
  const rect = screen.getBoundingClientRect();
  if (ev.clientX < rect.left || ev.clientX >= rect.right
      || ev.clientY < rect.top || ev.clientY >= rect.bottom) return null;
  const x = Math.floor((ev.clientX - rect.left) * term.cols / rect.width) + 1;
  const y = Math.floor((ev.clientY - rect.top) * term.rows / rect.height)
    + term.buffer.active.viewportY + 1;
  const cell = term.buffer.active.getLine(y - 1)?.getCell(x - 1);
  const urlId = cell?.extended?.urlId;
  // The pinned xterm exposes OSC 8 IDs on cells, but its target registry is internal.
  const link = !urlId && terminalLineLinks(term, y).find(link =>
        (y > link.range.start.y || x >= link.range.start.x)
        && (y < link.range.end.y || x <= link.range.end.x));
  const target = urlId ? term._core._oscLinkService.getLinkData(urlId)?.uri : link?.text;
  return target ? { target, x, y, allowPathFallback: link?.allowPathFallback === true } : null;
}

function installTerminalLinks(paneId, pane) {
  const activate = (ev, target, allowPathFallback = false) =>
    activateTerminalLink(paneId, ev, target, allowPathFallback);
  const hover = (ev, target, link) => {
    pane.hoveredLink = target;
    pane.hoveredDetectedLink = link;
    updateTerminalLinkModifier(pane, ev);
  };
  const leave = () => {
    pane.hoveredLink = null;
    pane.hoveredDetectedLink = null;
  };
  pane.term.options.linkHandler = {
    activate: (ev, target) => activate(ev, target),
    hover, leave, allowNonHttpProtocols: true,
  };
  pane.linkProvider = {
    provideLinks: (y, callback) => callback(terminalLineLinks(pane.term, y, activate, hover, leave)),
  };
  pane.term.registerLinkProvider(pane.linkProvider);
  pane.el.addEventListener("mousemove", ev => updateTerminalLinkModifier(pane, ev), true);

  // A link gesture must not also send a mouse report to the foreground program.
  let press = null;
  let consumed = false;
  pane.el.addEventListener("mousedown", ev => {
    press = null;
    consumed = false;
    if (ev.button !== 0 || !terminalLinkModifier(ev)
        || !ev.target.closest(".xterm-screen")) return;
    press = terminalLinkAtPointer(pane, ev);
    if (!press) return;
    consumed = true;
    ev.preventDefault();
    ev.stopImmediatePropagation();
  }, true);
  pane.el.addEventListener("mouseup", ev => {
    if (!press) return;
    const previous = press;
    press = null;
    ev.preventDefault();
    ev.stopImmediatePropagation();
    const current = terminalLinkAtPointer(pane, ev);
    if (current && previous.target === current.target
        && previous.allowPathFallback === current.allowPathFallback
        && previous.x === current.x && previous.y === current.y)
      activate(ev, previous.target, previous.allowPathFallback);
  }, true);
  pane.el.addEventListener("click", ev => {
    if (!consumed) return;
    consumed = false;
    ev.preventDefault();
    ev.stopImmediatePropagation();
  }, true);
}

function updateTerminalLinkModifier(pane, ev) {
  const link = pane.hoveredDetectedLink;
  if (!link) return;
  link.decorations.underline = terminalLinkModifier(ev);
  link.decorations.pointerCursor = terminalLinkModifier(ev);
}

for (const event of ["keydown", "keyup"])
  document.addEventListener(event, ev => {
    for (const pane of panes.values()) updateTerminalLinkModifier(pane, ev);
  }, true);

// xterm.js parses in time slices and keeps up to 50 parsed chunks at the front of its write queue. flushSync,
// which resize calls, starts at the front, so it would parse them again: drop them first. Their callbacks ran.
function flushOnlyUnparsedOutput(term) {
  const queue = term._core._writeBuffer;
  const flushSync = queue.flushSync;
  queue.flushSync = () => {
    // called from inside a running flushSync: it returns at once, and the one that runs counts on the queue as it is
    if (!queue._isSyncWriting) {
      queue._writeBuffer.splice(0, queue._bufferOffset);
      queue._callbacks.splice(0, queue._bufferOffset);
      queue._bufferOffset = 0;
    }
    flushSync.call(queue);
  };
}

function openPane(paneId, opts) {
  if (panes.has(paneId)) return null;
  const el = document.createElement("div");
  el.className = "pane";
  el.dataset.paneId = paneId;
  el.style.display = "none";
  container.appendChild(el);
  hudGeometryObserver.observe(el);
  const washEl = document.createElement("div");
  washEl.className = "pane-wash";
  el.appendChild(washEl);

  // a pane of a themed workspace opens in that theme, so it never shows the global one first
  const themeOverride = normalizePaneTheme(opts && opts.theme ? opts.theme : null);
  const term = new Terminal(
    buildTerminalOptions(
      paneSettings({ themeOverride }, rendererSettings),
      opts && typeof opts.fontSize === "number" ? opts.fontSize : null,
    ),
  );
  flushOnlyUnparsedOutput(term);
  const fitAddon = new FitAddon.FitAddon();
  const searchAddon = new SearchAddon.SearchAddon();
  const serializeAddon = new SerializeAddon.SerializeAddon();
  term.loadAddon(fitAddon);
  term.loadAddon(searchAddon);
  term.loadAddon(serializeAddon);

  const pane = {
    term,
    fitAddon,
    searchAddon,
    serializeAddon,
    sessionFontSize: term.options.fontSize,
    cursorBlinkSetting: cursorBlinkSettingOf(rendererSettings),
    overlayBackgroundColor: null,
    themeOverride,
    // the session background (agterm.applyPaneBackgrounds) and the layer that draws it
    watermark: null,
    watermarkEl: null,
    washEl,
    lastSearch: { index: -1, count: 0 },
    appliedSearch: { needle: "", selected: null },
    el,
    // The PowerShell integration's readline marker (OSC 7777), heard only in a pane the host
    // started with that integration. readline: PSReadLine reads input now; readlinePaste: the key
    // that runs its Paste function. rewrittenKeys: event.code of a pressed key the page sent in
    // its own form → the release to send for it ("" for none).
    readlineListening: !!(opts && opts.readlineMarker),
    readline: false,
    readlinePaste: null,
    rewrittenKeys: new Map(),
    // modifyOtherKeys level the program set with CSI > 4 ; level m (0 = off)
    modifyOtherKeys: 0,
    // {title, uris} while recorded output is parsed again: what to report after it, instead of every report
    replayReports: null,
  };
  const postLive = (message) => {
    if (!pane.replayReports) post(message);
    else if (message.type === "title") pane.replayReports.title = message.title;
    else if (message.type === "cwd") {
      // the host decides which report names a local directory, so it gets all of them, the last one last
      pane.replayReports.uris.delete(message.uri);
      pane.replayReports.uris.add(message.uri);
    }
  };
  panes.set(paneId, pane);
  installTerminalLinks(paneId, pane);

  // measure hidden panes too: render into the (visible-sized) container while display:none is
  // only toggled after open — xterm needs a laid-out element, so flip on, open+fit, restore.
  el.style.display = "block";
  term.open(el);

  const webgl2Available = probeWebgl2Availability();
  const webglAddonConstructor = getWebglAddonConstructor();
  const webglAddonAvailable = webglAddonConstructor !== null;
  pane.webgl2Available = webgl2Available;
  pane.webglAddonAvailable = webglAddonAvailable;
  pane.rendererBackend = "builtIn";
  pane.webglAddon = null;

  if (webgl2Available && webglAddonAvailable) {
    try {
      const webglAddon = new webglAddonConstructor();
      term.loadAddon(webglAddon);
      pane.webglAddon = webglAddon;
      pane.rendererBackend = "webgl";
      if (typeof webglAddon.onContextLoss === "function") {
        webglAddon.onContextLoss(() => {
          try {
            webglAddon.dispose();
          } catch {
            // Keep pane alive even if addon cleanup fails.
          }
          pane.webglAddon = null;
          pane.rendererBackend = "builtIn";
        });
      }
    } catch {
      pane.webglAddon = null;
      pane.rendererBackend = "builtIn";
    }
  }

  // win32-input-mode decides the encoding only while both the pane option (off while a program
  // has kitty keyboard flags pushed) and the program's DECSET 9001 are on
  const win32Encodes = () =>
    !!term.options.vtExtensions?.win32InputMode && !!term.modes.win32InputMode;

  // While PSReadLine reads input, a paste goes to its Paste function: it reads the clipboard
  // itself and inserts the text as one edit, so one Ctrl+Z undoes the whole paste and a newline
  // does not run the line. Typed in by the app, each character would be its own undo step.
  // code is the pressed key, whose release is then sent in the same form (or not at all).
  const sendReadlinePaste = (code) => {
    if (!pane.readline) return false;
    if (pane.readlinePaste === "shift-insert") {
      postPasted(paneId);
      pane.term.input("\x1b[2;2~", true);
      if (code) pane.rewrittenKeys.set(code, "");
      return true;
    }
    if (pane.readlinePaste === "ctrl-v" && win32Encodes()) {
      postPasted(paneId);
      pane.term.input(win32CtrlLetter("KeyV", true), true);
      if (code) pane.rewrittenKeys.set(code, win32CtrlLetter("KeyV", false));
      else pane.term.input(win32CtrlLetter("KeyV", false), true);
      return true;
    }
    return false;
  };

  // xterm sends a release for a key whose press the handler consumed; for a key the page sent in
  // its own form, the page sends the matching release instead
  const releaseRewrittenKey = (ev) => {
    if (!pane.rewrittenKeys.has(ev.code)) return true;
    const release = pane.rewrittenKeys.get(ev.code);
    pane.rewrittenKeys.delete(ev.code);
    if (release) pane.term.input(release, true);
    if (ev.preventDefault) ev.preventDefault();
    return false;
  };
  // a key released while the page had no focus never reports it
  term.textarea?.addEventListener("blur", () => pane.rewrittenKeys.clear());

  // While PSReadLine reads input, Ctrl and a letter key go as the record with a Latin letter
  // (see win32CtrlLetter) on every layout: the shell may have started on another layout than the
  // one the key is pressed on. So Ctrl+Z runs Undo, not Ctrl+я. Ctrl+Shift is left alone: xterm's
  // record already matches a Ctrl+Shift binding there. Ctrl+C keeps xterm's record, as the
  // clipboard handler leaves it to xterm on purpose.
  const rewriteCtrlLetter = (ev) => {
    if (!pane.readline || !win32Encodes()) return false;
    if (!ev.ctrlKey || ev.shiftKey || ev.altKey || ev.metaKey) return false;
    if (!/^Key[A-Z]$/.test(ev.code || "")) return false;
    if (typeof ev.key !== "string" || ev.key.length !== 1) return false;
    if (latinLetterOf(ev.code, ev.key) === "c") return false;
    pane.term.input(win32CtrlLetter(ev.code, true, ev.key), true);
    pane.rewrittenKeys.set(ev.code, win32CtrlLetter(ev.code, false, ev.key));
    return true;
  };

  // A Windows console gives Ctrl+Shift+minus (Ctrl+_) the character 0x1f on the US and Russian
  // layouts, and a program reads 0x1f as Ctrl+_: Claude Code's undo. xterm's record carries the
  // typed '_', which a program reads as a plain '_', so the page sends the record with 0x1f. The
  // other fields are xterm's: VK_OEM_MINUS, its scan code, and Shift with LEFT_CTRL.
  const rewriteCtrlUnderscore = (ev) => {
    if (!win32Encodes() || ev.code !== "Minus") return false;
    if (!ev.ctrlKey || !ev.shiftKey || ev.altKey || ev.metaKey) return false;
    pane.term.input("\x1b[189;12;31;1;24;1_", true);
    pane.rewrittenKeys.set(ev.code, "\x1b[189;12;31;0;24;1_");
    return true;
  };

  // xterm.js has no modifyOtherKeys, so a program that turned it on (Copilot CLI sends
  // CSI > 4 ; 2 m and gets no kitty answer through ConPTY) would get Shift+Enter as plain Enter
  // and submit instead of inserting a newline. The page sends xterm's form for that one key.
  // A pushed kitty protocol keeps deciding the encoding.
  const rewriteModifiedEnter = (ev) => {
    if (pane.modifyOtherKeys < 1 || kittyFlags() > 0) return false;
    if (ev.key !== "Enter" || !ev.shiftKey || ev.ctrlKey || ev.altKey || ev.metaKey) return false;
    pane.term.input("\x1b[27;2;13~", true);
    if (ev.code) pane.rewrittenKeys.set(ev.code, "");
    return true;
  };

  // right-click paste is controlled by page-global renderer settings and can be toggled at runtime.
  el.addEventListener(
    "contextmenu",
    (ev) => {
      if (!rendererSettings.rightClickPaste) return;
      if (ev.preventDefault) ev.preventDefault();
      if (!sendReadlinePaste(null)) post({ type: "pasteRequested", paneId });
    },
    true,
  );

  // A left press arms copy on select. A middle press asks the host to paste the selection buffer;
  // it is stopped here so xterm does not take focus (upstream leaves focus alone on a middle
  // click) and Chromium does not start autoscroll. With mouse reporting on, both go to the program.
  el.addEventListener(
    "mousedown",
    (ev) => {
      if (mouseReported(pane.term, ev)) return;
      if (ev.button === 0) {
        selectionPressPaneId = paneId;
      } else if (ev.button === 1) {
        ev.preventDefault();
        ev.stopImmediatePropagation();
        post({
          type: "selectionPasteRequested",
          paneId,
          bracketed: !!pane.term.modes.bracketedPasteMode,
        });
      }
    },
    true,
  );

  // Clipboard chords, after the keymap so a user binding still wins. The browser clipboard API
  // cannot serve a copy here: writeText throws NotAllowedError without a user gesture, and the
  // engine's key event is not one, so the host does the write the way it already does the read
  // for right-click paste. Ctrl+C sends 0x03 when there is nothing to copy, while the other copy
  // chords are consumed.
  const routeClipboardChord = (ev) => {
    const insert = ev.key === "Insert";
    const letter = /^[a-zA-Z]$/.test(ev.key)
      ? ev.key.toLowerCase()
      : !ev.altKey && /^Key[CV]$/.test(ev.code || "")
        ? ev.code.slice(3).toLowerCase()
        : "";
    const isCopy = (ev.ctrlKey && letter === "c") || (ev.ctrlKey && insert);
    const isPaste = (ev.ctrlKey && letter === "v") || (ev.shiftKey && insert);
    if (!isCopy && !isPaste) return false;
    if (isPaste) {
      if (!sendReadlinePaste(ev.code)) post({ type: "pasteRequested", paneId });
      return true;
    }
    const selection = pane.term.getSelection();
    if (!selection) {
      if (letter === "c" && ev.ctrlKey && !ev.shiftKey && !ev.altKey
          && !/^[a-zA-Z]$/.test(ev.key)) {
        // Let xterm encode the physical Ctrl+C for the active keyboard protocol.
        Object.defineProperty(ev, "key", { value: "c" });
      }
      return ev.ctrlKey && !ev.altKey && (insert || (letter === "c" && ev.shiftKey));
    }
    post({ type: "copyRequested", paneId, text: selection });
    return true;
  };

  const modifierOnlyKeys = new Set([
    "Control", "Shift", "Alt", "Meta", "AltGraph", "CapsLock", "OS",
    "NumLock", "ScrollLock", "Fn", "FnLock", "Symbol", "SymbolLock",
    "Super", "Hyper",
  ]);
  const forwardUserKeystroke = (ev) => {
    if (modifierOnlyKeys.has(ev.key)) return true;
    post({
      type: "userKeystroke", paneId, code: ev.code, key: ev.key,
      ctrl: ev.ctrlKey, alt: ev.altKey, shift: ev.shiftKey, meta: ev.metaKey,
    });
    return true;
  };

  // app hotkeys never reach the shell: a keydown matching the host-pushed chord table goes
  // back as a chord message instead (the host's KeybindMatcher dispatches it)
  term.attachCustomKeyEventHandler((ev) => {
    if (ev.type === "keyup") {
      // the action can have moved the focus here from the pane that took the press
      const tookPress = consumedKeys.delete(keyId(ev));
      if (chordKeys.delete(keyId(ev)) || tookPress) pane.rewrittenKeys.set(ev.code, "");
      return releaseRewrittenKey(ev);
    }
    if (ev.type !== "keydown") return true;
    if (routeKeyboardShortcuts(ev)) return false;
    // a new press replaces any release left over from an earlier press of the same key
    pane.rewrittenKeys.delete(ev.code);
    if (routeSwitcherKey(paneId, ev)) {
      takeChordKey(ev);
      if (ev.preventDefault) ev.preventDefault();
      return false;
    }
    if (abandonLeader(ev)) {
      if (ev.preventDefault) ev.preventDefault();
      return false;
    }
    const key = keymapKey(ev);
    // Insert is not in the keymap grammar, so keymapKey drops it: route the clipboard chords
    // before that. A key the keymap can express is routed after it, so a user binding still wins.
    if (key === null) {
      if (!isChordKeyRepeat(ev) && !routeClipboardChord(ev)) return forwardUserKeystroke(ev);
      if (ev.preventDefault) ev.preventDefault();
      return false;
    }
    const chord = {
      ctrl: ev.ctrlKey,
      alt: ev.altKey,
      shift: ev.shiftKey,
      key,
    };
    const customFirst = armedCustomChords.length > 0 || repeatPrefix !== null;
    let handled = customFirst
      ? processCustomChord(ev, paneId, chord)
      : false;
    const builtinHit =
      !handled &&
      !(
        visibleLayout?.type === "zoomed" &&
        zoomPassthroughChords.some((c) => samePhysicalChord(c, chord))
      ) &&
      interceptChords.some((c) => samePhysicalChord(c, chord));
    if (builtinHit) {
      resetCustomLeader();
      const step = layoutStepOf(chord);
      if (step) {
        // a held key would convert one more word every repeat; each press is one step.
        // The text of a composition is not in the buffer yet, so the snapshot would miss it.
        if (!ev.repeat && !ev.isComposing) postLayoutStep(paneId, term, step);
      } else {
        post({
          type: "chord",
          paneId,
          generation: hotkeyGeneration,
          ctrl: ev.ctrlKey,
          alt: ev.altKey,
          shift: ev.shiftKey,
          key,
        });
      }
      takeChordKey(ev);
      handled = true;
    } else if (!handled && !customFirst) {
      handled = processCustomChord(ev, paneId, chord);
    }
    // the program never saw the press, so it must not see the release; after a layout step a release
    // record would also end the series in the journal. A built-in chord leaves that to chordKeys: on a
    // repeat it can be a key the program saw before the modifier went down.
    if (handled && ev.code && !builtinHit) pane.rewrittenKeys.set(ev.code, "");
    if (!handled && isChordKeyRepeat(ev)) {
      if (ev.preventDefault) ev.preventDefault();
      return false;
    }
    if (!handled) handled = routeClipboardChord(ev);
    if (!handled && rewriteModifiedEnter(ev)) {
      forwardUserKeystroke(ev);
      if (ev.preventDefault) ev.preventDefault();
      return false;
    }
    if (!handled && (rewriteCtrlLetter(ev) || rewriteCtrlUnderscore(ev))) {
      forwardUserKeystroke(ev);
      if (ev.preventDefault) ev.preventDefault();
      return false;
    }
    if (!handled) {
      if (ev.ctrlKey && !ev.altKey && key !== normalizeKey(ev.key)
          && /^[a-z]$/.test(key || "")) {
        Object.defineProperty(ev, "key", { value: key });
      }
      return forwardUserKeystroke(ev);
    }
    if (ev.preventDefault) ev.preventDefault();
    return false;
  });

  // xterm's own paste handler sits on the textarea, below el: the capture here runs first
  el.addEventListener("paste", () => postPasted(paneId), true);
  // composed text is not typed by recorded keys either, and xterm sends it from a timer after
  // compositionend: without the reset a layout chord pressed in between would still see the word before it
  el.addEventListener("compositionstart", () => postPasted(paneId), true);
  term.buffer.onBufferChange((buffer) =>
    postLive({ type: "bufferChanged", paneId, alternate: buffer.type === "alternate" }),
  );

  // user input → pty (xterm encodes Enter as CR, arrows as VT sequences, and — once an app
  // pushes the kitty keyboard protocol — keys in their CSI u form; see vtExtensions above)
  term.onData((data) => postLive({ type: "data", paneId, data }));
  term.onBinary((data) => postLive({ type: "binary", paneId, data }));

  // Any user/programmatic focus transition on a pane is surfaced to host orchestration.
  el.addEventListener("focusin", () => {
    if (programmaticFocusPaneId !== paneId) emitPaneFocus(paneId);
    reportTerminalFocus();
  });

  // only a pointer counts as a click: a WebView2 focus restore and a host refocus also fire focusin
  el.addEventListener(
    "pointerdown",
    () => {
      if (askCoversLayer(paneId)) releaseAskLayer(paneId);
    },
    true,
  );

  // The pushed kitty flags live on the engine's core service; 0 means nothing is pushed.
  const kittyFlags = () => term._core?.coreService?.kittyKeyboard?.flags ?? 0;

  // An app that pushes the kitty keyboard protocol has asked for CSI u encoding, but the engine
  // checks win32-input-mode first and answers from event.code, so Shift+Enter would leave as a
  // win32 key record the app does not read. Claude Code enables both (DECSET 9001, then CSI > 5 u)
  // and loses Shift+Enter that way. Suspending mode 9001 while a kitty request is in effect keeps
  // the encoding the app actually asked for; popping the stack restores it.
  // Returning false leaves the sequences to xterm's own handlers.
  const syncKeyboardPrecedence = () => {
    const kittyRequested = kittyFlags() > 0;
    if (kittyRequested === pane.kittySuspendedWin32) return;
    pane.kittySuspendedWin32 = kittyRequested;
    term.options.vtExtensions = {
      kittyKeyboard: true,
      win32InputMode: !kittyRequested,
    };
  };
  term.parser.registerCsiHandler({ prefix: ">", final: "u" }, () => {
    queueMicrotask(syncKeyboardPrecedence);
    return false;
  });
  term.parser.registerCsiHandler({ prefix: "<", final: "u" }, () => {
    queueMicrotask(syncKeyboardPrecedence);
    return false;
  });
  // CSI > 4 ; level m sets modifyOtherKeys, CSI > 4 m or level 0 turns it off (see
  // rewriteModifiedEnter). Other resources of CSI > m are ignored.
  term.parser.registerCsiHandler({ prefix: ">", final: "m" }, (params) => {
    if (params[0] === 4) {
      const level = params.length > 1 ? params[1] : 0;
      pane.modifyOtherKeys = typeof level === "number" ? level : 0;
    }
    return false;
  });
  const resetKeyboard = () => {
    pane.modifyOtherKeys = 0;
    queueMicrotask(syncKeyboardPrecedence);
    return false;
  };
  term.parser.registerEscHandler({ final: "c" }, resetKeyboard);
  term.parser.registerCsiHandler({ intermediates: "!", final: "p" }, resetKeyboard);

  // OSC 0/1/2 → session title (manual VT parsing is banned; xterm's handler is the source)
  term.onTitleChange((title) => postLive({ type: "title", paneId, title }));

  // OSC 7 → session cwd; forwarded verbatim, parsed on the C# side. Return false so xterm's own
  // OSC 7 handling (if any) still runs.
  term.parser.registerOscHandler(7, (uri) => {
    postLive({ type: "cwd", paneId, uri });
    return false;
  });

  // OSC 9;9 — the ConEmu / Windows Terminal cwd convention (`ESC]9;9;"<path>"ESC\`); the handler
  // for identifier 9 receives everything after "9;", so a cwd report starts with another "9;".
  term.parser.registerOscHandler(9, (data) => {
    if (data.startsWith("9;"))
      postLive({ type: "cwd", paneId, uri: data.slice(2) });
    else
      reportNotification(9, data);
    return false;
  });
  term.parser.registerOscHandler(777, (data) => {
    reportNotification(777, data);
    return false;
  });
  function reportNotification(identifier, data) {
    const oversized = data.length > 2047 || new TextEncoder().encode(data).length > 2047;
    postLive({ type: "terminalNotification", paneId, identifier,
      data: oversized ? "" : data, oversized, focused: terminalHasKeyboardFocus(paneId) });
  }

  // OSC 4 / 10 / 11 / 12 and 104 / 110 / 111 / 112: keep query replies ("?"), drop color mutations.
  // Programs like Copilot CLI otherwise overwrite the window or workspace theme with OSC 11/10 on startup.
  term.parser.registerOscHandler(4, (data) => {
    const parts = data.split(";");
    const queries = [];
    for (let i = 0; i + 1 < parts.length; i += 2) {
      if (/^\d+$/.test(parts[i]) && parts[i + 1] === "?")
        queries.push(parts[i], "?");
    }
    if (queries.length > 0)
      term._core._inputHandler.setOrReportIndexedColor(queries.join(";"));
    return true;
  });
  for (const [id, offset] of [[10, 0], [11, 1], [12, 2]]) {
    term.parser.registerOscHandler(id, (data) => {
      const parts = data.split(";");
      for (let i = 0; i < parts.length && offset + i < 3; i++) {
        if (parts[i] === "?")
          term._core._inputHandler._setOrReportSpecialColor("?", offset + i);
      }
      return true;
    });
  }
  for (const id of [104, 110, 111, 112])
    term.parser.registerOscHandler(id, () => true);

  // OSC 7777 — integration.ps1's private readline marker:
  // "agterm-readline=1[;paste=shift-insert|ctrl-v]" before PSReadLine reads a line,
  // "agterm-readline=0" once it returns. Any other payload changes nothing.
  if (pane.readlineListening) {
    term.parser.registerOscHandler(7777, (data) => {
      const m = /^agterm-readline=([01])(?:;paste=(shift-insert|ctrl-v))?$/.exec(data);
      if (m) {
        pane.readline = m[1] === "1";
        pane.readlinePaste = pane.readline && m[2] ? m[2] : null;
      }
      return true;
    });
  }

  // track search hits so a read-back after find can report "N of M"
  searchAddon.onDidChangeResults((r) => {
    pane.lastSearch = {
      index: r ? r.resultIndex : -1,
      count: r ? r.resultCount : 0,
    };
    queueMicrotask(() => {
      if (
        !searchBarEl ||
        searchBarEl.hidden ||
        searchBarEl.dataset.paneId !== paneId ||
        !pane.appliedSearch.needle
      )
        return;
      const needle = pane.appliedSearch.needle;
      const count = pane.lastSearch.count;
      if (pane.lastReportedSearch?.needle === needle && pane.lastReportedSearch.count === count)
        return;
      pane.lastReportedSearch = { needle, count };
      post({ type: "searchResultsChanged", paneId, needle, count });
    });
  });

  fitAddon.fit();
  const size = { cols: term.cols, rows: term.rows };

  if (getVisiblePaneIds().length === 0 && !(opts && opts.hidden)) {
    setVisibleLayout({ type: "single", paneIds: [paneId], paneId });
    focusPane(paneId, true);
  } else {
    el.style.display = "none";
  }
  return size;
}

function showPane(paneId) {
  if (!panes.has(paneId)) return null;
  return applySinglePresentation(paneId, true, true);
}

function closePane(paneId) {
  const pane = panes.get(paneId);
  if (!pane) return null;
  closeSearch(paneId, false);

  const paneIsVisible = getVisiblePaneIds().includes(paneId);
  if (paneIsVisible) applyEmptyPresentation();

  panes.delete(paneId);
  pane.term.dispose();
  hudGeometryObserver.unobserve(pane.el);
  if (hudLayerEl && pane.el.contains(hudLayerEl)) removeHud();
  pane.el.remove();

  if (!paneIsVisible && visiblePaneId === paneId) visiblePaneId = null;

  return true;
}

function applyLayout(layout) {
  if (!layout || typeof layout !== "object") return false;
  if (typeof layout.type !== "string") return false;
  if (
    typeof layout.generation !== "number" ||
    !Number.isInteger(layout.generation)
  )
    return false;

  const generation = layout.generation;
  if (
    highestAcceptedLayoutGeneration !== null &&
    generation < highestAcceptedLayoutGeneration
  )
    return false;

  if (layout.type === "empty") {
    applyEmptyPresentation();
    highestAcceptedLayoutGeneration = generation;
    return true;
  }

  if (layout.type === "single") {
    if (typeof layout.paneId !== "string" || typeof layout.title !== "string")
      return false;
    if (!panes.has(layout.paneId)) return false;
    const shouldFocus = visibleFocusedPaneId() !== layout.paneId;
    if (!applySinglePresentation(layout.paneId, true, shouldFocus))
      return false;
    highestAcceptedLayoutGeneration = generation;
    return true;
  }

  if (layout.type === "zoomed") {
    if (!hasOnlyKeys(layout, ["type", "generation", "paneId"])) return false;
    const paneId = normalizeKnownPaneId(layout.paneId);
    if (!paneId) return false;
    const shouldFocus = visibleFocusedPaneId() !== paneId;
    if (!applySinglePresentation(paneId, true, shouldFocus)) return false;
    setVisibleLayout({ type: "zoomed", paneIds: [paneId], paneId });
    highestAcceptedLayoutGeneration = generation;
    return true;
  }

  if (layout.type === "dashboard") {
    const dashboard = validateDashboardLayout(layout);
    if (!dashboard || !applyDashboardPresentation(dashboard)) return false;
    highestAcceptedLayoutGeneration = generation;
    return true;
  }

  if (layout.type === "split") {
    const validSplitLayout = validateSplitLayout(layout);
    if (!validSplitLayout) return false;

    const shouldFocus =
      visibleFocusedPaneId() !== validSplitLayout.focusedPaneId;
    if (!applySplitPresentation(validSplitLayout, true, shouldFocus))
      return false;
    highestAcceptedLayoutGeneration = generation;
    return true;
  }

  if (layout.type === "layered") {
    const validLayeredLayout = validateLayeredLayout(layout);
    if (!validLayeredLayout) return false;
    const shouldFocusLayer =
      visibleFocusedPaneId() !== validLayeredLayout.layerPaneId;
    if (!applyLayeredPresentation(validLayeredLayout, shouldFocusLayer))
      return false;
    highestAcceptedLayoutGeneration = generation;
    return true;
  }

  return false;
}

function fitAndReport(paneId) {
  const pane = panes.get(paneId);
  if (!pane) return null;
  pane.fitAddon.fit();
  scheduleHudRefresh();
  post({ type: "resize", paneId, cols: pane.term.cols, rows: pane.term.rows });
  return { cols: pane.term.cols, rows: pane.term.rows };
}

// Each part is only right at the grid it was written for. All of it is parsed before this returns, so no
// user input falls into the silent phase. A write callback must not resize: resize flushes the write
// buffer from its start and would parse the running chunk again. A layout can reach the page before the
// replay and fit the pane, hence the fit at the end.
function replayOutput(paneId, pane, msg) {
  const { term } = pane;
  const reports = { title: null, uris: new Set() };
  pane.replayReports = reports;
  try {
    for (const { cols, rows, data } of msg.segments) {
      term.resize(cols, rows);
      term.write(b64ToBytes(data));
      term._core._writeBuffer.flushSync();
    }
  } finally {
    pane.replayReports = null;
  }
  if (reports.title !== null) post({ type: "title", paneId, title: reports.title });
  if (reports.uris.size > 0) post({ type: "replayedCwds", paneId, uris: [...reports.uris] });
  post({ type: "bufferChanged", paneId, alternate: term.buffer.active.type === "alternate" });
  term.resize(msg.cols, msg.rows);
  if (getVisiblePaneIds().includes(paneId)) fitAndReport(paneId);
}

function fitAndReportPaneIds(paneIds) {
  const seen = new Set();
  for (const paneId of paneIds) {
    if (seen.has(paneId)) continue;
    seen.add(paneId);
    fitAndReport(paneId);
  }
}

function fitAndReportVisiblePanes() {
  fitAndReportPaneIds(getVisiblePaneIds());
}

window.addEventListener("resize", scheduleLiveFit);

window.chrome.webview.addEventListener("message", (e) => {
  const msg = e.data;
  if (!msg || !msg.type) return;
  const pane = panes.get(msg.paneId);
  if (!pane) return;
  switch (msg.type) {
    case "output":
      pane.term.write(b64ToBytes(msg.data));
      break;
    case "replay":
      replayOutput(msg.paneId, pane, msg);
      break;
    case "options":
      if (typeof msg.fontSize === "number") {
        pane.sessionFontSize = msg.fontSize;
        if (
          visibleLayout?.type !== "dashboard" ||
          !visibleLayout.paneIds.includes(msg.paneId) ||
          visibleLayout.fontSize === null
        ) {
          pane.term.options.fontSize = msg.fontSize;
        }
      }
      fitAndReport(msg.paneId);
      break;
  }
});

// plain-text buffer read (session.text): default = the visible screen, all = screen + scrollback,
// lines = the last N lines of screen + scrollback. Lines are right-trimmed like the upstream read.
function bufferText(term, all, lines) {
  const buf = term.buffer.active;
  let start, end;
  if (lines != null && lines > 0) {
    // last N CONTENT lines of screen + scrollback: scan everything, trim, then tail-slice
    start = 0;
    end = buf.length;
  } else if (all) {
    start = 0;
    end = buf.length;
  } else {
    start = buf.viewportY;
    end = Math.min(buf.length, buf.viewportY + term.rows);
  }
  const out = [];
  for (let i = start; i < end; i++) {
    const line = buf.getLine(i);
    if (!line) {
      out.push("");
      continue;
    }
    const text = line.translateToString(true);
    // a soft-wrapped row continues its predecessor: one logical line, not two
    if (line.isWrapped && out.length > 0) out[out.length - 1] += text;
    else out.push(text);
  }
  // drop trailing blank rows (an idle screen read otherwise ends in dozens of empty lines)
  while (out.length > 0 && out[out.length - 1] === "") out.pop();
  return (lines != null && lines > 0 ? out.slice(-lines) : out).join("\n");
}

/// every entry answers null for an unknown paneId — the C# side's "not realized" shape
const withPane = (paneId, fn) => {
  const pane = panes.get(paneId);
  return pane ? fn(pane) : null;
};

let externalInputOwner = false;
window.agterm = {
  setExternalInputOwner: (ownsInput) => { externalInputOwner = ownsInput === true; },
  setSessionBackdrop,
  openPane,
  showPane,
  scrollInactiveAt,
  closePane,
  openSearch,
  closeSearch,
  applySearch,
  hideSearch,
  getSearchState,
  applyRendererSettings,
  applyPaneThemes,
  applyPaneBackgrounds,
  setTerminalBackground,
  getRendererSettings,
  getRendererCapabilities,
  applyLayout,
  applyAsk,
  applyHud,
  fit: (paneId) => fitAndReport(paneId),
  text: (paneId, all, lines) =>
    withPane(paneId, (p) => bufferText(p.term, all, lines)),
  selection: (paneId) => withPane(paneId, (p) => p.term.getSelection()),
  // zero-based column of the cursor in the active buffer (surface.cursor)
  cursorColumn: (paneId) => withPane(paneId, (p) => p.term.buffer.active.cursorX),
  selectAll: (paneId) =>
    withPane(paneId, (p) => {
      p.term.selectAll();
      postSelectionCopied(paneId);
      return true;
    }),
  serialize: (paneId) => withPane(paneId, (p) => p.serializeAddon.serialize()),
  // the saved output for a relaunch: the normal screen only, and no mode switches, so a full-screen
  // app or a pushed keyboard mode from the old shell cannot leak into the new one
  serializeForRestore: (paneId) =>
    withPane(paneId, (p) =>
      p.serializeAddon.serialize({ excludeAltBuffer: true, excludeModes: true }),
    ),
  search: (paneId, needle, dir) =>
    withPane(paneId, (p) => {
      const opts = searchOptions();
      const found =
        dir === "prev"
          ? p.searchAddon.findPrevious(needle, opts)
          : p.searchAddon.findNext(needle, opts);
      return { found, index: p.lastSearch.index, count: p.lastSearch.count };
    }),
  searchClose: (paneId) =>
    withPane(paneId, (p) => {
      p.searchAddon.clearDecorations();
      p.term.clearSelection();
      return true;
    }),
  paste: (paneId, text) =>
    withPane(paneId, (p) => {
      postPasted(paneId);
      p.term.paste(text);
      return true;
    }),
  setFontSize: (paneId, px) =>
    withPane(paneId, (p) => {
      p.sessionFontSize = px;
      if (
        visibleLayout?.type !== "dashboard" ||
        !visibleLayout.paneIds.includes(paneId) ||
        visibleLayout.fontSize === null
      ) {
        p.term.options.fontSize = px;
      }
      fitAndReport(paneId);
      return p.sessionFontSize;
    }),
  getFontSize: (paneId) => withPane(paneId, (p) => p.term.options.fontSize),
  focus: (paneId) => focusPane(paneId, true),
  // page-global hotkey table (host-invoked so a following dispatch cannot outrun it)
  setChords: (items) => {
    resetCustomLeader();
    hotkeyGeneration += 1;
    interceptChords = items || [];
    customHotkeyBindings = [];
    zoomPassthroughChords = [];
    dashboardPassthroughChords = [];
    layoutChords = [];
    return interceptChords.length;
  },
  setHotkeyManifest,
  setSwitcherActive: (active) => {
    switcherActive = !!active;
    return true;
  },
  syntheticKeyCodeFromKey: (key) => {
    if (typeof key !== "string") return 0;
    if (key.length === 1) return key.toUpperCase().charCodeAt(0);
    switch (key) {
      case "Tab":
      case "tab":
        return 9;
      case "Enter":
      case "return":
        return 13;
      case "Backspace":
      case "delete":
        return 8;
      case "Escape":
        return 27;
      case "ArrowLeft":
      case "left":
        return 37;
      case "ArrowUp":
      case "up":
        return 38;
      case "ArrowRight":
      case "right":
        return 39;
      case "ArrowDown":
      case "down":
        return 40;
      case " ":
      case "Space":
      case "space":
        return 32;
      default:
        return FUNCTION_KEY.test(key) ? 111 + Number(key.slice(1)) : 0;
    }
  },
  // test-only: the pane's real textarea, so a test can dispatch an event it built itself
  textareaFor: (paneId) => withPane(paneId, (p) => p.term.textarea),
  // test-only: does win32-input-mode still decide the encoding? mode 9001 stays set while the
  // kitty protocol is pushed, so the option is what the engine actually consults.
  win32InputModeEncodes: (paneId) =>
    withPane(paneId, (p) => !!p.term.options.vtExtensions?.win32InputMode
      && !!p.term.modes.win32InputMode),
  // test-only: is DECSET 9001 set? the app sets it; whether it decides the encoding is
  // win32InputModeEncodes above
  win32InputModeActive: (paneId) =>
    withPane(paneId, (p) => !!p.term.modes.win32InputMode),
  // test-only: the readline marker state of a pane
  readlineState: (paneId) =>
    withPane(paneId, (p) => ({
      listening: p.readlineListening, reading: p.readline, paste: p.readlinePaste,
    })),
  // test-only: a synthetic keyup on the document (the Ctrl release the switcher waits for)
  dispatchKeyUp: (key) => {
    document.dispatchEvent(new KeyboardEvent("keyup", { key }));
    return true;
  },
  // test-only: run a synthetic keydown through the real xterm key path (chord interception).
  // event.code matters as much as event.key: win32-input-mode encodes from code and is consulted
  // before the kitty protocol, so an event without one takes a path no hardware key takes.
  dispatchKey: (paneId, opts) =>
    withPane(paneId, (p) => {
      const ev = new KeyboardEvent("keydown", {
        key: opts.key,
        code: opts.code || syntheticCodeFromKey(opts.key),
        ctrlKey: !!opts.ctrlKey,
        altKey: !!opts.altKey,
        shiftKey: !!opts.shiftKey,
        repeat: !!opts.repeat,
        isComposing: !!opts.isComposing,
        cancelable: true,
      });
      const code = window.agterm.syntheticKeyCodeFromKey(opts.key);
      Object.defineProperty(ev, "keyCode", { value: code, configurable: true });
      Object.defineProperty(ev, "which", { value: code, configurable: true });
      p.term.textarea.dispatchEvent(ev);
      return true;
    }),
};

applyPageBackground(rendererSettings);

post({ type: "ready" });
