"use strict";

// Pure guards for pointer/mouse/motion state to prevent stuck drags,
// orphaned contacts, NaN accumulation, and pointer-lock warp spikes over
// long-running remote sessions.
(() => {
  const MAX_DELTA = 32767;
  const MIN_SENSITIVITY = 0.2;
  const MAX_SENSITIVITY = 6;
  const MIN_LAYOUT_SCALE = 0.6;
  const MAX_LAYOUT_SCALE = 2;
  const DEFAULT_LAYOUT_SCALE = 1;
  const SCROLL_NOTCH = 120;
  const SCROLL_REPEAT_DELAY_MS = 220;
  const SCROLL_REPEAT_INTERVAL_MS = 85;
  const IME_SENTINEL = "\u200B";
  const BUTTON_MASK = new Map([
    [0, 1],  // Left
    [2, 2],  // Right
    [1, 4],  // Middle
    [3, 8],  // Back
    [4, 16], // Forward
  ]);
  const MOBILE_SECONDARY_HINTS = Object.freeze({
    KeyQ: Object.freeze({label: "1", codes: Object.freeze(["Digit1"])}),
    KeyW: Object.freeze({label: "2", codes: Object.freeze(["Digit2"])}),
    KeyE: Object.freeze({label: "3", codes: Object.freeze(["Digit3"])}),
    KeyR: Object.freeze({label: "4", codes: Object.freeze(["Digit4"])}),
    KeyT: Object.freeze({label: "5", codes: Object.freeze(["Digit5"])}),
    KeyY: Object.freeze({label: "6", codes: Object.freeze(["Digit6"])}),
    KeyU: Object.freeze({label: "7", codes: Object.freeze(["Digit7"])}),
    KeyI: Object.freeze({label: "8", codes: Object.freeze(["Digit8"])}),
    KeyO: Object.freeze({label: "9", codes: Object.freeze(["Digit9"])}),
    KeyP: Object.freeze({label: "0", codes: Object.freeze(["Digit0"])}),
    KeyA: Object.freeze({label: "~", codes: Object.freeze(["ShiftLeft", "Backquote"])}),
    KeyS: Object.freeze({label: "@", codes: Object.freeze(["ShiftLeft", "Digit2"])}),
    KeyD: Object.freeze({label: "#", codes: Object.freeze(["ShiftLeft", "Digit3"])}),
    KeyF: Object.freeze({label: "$", codes: Object.freeze(["ShiftLeft", "Digit4"])}),
    KeyG: Object.freeze({label: "%", codes: Object.freeze(["ShiftLeft", "Digit5"])}),
    KeyH: Object.freeze({label: "&", codes: Object.freeze(["ShiftLeft", "Digit7"])}),
    KeyJ: Object.freeze({label: "*", codes: Object.freeze(["ShiftLeft", "Digit8"])}),
    KeyK: Object.freeze({label: "(", codes: Object.freeze(["ShiftLeft", "Digit9"])}),
    KeyL: Object.freeze({label: ")", codes: Object.freeze(["ShiftLeft", "Digit0"])}),
    KeyZ: Object.freeze({label: "'", codes: Object.freeze(["Quote"])}),
    KeyX: Object.freeze({label: "/", codes: Object.freeze(["Slash"])}),
    KeyC: Object.freeze({label: "-", codes: Object.freeze(["Minus"])}),
    KeyV: Object.freeze({label: "_", codes: Object.freeze(["ShiftLeft", "Minus"])}),
    KeyB: Object.freeze({label: ":", codes: Object.freeze(["ShiftLeft", "Semicolon"])}),
    KeyN: Object.freeze({label: ";", codes: Object.freeze(["Semicolon"])}),
    KeyM: Object.freeze({label: "`", codes: Object.freeze(["Backquote"])}),
    Comma: Object.freeze({label: "!", codes: Object.freeze(["ShiftLeft", "Digit1"])}),
    Period: Object.freeze({label: "?", codes: Object.freeze(["ShiftLeft", "Slash"])}),
  });

  function clampSensitivity(value, min = MIN_SENSITIVITY, max = MAX_SENSITIVITY) {
    if (!Number.isFinite(value) || value <= 0) return 1;
    return Math.max(min, Math.min(max, value));
  }

  function clampLayoutScale(value, min = MIN_LAYOUT_SCALE, max = MAX_LAYOUT_SCALE) {
    if (!Number.isFinite(value) || value <= 0) return DEFAULT_LAYOUT_SCALE;
    const clamped = Math.max(min, Math.min(max, value));
    return Math.round(clamped * 100) / 100;
  }

  function normalizeLayoutEntries(raw, validValues, maxControls = 18) {
    if (!Array.isArray(raw) || raw.length > maxControls) return null;
    const hasValid = typeof validValues?.has === "function";
    const normalized = [];
    for (const entry of raw) {
      if (!entry || typeof entry !== "object") return null;
      if (typeof entry.value !== "string" || (hasValid && !validValues.has(entry.value))) return null;
      if (!Number.isFinite(entry.x) || entry.x < 0 || entry.x > 1) return null;
      if (!Number.isFinite(entry.y) || entry.y < 0 || entry.y > 1) return null;
      let scale = DEFAULT_LAYOUT_SCALE;
      if (entry.scale !== undefined) {
        if (typeof entry.scale !== "number" || !Number.isFinite(entry.scale)) return null;
        scale = clampLayoutScale(entry.scale);
      }
      const item = {value: entry.value, x: entry.x, y: entry.y, scale};
      if (Number.isFinite(entry.opacity)) item.opacity = Math.max(0, Math.min(1, entry.opacity));
      if (["circle", "square"].includes(entry.shape)) item.shape = entry.shape;
      normalized.push(item);
    }
    return normalized;
  }

  const LAYOUT_PRESET_META = Object.freeze([
    Object.freeze({id: "balanced", label: "默认均衡"}),
    Object.freeze({id: "fps", label: "FPS 射击"}),
    Object.freeze({id: "moba", label: "技能 / ARPG"}),
    Object.freeze({id: "office", label: "办公 / 浏览"}),
    Object.freeze({id: "compact", label: "单手 / 紧凑"}),
  ]);

  function leftMoveCluster(moveMode, wheelEntry, keyEntries) {
    return moveMode === "wheel" ? [wheelEntry] : keyEntries;
  }

  function getLayoutPreset(id, moveMode = "wheel") {
    const mode = moveMode === "wheel" ? "wheel" : "keys";
    let entries;
    switch (id) {
      case "balanced":
        entries = [
          ...leftMoveCluster(
            mode,
            {value: "w:wasd", x: 0.13, y: 0.72, scale: 1},
            [
              {value: "k:KeyW", x: 0.14, y: 0.60, scale: 1},
              {value: "k:KeyA", x: 0.05, y: 0.76, scale: 1},
              {value: "k:KeyS", x: 0.14, y: 0.76, scale: 1},
              {value: "k:KeyD", x: 0.23, y: 0.76, scale: 1},
            ],
          ),
          {value: "k:ShiftLeft", x: 0.05, y: 0.93, scale: 0.95},
          {value: "k:Space", x: 0.15, y: 0.93, scale: 1},
          {value: "k:ControlLeft", x: 0.25, y: 0.93, scale: 0.95},
          {value: "b:0", x: 0.75, y: 0.76, scale: 1.05},
          {value: "b:1", x: 0.85, y: 0.76, scale: 0.95},
          {value: "b:2", x: 0.95, y: 0.76, scale: 1.05},
          {value: "s:up", x: 0.80, y: 0.93, scale: 0.95},
          {value: "s:down", x: 0.92, y: 0.93, scale: 0.95},
        ];
        break;
      case "fps":
        entries = [
          ...leftMoveCluster(
            mode,
            {value: "w:wasd", x: 0.13, y: 0.68, scale: 1.05},
            [
              {value: "k:KeyW", x: 0.14, y: 0.56, scale: 1},
              {value: "k:KeyA", x: 0.05, y: 0.72, scale: 1},
              {value: "k:KeyS", x: 0.14, y: 0.72, scale: 1},
              {value: "k:KeyD", x: 0.23, y: 0.72, scale: 1},
            ],
          ),
          {value: "k:ShiftLeft", x: 0.05, y: 0.91, scale: 1},
          {value: "k:ControlLeft", x: 0.15, y: 0.91, scale: 1},
          {value: "k:Space", x: 0.26, y: 0.91, scale: 1.05},
          {value: "k:Digit1", x: 0.73, y: 0.18, scale: 0.85},
          {value: "k:Digit2", x: 0.83, y: 0.18, scale: 0.85},
          {value: "k:Digit3", x: 0.93, y: 0.18, scale: 0.85},
          {value: "k:KeyQ", x: 0.73, y: 0.40, scale: 0.9},
          {value: "k:KeyE", x: 0.84, y: 0.40, scale: 0.9},
          {value: "k:KeyR", x: 0.94, y: 0.40, scale: 0.95},
          {value: "k:KeyF", x: 0.71, y: 0.64, scale: 0.95},
          {value: "b:0", x: 0.86, y: 0.66, scale: 1.35},
          {value: "b:2", x: 0.92, y: 0.90, scale: 1.25},
        ];
        break;
      case "moba":
        entries = [
          ...leftMoveCluster(
            mode,
            {value: "w:wasd", x: 0.13, y: 0.75, scale: 1.1},
            [
              {value: "k:KeyW", x: 0.14, y: 0.65, scale: 1},
              {value: "k:KeyA", x: 0.05, y: 0.82, scale: 1},
              {value: "k:KeyS", x: 0.14, y: 0.82, scale: 1},
              {value: "k:KeyD", x: 0.23, y: 0.82, scale: 1},
            ],
          ),
          {value: "k:Space", x: 0.53, y: 0.90, scale: 1},
          {value: "k:KeyQ", x: 0.64, y: 0.88, scale: 1.05},
          {value: "k:KeyW", x: 0.69, y: 0.67, scale: 1.05},
          {value: "k:KeyE", x: 0.79, y: 0.50, scale: 1.05},
          {value: "k:KeyR", x: 0.92, y: 0.42, scale: 1.15},
          {value: "k:KeyD", x: 0.76, y: 0.90, scale: 0.9},
          {value: "k:KeyF", x: 0.86, y: 0.90, scale: 0.9},
          {value: "b:0", x: 0.82, y: 0.71, scale: 1.15},
          {value: "b:2", x: 0.94, y: 0.71, scale: 1.15},
        ];
        break;
      case "office":
        entries = [
          {value: "k:Escape", x: 0.06, y: 0.90, scale: 0.95},
          {value: "k:Tab", x: 0.17, y: 0.90, scale: 0.95},
          {value: "k:Backspace", x: 0.28, y: 0.90, scale: 0.95},
          {value: "k:Enter", x: 0.39, y: 0.90, scale: 1},
          {value: "b:0", x: 0.68, y: 0.90, scale: 1.05},
          {value: "b:1", x: 0.79, y: 0.90, scale: 0.95},
          {value: "b:2", x: 0.91, y: 0.90, scale: 1.05},
          {value: "s:up", x: 0.93, y: 0.56, scale: 1},
          {value: "s:down", x: 0.93, y: 0.73, scale: 1},
        ];
        break;
      case "compact":
        entries = [
          ...leftMoveCluster(
            mode,
            {value: "w:wasd", x: 0.16, y: 0.80, scale: 0.9},
            [
              {value: "k:KeyW", x: 0.16, y: 0.66, scale: 0.85},
              {value: "k:KeyA", x: 0.06, y: 0.81, scale: 0.85},
              {value: "k:KeyS", x: 0.16, y: 0.81, scale: 0.85},
              {value: "k:KeyD", x: 0.26, y: 0.81, scale: 0.85},
            ],
          ),
          {value: "k:Escape", x: 0.40, y: 0.74, scale: 0.85},
          {value: "k:Space", x: 0.40, y: 0.92, scale: 0.9},
          {value: "k:Enter", x: 0.53, y: 0.92, scale: 0.9},
          {value: "b:0", x: 0.68, y: 0.74, scale: 0.95},
          {value: "b:2", x: 0.81, y: 0.74, scale: 0.95},
          {value: "s:up", x: 0.68, y: 0.92, scale: 0.9},
          {value: "s:down", x: 0.81, y: 0.92, scale: 0.9},
        ];
        break;
      default:
        return null;
    }
    return entries.map((entry) => ({...entry, scale: clampLayoutScale(entry.scale)}));
  }

  function parseReticlePreference(raw) {
    if (raw === false || raw === "false") return false;
    return true;
  }

  function scrollButtonDelta(direction, notch = SCROLL_NOTCH) {
    if (!Number.isFinite(notch) || notch <= 0) return 0;
    if (direction === "up") return notch;
    if (direction === "down") return -notch;
    return 0;
  }

  function computeTwoFingerWheelDelta(dy, remainder = 0, pixelsPerNotch = 24, maxJumpPx = 400, maxDelta = MAX_DELTA) {
    const baseRemainder = Number.isFinite(remainder) ? remainder : 0;
    if (!Number.isFinite(dy) || !Number.isFinite(pixelsPerNotch) || pixelsPerNotch <= 0 || Math.abs(dy) > maxJumpPx) {
      return {delta: 0, remainder: baseRemainder};
    }
    const raw = baseRemainder + dy * (SCROLL_NOTCH / pixelsPerNotch);
    if (!Number.isFinite(raw)) return {delta: 0, remainder: 0};
    const unclamped = Math.trunc(raw);
    const delta = Math.max(-maxDelta, Math.min(maxDelta, unclamped));
    const nextRemainder = delta === unclamped ? raw - delta : 0;
    return {delta, remainder: nextRemainder};
  }

  function createModifierLatchState() {
    return {enabled: false, latched: new Set()};
  }

  function setModifierLatchEnabled(state, enabled) {
    const next = Boolean(enabled);
    if (!next) {
      const released = Array.from(state.latched);
      state.latched.clear();
      state.enabled = false;
      return {enabled: false, released};
    }
    state.enabled = true;
    return {enabled: true, released: []};
  }

  function toggleLatchedModifier(state, code) {
    if (!state?.enabled || typeof code !== "string" || !code) {
      return {action: "none", code: code || ""};
    }
    if (state.latched.has(code)) {
      state.latched.delete(code);
      return {action: "release", code};
    }
    state.latched.add(code);
    return {action: "hold", code};
  }

  function resetModifierLatch(state) {
    return setModifierLatchEnabled(state, false);
  }

  function getMobileSecondaryHint(code) {
    return Object.hasOwn(MOBILE_SECONDARY_HINTS, code) ? MOBILE_SECONDARY_HINTS[code] : null;
  }

  function parseImeInput(rawValue, inputType = "", sentinel = IME_SENTINEL) {
    const value = typeof rawValue === "string" ? rawValue : "";
    if (inputType === "insertLineBreak" || inputType === "insertParagraph") {
      return {action: "enter", text: ""};
    }
    if (value === sentinel) {
      return {action: "none", text: ""};
    }
    if (value.length === 0) {
      return {action: "backspace", text: ""};
    }
    const cleaned = sentinel ? value.split(sentinel).join("") : value;
    if (!cleaned.length) {
      return {action: "none", text: ""};
    }
    if (cleaned === "\n" || cleaned === "\r" || cleaned === "\r\n") {
      return {action: "enter", text: ""};
    }
    return {action: "text", text: cleaned};
  }

  function filterLockedDelta(dx, dy, elapsedSinceLockMs, maxSpike = 1500, settleSpike = 300, settleMs = 100) {
    if (!Number.isFinite(dx) || !Number.isFinite(dy)) return null;
    if (dx === 0 && dy === 0) return null;
    const limit = elapsedSinceLockMs >= 0 && elapsedSinceLockMs < settleMs ? settleSpike : maxSpike;
    if (Math.abs(dx) > limit || Math.abs(dy) > limit) return null;
    return {dx, dy};
  }

  function filterRelativeDelta(dx, dy, maxJump = 1500) {
    if (!Number.isFinite(dx) || !Number.isFinite(dy)) return null;
    if (dx === 0 && dy === 0) return null;
    if (Math.abs(dx) > maxJump || Math.abs(dy) > maxJump) return null;
    return {dx, dy};
  }

  function accumulateDelta(pending, delta, sensitivity, maxDelta = MAX_DELTA) {
    const base = Number.isFinite(pending) ? pending : 0;
    if (!Number.isFinite(delta)) return base;
    const scale = Number.isFinite(sensitivity) && sensitivity > 0 ? sensitivity : 1;
    const next = base + delta * scale;
    if (!Number.isFinite(next)) return 0;
    return Math.max(-maxDelta, Math.min(maxDelta, next));
  }

  function isMouseButtonsReleased(event) {
    return event?.pointerType === "mouse" && typeof event.buttons === "number" && event.buttons === 0;
  }

  function releasedPhysicalButtons(buttonsMask, heldButtons) {
    if (typeof buttonsMask !== "number" || !Number.isFinite(buttonsMask)) return [];
    const released = [];
    for (const button of heldButtons) {
      const bit = BUTTON_MASK.get(button);
      if (bit !== undefined && (buttonsMask & bit) === 0) released.push(button);
    }
    return released;
  }

  function isContactOrphaned(contact, incoming, now, staleLookMs = 1500) {
    if (!contact || !incoming) return false;
    if (contact.id === incoming.pointerId) return true;
    if (contact.pointerType === "mouse" && incoming.pointerType === "mouse") return true;
    if (contact.kind === "look" && Number.isFinite(contact.lastAt) && Number.isFinite(now) &&
        now - contact.lastAt > staleLookMs) {
      return true;
    }
    return false;
  }

  function shouldProcessDesktopState(currentState, lastResume, nextState, nextResume) {
    if (nextState !== currentState) return true;
    return nextState === "available" &&
      Number.isInteger(nextResume) && nextResume > 0 && nextResume <= 0xffffffff &&
      nextResume !== lastResume;
  }

  function computeWheelState(dx, dy, radius, deadzoneRatio = 0.2) {
    const empty = {KeyW: false, KeyA: false, KeyS: false, KeyD: false};
    if (!Number.isFinite(dx) || !Number.isFinite(dy) || !Number.isFinite(radius) || radius <= 0) {
      return {knobX: 0, knobY: 0, active: false, keys: empty};
    }
    const dist = Math.hypot(dx, dy);
    const scale = dist > radius ? radius / dist : 1;
    const knobX = dx * scale;
    const knobY = dy * scale;
    const deadzone = radius * Math.max(0, Math.min(0.9, deadzoneRatio));
    if (dist < deadzone) {
      return {knobX, knobY, active: false, keys: empty};
    }
    const deg = Math.atan2(dy, dx) * (180 / Math.PI);
    return {
      knobX,
      knobY,
      active: true,
      keys: {
        KeyD: deg >= -67.5 && deg <= 67.5,
        KeyS: deg >= 22.5 && deg <= 157.5,
        KeyA: deg >= 112.5 || deg <= -112.5,
        KeyW: deg >= -157.5 && deg <= -22.5,
      },
    };
  }

  function isTapWithinThreshold(startX, startY, endX, endY, maxMovePx = 10) {
    if (!Number.isFinite(startX) || !Number.isFinite(startY) ||
        !Number.isFinite(endX) || !Number.isFinite(endY)) {
      return false;
    }
    return Math.hypot(endX - startX, endY - startY) <= maxMovePx;
  }

  // Require sustained congestion; missing reports and idle screens are not loss.
  function sampleNetwork(state, loss, packets, elapsed, rtt) {
    const valid = Number.isFinite(loss) && packets >= 25 && elapsed >= 750 && elapsed < 3000;
    const bad = valid && (loss >= .04 || (loss >= .015 && rtt > .20));
    const good = valid && loss <= .005 && Number.isFinite(rtt) && rtt < .16;
    state.badSamples = bad ? (state.badSamples || 0) + 1 : 0;
    state.goodSamples = good ? (state.goodSamples || 0) + 1 : 0;
    if (state.badSamples >= 3 || state.goodSamples >= 16) {
      const direction = bad ? "down" : "up";
      state.badSamples = state.goodSamples = 0;
      return direction;
    }
    return null;
  }

  // A null layout follows the built-in controls. An empty array hides them all.
  const profileKey = "remote-input.profiles.v1";
  function readProfiles(store, labels, defaultName) {
    const raw = store.getItem(profileKey);
    return validateProfiles(raw === null
      ? {active: 0, items: [{name: defaultName, entries: JSON.parse(store.getItem("remote-input.fullscreen-layout.v1"))}]}
      : JSON.parse(raw), labels);
  }

  function validateProfiles(data, labels) {
    if (!Array.isArray(data?.items) || data.items.length > 20 ||
        !Number.isInteger(data.active) || !data.items[data.active]) throw Error("Invalid profiles");
    const names = new Set();
    const items = data.items.map(({name, entries}) => {
      if (typeof name !== "string" || !name.trim() || name.length > 32 || names.has(name)) throw Error("Invalid name");
      names.add(name);
      const clean = normalizeLayoutEntries(entries, labels);
      if (entries !== null && !clean) throw Error("Invalid bindings");
      return {name, entries: clean};
    });
    return {active: data.active, items};
  }

  function saveProfiles(store, data, labels) {
    const checked = validateProfiles(data, labels);
    store.setItem(profileKey, JSON.stringify(checked));
    return checked;
  }

  // Portable profiles never carry names, device settings, credentials or URLs.
  function exportLayout(entries, labels) {
    const keys = normalizeLayoutEntries(entries, labels);
    if (!keys) throw Error("Invalid layout");
    return JSON.stringify({format: "AstraFerry.layout", version: 1, keys});
  }

  function importLayout(text, labels) {
    if (typeof text !== "string" || text.length > 8192) throw Error("Invalid length");
    const data = JSON.parse(text);
    if (data?.format !== "AstraFerry.layout" || data.version !== 1 ||
        Object.keys(data).length !== 3) throw Error("Unsupported format");
    const keys = normalizeLayoutEntries(data.keys, labels);
    if (!keys || data.keys.some(entry =>
      Object.keys(entry).some(key => !["value","x","y","scale","opacity","shape"].includes(key)) ||
      (entry.shape !== undefined && !["circle","square"].includes(entry.shape)) ||
      (entry.opacity !== undefined && (!Number.isFinite(entry.opacity) || entry.opacity < 0 || entry.opacity > 1)) ||
      (entry.scale !== undefined && entry.scale !== clampLayoutScale(entry.scale)))) throw Error("Invalid layout");
    return keys;
  }

  const api = {
    exportLayout, importLayout,
    readProfiles, saveProfiles,
    MIN_SENSITIVITY,
    MAX_SENSITIVITY,
    MIN_LAYOUT_SCALE,
    MAX_LAYOUT_SCALE,
    DEFAULT_LAYOUT_SCALE,
    LAYOUT_PRESET_META,
    SCROLL_NOTCH,
    SCROLL_REPEAT_DELAY_MS,
    SCROLL_REPEAT_INTERVAL_MS,
    IME_SENTINEL,
    MOBILE_SECONDARY_HINTS,
    clampSensitivity,
    clampLayoutScale,
    normalizeLayoutEntries,
    getLayoutPreset,
    parseReticlePreference,
    scrollButtonDelta,
    computeTwoFingerWheelDelta,
    createModifierLatchState,
    setModifierLatchEnabled,
    toggleLatchedModifier,
    resetModifierLatch,
    getMobileSecondaryHint,
    parseImeInput,
    sampleNetwork,
    filterLockedDelta,
    filterRelativeDelta,
    accumulateDelta,
    isMouseButtonsReleased,
    releasedPhysicalButtons,
    isContactOrphaned,
    shouldProcessDesktopState,
    computeWheelState,
    isTapWithinThreshold,
  };
  globalThis.RemoteInputGuard = api;
  if (typeof module !== "undefined" && module.exports) module.exports = api;
})();
