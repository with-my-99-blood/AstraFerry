const test = require('node:test');
const assert = require('node:assert/strict');
const {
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
  readProfiles,
  saveProfiles,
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
  filterLockedDelta,
  filterRelativeDelta,
  accumulateDelta,
  isMouseButtonsReleased,
  releasedPhysicalButtons,
  isContactOrphaned,
  shouldProcessDesktopState,
  computeWheelState,
  isTapWithinThreshold,
} = require('./input-guard.js');

test("English overlay displays measured metrics without disclosing network addresses", async () => {
  const vm = require("node:vm");
  const fs = require("node:fs");
  const path = require("node:path");
  const nodes = {};
  const $ = id => nodes[id] ??= {hidden:true, addEventListener(){}, getAttribute:() => "true"};
  const report = new Map([
    ["transport", {type:"transport", selectedCandidatePairId:"pair"}],
    ["pair", {remoteCandidateId:"remote", currentRoundTripTime:0.032}],
    ["remote", {address:"192.168.1.12"}],
    ["video", {type:"inbound-rtp", id:"stream", kind:"video", timestamp:1000, framesDecoded:1, totalDecodeTime:0.01,
      frameWidth:1280, frameHeight:720, bytesReceived:100, packetsReceived:1, packetsLost:0}]
  ]);
  const session = {pc:{getStats:async () => report}, hostInfo:{route:true}};
  const events = {};
  const context = vm.createContext({$, session, performance, linkedApp:false, navigator:{language:"en-US"},
    document:{documentElement:{}, querySelectorAll:() => [], addEventListener(type, cb){events[type] = cb;}}});
  for (const file of ["locale.js", "app-session.js"]) {
    vm.runInContext(fs.readFileSync(path.join(__dirname, file), "utf8"), context);
  }
  await context.updateStreamQuality(session);
  assert.equal($("performance-hud").hidden, true);
  report.set("video", {...report.get("video"), timestamp:2000, framesDecoded:61, totalDecodeTime:0.13,
    bytesReceived:1250100, packetsReceived:100, packetsLost:1});
  await context.updateStreamQuality(session);
  assert.match($("stream-quality").textContent, /192\.168/);
  assert.equal($("performance-hud").hidden, false);
  assert.equal($("performance-hud").textContent, "1280×720 · Video 60 FPS · 10.0 Mb/s · RTT 32 ms · Decode 2.0 ms · Loss 1.0%");
  const pending = context.updateStreamQuality(session);
  context.document.hidden = true;
  events.visibilitychange();
  context.document.hidden = false;
  events.visibilitychange();
  await pending;
  assert.equal(session.videoStats, undefined);
  assert.equal($("performance-hud").hidden, true);
  await context.updateStreamQuality(session);
  assert.equal($("performance-hud").hidden, true);
  report.set("video", {...report.get("video"), timestamp:3000, ssrc:2, framesDecoded:1});
  await context.updateStreamQuality(session);
  assert.equal($("performance-hud").hidden, true);
  report.set("video", {...report.get("video"), timestamp:4000, framesDecoded:61, totalDecodeTime:undefined});
  await context.updateStreamQuality(session);
  assert.doesNotMatch($("performance-hud").textContent, /Decode|NaN/);
  report.set("video", {...report.get("video"), timestamp:9000, framesDecoded:120});
  await context.updateStreamQuality(session);
  assert.equal($("performance-hud").hidden, true);
});

test("profiles migrate legacy controls without overwriting or leaking unrelated keys", () => {
  const labels = new Set(["b:0"]);
  const legacy = JSON.stringify([{value:"b:0", x:0.4, y:0.5, opacity:0.25, shape:"circle", extra:"ignored"}]);
  const values = new Map([["remote-input.fullscreen-layout.v1", legacy]]);
  const store = {getItem:key => values.get(key) ?? null, setItem:(k,v) => values.set(k,v)};
  const profiles = readProfiles(store, labels, "Original");
  assert.equal(values.size, 1);
  assert.equal(profiles.items[0].entries[0].opacity, 0.25);
  assert.equal(profiles.items[0].entries[0].extra, undefined);
  profiles.items.push({name:"Second", entries:null}, {name:"Empty", entries:[]});
  profiles.active = 1;
  saveProfiles(store, profiles, labels);
  assert.equal(values.get("remote-input.fullscreen-layout.v1"), legacy);
  assert.deepEqual(readProfiles(store, labels, "Default"), profiles);
});

test("invalid profiles and storage failures are surfaced to the editor", () => {
  const labels = new Set(["b:0"]);
  const store = {getItem:() => null, setItem:() => { throw Error("Quota"); }};
  const item = {name:"Profile", entries:null};
  assert.throws(() => saveProfiles(store, {active:0,items:[item]}, labels), /Quota/);
  for (const items of [[], [item, item], [{name:" ", entries:null}],
    [{name:"Bad", entries:[{value:"unknown",x:0,y:0}]}],
    Array.from({length:21}, (_, i) => ({name:String(i),entries:null}))]) {
    assert.throws(() => saveProfiles(store, {active:0,items}, labels), /Invalid/);
  }
  assert.throws(() => readProfiles({getItem:() => "{"}, labels, "Default"));
});

test('filterLockedDelta drops browser warp spikes and non-finite deltas', () => {
  assert.deepEqual(filterLockedDelta(12, -8, 500), {dx: 12, dy: -8});
  assert.equal(filterLockedDelta(0, 0, 500), null);
  assert.equal(filterLockedDelta(NaN, 5, 500), null);
  assert.equal(filterLockedDelta(1920, 0, 500), null);
  assert.equal(filterLockedDelta(0, -1600, 500), null);
  // During initial pointer-lock settle window (<100ms), drop moderate warp jumps.
  assert.equal(filterLockedDelta(450, 0, 20), null);
  assert.deepEqual(filterLockedDelta(40, -30, 20), {dx: 40, dy: -30});
  assert.deepEqual(filterLockedDelta(450, 0, 150), {dx: 450, dy: 0});
});

test('filterRelativeDelta rejects impossible viewport jumps', () => {
  assert.deepEqual(filterRelativeDelta(-24, 15), {dx: -24, dy: 15});
  assert.equal(filterRelativeDelta(0, 0), null);
  assert.equal(filterRelativeDelta(Infinity, 1), null);
  assert.equal(filterRelativeDelta(1800, 10), null);
});

test('accumulateDelta prevents NaN poisoning and clamps to protocol bounds', () => {
  assert.equal(accumulateDelta(0.5, 10, 1.5), 15.5);
  assert.equal(accumulateDelta(NaN, 10, 1), 10);
  assert.equal(accumulateDelta(5, NaN, 1), 5);
  assert.equal(accumulateDelta(5, 10, NaN), 15);
  assert.equal(accumulateDelta(32000, 2000, 1), 32767);
  assert.equal(accumulateDelta(-32000, -2000, 1), -32767);
});

test('isMouseButtonsReleased detects orphaned mouse drags when buttons is 0', () => {
  assert.equal(isMouseButtonsReleased({pointerType: 'mouse', buttons: 0}), true);
  assert.equal(isMouseButtonsReleased({pointerType: 'mouse', buttons: 1}), false);
  assert.equal(isMouseButtonsReleased({pointerType: 'touch', buttons: 0}), false);
});

test('releasedPhysicalButtons maps DOM buttons bitmask accurately', () => {
  // Only right button (bit 2 -> DOM button 2) is still pressed.
  assert.deepEqual(releasedPhysicalButtons(2, [0, 1, 2, 3, 4]), [0, 1, 3, 4]);
  // Left (1) + Middle (4) = 5 pressed.
  assert.deepEqual(releasedPhysicalButtons(5, [0, 1, 2]), [2]);
  // All released.
  assert.deepEqual(releasedPhysicalButtons(0, [0, 2]), [0, 2]);
});

test('isContactOrphaned identifies stale mouse, duplicate pointerId, and stalled look contacts', () => {
  assert.equal(isContactOrphaned({id: 1, pointerType: 'mouse', kind: 'screen', lastAt: 1000}, {pointerId: 1, pointerType: 'mouse'}, 1050), true);
  assert.equal(isContactOrphaned({id: 1, pointerType: 'mouse', kind: 'look', lastAt: 1000}, {pointerId: 2, pointerType: 'mouse'}, 1050), true);
  assert.equal(isContactOrphaned({id: 5, pointerType: 'touch', kind: 'look', lastAt: 1000}, {pointerId: 6, pointerType: 'touch'}, 2600), true);
  assert.equal(isContactOrphaned({id: 5, pointerType: 'touch', kind: 'look', lastAt: 1000}, {pointerId: 6, pointerType: 'touch'}, 1200), false);
  assert.equal(isContactOrphaned({id: 5, pointerType: 'touch', kind: 'screen', lastAt: 1000}, {pointerId: 6, pointerType: 'touch'}, 5000), false);
});

test('shouldProcessDesktopState accepts new resume tokens even when already available', () => {
  assert.equal(shouldProcessDesktopState('available', 0, 'blocked', undefined), true);
  assert.equal(shouldProcessDesktopState('available', 1, 'available', 1), false);
  assert.equal(shouldProcessDesktopState('available', 1, 'available', 2), true);
  assert.equal(shouldProcessDesktopState('available', 0, 'available', undefined), false);
});

test('computeWheelState handles deadzone, clamping, and all 8 directions without opposing keys', () => {
  const radius = 50;
  // Deadzone (< 20% of 50 = 10px)
  const center = computeWheelState(5, -5, radius);
  assert.equal(center.active, false);
  assert.deepEqual(center.keys, {KeyW: false, KeyA: false, KeyS: false, KeyD: false});

  // Invalid inputs return zeroed inactive state
  assert.equal(computeWheelState(NaN, 10, radius).active, false);
  assert.equal(computeWheelState(10, 10, 0).active, false);

  // All 8 directions
  const cases = [
    [0, -40, {KeyW: true, KeyA: false, KeyS: false, KeyD: false}],   // W (up)
    [40, -40, {KeyW: true, KeyA: false, KeyS: false, KeyD: true}],   // W+D (up-right)
    [40, 0, {KeyW: false, KeyA: false, KeyS: false, KeyD: true}],    // D (right)
    [40, 40, {KeyW: false, KeyA: false, KeyS: true, KeyD: true}],    // S+D (down-right)
    [0, 40, {KeyW: false, KeyA: false, KeyS: true, KeyD: false}],    // S (down)
    [-40, 40, {KeyW: false, KeyA: true, KeyS: true, KeyD: false}],   // S+A (down-left)
    [-40, 0, {KeyW: false, KeyA: true, KeyS: false, KeyD: false}],   // A (left)
    [-40, -40, {KeyW: true, KeyA: true, KeyS: false, KeyD: false}],  // W+A (up-left)
  ];
  for (const [dx, dy, expected] of cases) {
    const state = computeWheelState(dx, dy, radius);
    assert.equal(state.active, true);
    assert.deepEqual(state.keys, expected);
    assert.ok(Math.hypot(state.knobX, state.knobY) <= radius + 1e-6);
  }

  // Clamping beyond radius
  const far = computeWheelState(300, 400, radius);
  assert.ok(Math.abs(far.knobX - 30) < 1e-6);
  assert.ok(Math.abs(far.knobY - 40) < 1e-6);
});

test('isTapWithinThreshold distinguishes taps from vertical scroll gestures', () => {
  assert.equal(isTapWithinThreshold(100, 200, 103, 204), true);
  assert.equal(isTapWithinThreshold(100, 200, 100, 215), false);
  assert.equal(isTapWithinThreshold(NaN, 200, 100, 200), false);
});


test("rate control ignores idle and interrupted samples and recovers gradually", () => {
  const {sampleNetwork} = require("./input-guard.js");
  const state = {};
  for (let i=0;i<20;i++) assert.equal(sampleNetwork(state, .5, 5, 1000, .1), null);
  for (const loss of [.08, .08, 0, .05, .05]) assert.equal(sampleNetwork(state, loss, 80, 1000, .1), null);
  assert.equal(sampleNetwork(state, .05, 80, 1000, .1), "down");
  for (let i=0;i<15;i++) assert.equal(sampleNetwork(state, 0, 80, 1000, .1), null);
  assert.equal(sampleNetwork(state, 0, 80, 1000, .1), "up");
});

test('clampSensitivity supports up to 6x and accumulateDelta does not clip fast 6x swipes', () => {
  assert.equal(MIN_SENSITIVITY, 0.2);
  assert.equal(MAX_SENSITIVITY, 6);
  assert.equal(clampSensitivity(1), 1);
  assert.equal(clampSensitivity(4.5), 4.5);
  assert.equal(clampSensitivity(6), 6);
  assert.equal(clampSensitivity(9.5), 6);
  assert.equal(clampSensitivity(0.05), 0.2);
  assert.equal(clampSensitivity(NaN), 1);
  assert.equal(clampSensitivity(-2), 1);
  // Fast touch swipe at 6x sensitivity remains well inside protocol bounds.
  const swipe = filterRelativeDelta(300, -250);
  assert.deepEqual(swipe, {dx: 300, dy: -250});
  assert.equal(accumulateDelta(0, swipe.dx, clampSensitivity(6)), 1800);
  assert.equal(accumulateDelta(0, swipe.dy, clampSensitivity(6)), -1500);
  assert.equal(accumulateDelta(0, 1500, clampSensitivity(6)), 9000);
});

test('scroll button delta, repeat timing, and two-finger vertical wheel math', () => {
  assert.equal(SCROLL_NOTCH, 120);
  assert.ok(SCROLL_REPEAT_DELAY_MS >= 150 && SCROLL_REPEAT_DELAY_MS <= 350);
  assert.ok(SCROLL_REPEAT_INTERVAL_MS >= 50 && SCROLL_REPEAT_INTERVAL_MS <= 120);
  assert.equal(scrollButtonDelta('up'), 120);
  assert.equal(scrollButtonDelta('down'), -120);
  assert.equal(scrollButtonDelta('sideways'), 0);

  // Two-finger drag down (+24px) scrolls up (+120); drag up (-24px) scrolls down (-120).
  assert.deepEqual(computeTwoFingerWheelDelta(24, 0), {delta: 120, remainder: 0});
  assert.deepEqual(computeTwoFingerWheelDelta(-24, 0), {delta: -120, remainder: 0});

  // Sub-unit increments accumulate smoothly via remainder.
  const s1 = computeTwoFingerWheelDelta(0.1, 0);
  assert.equal(s1.delta, 0);
  assert.ok(Math.abs(s1.remainder - 0.5) < 1e-6);
  const s2 = computeTwoFingerWheelDelta(0.1, s1.remainder);
  assert.equal(s2.delta, 1);
  assert.ok(Math.abs(s2.remainder) < 1e-6);

  // Huge spikes and non-finite deltas are dropped safely.
  assert.deepEqual(computeTwoFingerWheelDelta(500, 0.25), {delta: 0, remainder: 0.25});
  assert.deepEqual(computeTwoFingerWheelDelta(NaN, 0.25), {delta: 0, remainder: 0.25});
});

test('modifier latch state machine tracks latched modifiers and releases all on turn-off/reset', () => {
  const state = createModifierLatchState();
  assert.equal(state.enabled, false);
  assert.equal(state.latched.size, 0);

  // When mode is OFF, toggling modifiers is a no-op (momentary mode handles keys).
  assert.deepEqual(toggleLatchedModifier(state, 'ControlLeft'), {action: 'none', code: 'ControlLeft'});
  assert.equal(state.latched.size, 0);

  // Turn ON -> latch Ctrl and Shift -> unlatch Shift -> turn OFF releases remaining Ctrl.
  assert.deepEqual(setModifierLatchEnabled(state, true), {enabled: true, released: []});
  assert.deepEqual(toggleLatchedModifier(state, 'ControlLeft'), {action: 'hold', code: 'ControlLeft'});
  assert.deepEqual(toggleLatchedModifier(state, 'ShiftLeft'), {action: 'hold', code: 'ShiftLeft'});
  assert.deepEqual(Array.from(state.latched), ['ControlLeft', 'ShiftLeft']);
  assert.deepEqual(toggleLatchedModifier(state, 'ShiftLeft'), {action: 'release', code: 'ShiftLeft'});
  assert.deepEqual(Array.from(state.latched), ['ControlLeft']);

  const off = setModifierLatchEnabled(state, false);
  assert.equal(off.enabled, false);
  assert.deepEqual(off.released, ['ControlLeft']);
  assert.equal(state.latched.size, 0);

  // Safety reset releases multiple latched modifiers and disables mode.
  setModifierLatchEnabled(state, true);
  toggleLatchedModifier(state, 'AltLeft');
  toggleLatchedModifier(state, 'MetaLeft');
  const cleared = resetModifierLatch(state);
  assert.equal(cleared.enabled, false);
  assert.deepEqual(cleared.released, ['AltLeft', 'MetaLeft']);
  assert.equal(state.enabled, false);
  assert.equal(state.latched.size, 0);
});

test('mobile keyboard secondary hints match reference layout across all 28 dual keys', () => {
  assert.equal(Object.keys(MOBILE_SECONDARY_HINTS).length, 28);
  const expected = [
    ['KeyQ', '1', ['Digit1']], ['KeyW', '2', ['Digit2']], ['KeyE', '3', ['Digit3']],
    ['KeyR', '4', ['Digit4']], ['KeyT', '5', ['Digit5']], ['KeyY', '6', ['Digit6']],
    ['KeyU', '7', ['Digit7']], ['KeyI', '8', ['Digit8']], ['KeyO', '9', ['Digit9']],
    ['KeyP', '0', ['Digit0']],
    ['KeyA', '~', ['ShiftLeft', 'Backquote']], ['KeyS', '@', ['ShiftLeft', 'Digit2']],
    ['KeyD', '#', ['ShiftLeft', 'Digit3']], ['KeyF', '$', ['ShiftLeft', 'Digit4']],
    ['KeyG', '%', ['ShiftLeft', 'Digit5']], ['KeyH', '&', ['ShiftLeft', 'Digit7']],
    ['KeyJ', '*', ['ShiftLeft', 'Digit8']], ['KeyK', '(', ['ShiftLeft', 'Digit9']],
    ['KeyL', ')', ['ShiftLeft', 'Digit0']],
    ['KeyZ', "'", ['Quote']], ['KeyX', '/', ['Slash']], ['KeyC', '-', ['Minus']],
    ['KeyV', '_', ['ShiftLeft', 'Minus']], ['KeyB', ':', ['ShiftLeft', 'Semicolon']],
    ['KeyN', ';', ['Semicolon']], ['KeyM', '`', ['Backquote']],
    ['Comma', '!', ['ShiftLeft', 'Digit1']], ['Period', '?', ['ShiftLeft', 'Slash']],
  ];
  for (const [code, label, codes] of expected) {
    const hint = getMobileSecondaryHint(code);
    assert.ok(hint, `missing hint for ${code}`);
    assert.equal(hint.label, label);
    assert.deepEqual(hint.codes, codes);
  }
  assert.equal(getMobileSecondaryHint('Space'), null);
  assert.equal(getMobileSecondaryHint('Enter'), null);
});

test('parseImeInput handles sentinel backspace, committed Chinese text, enter, and duplicate-clear no-op', () => {
  assert.deepEqual(parseImeInput(IME_SENTINEL), {action: 'none', text: ''});
  assert.deepEqual(parseImeInput(''), {action: 'backspace', text: ''});
  assert.deepEqual(parseImeInput(IME_SENTINEL + '你好世界', 'insertCompositionText'), {action: 'text', text: '你好世界'});
  assert.deepEqual(parseImeInput('hello' + IME_SENTINEL, 'insertText'), {action: 'text', text: 'hello'});
  assert.deepEqual(parseImeInput(IME_SENTINEL, 'insertLineBreak'), {action: 'enter', text: ''});
  assert.deepEqual(parseImeInput(IME_SENTINEL + '\n'), {action: 'enter', text: ''});
});

test('clampLayoutScale and normalizeLayoutEntries preserve legacy layouts and validate bounds', () => {
  assert.equal(MIN_LAYOUT_SCALE, 0.6);
  assert.equal(MAX_LAYOUT_SCALE, 2);
  assert.equal(DEFAULT_LAYOUT_SCALE, 1);
  assert.equal(clampLayoutScale(1.25), 1.25);
  assert.equal(clampLayoutScale(0.2), 0.6);
  assert.equal(clampLayoutScale(3.5), 2);
  assert.equal(clampLayoutScale(NaN), 1);
  assert.equal(clampLayoutScale(-1), 1);

  const valid = new Set(['w:wasd', 'b:0', 'b:2', 's:up', 'k:KeyW', 'k:Space']);
  // Legacy entries without scale default cleanly to 1.0.
  const legacy = normalizeLayoutEntries([
    {value: 'k:KeyW', x: 0.14, y: 0.6},
    {value: 'b:0', x: 0.85, y: 0.75},
  ], valid);
  assert.deepEqual(legacy, [
    {value: 'k:KeyW', x: 0.14, y: 0.6, scale: 1},
    {value: 'b:0', x: 0.85, y: 0.75, scale: 1},
  ]);

  // Explicit scales are clamped to [0.6, 2.0].
  const scaled = normalizeLayoutEntries([
    {value: 'w:wasd', x: 0.15, y: 0.75, scale: 0.3},
    {value: 's:up', x: 0.9, y: 0.6, scale: 2.8},
  ], valid);
  assert.deepEqual(scaled, [
    {value: 'w:wasd', x: 0.15, y: 0.75, scale: 0.6},
    {value: 's:up', x: 0.9, y: 0.6, scale: 2},
  ]);

  // Invalid layouts are rejected.
  assert.equal(normalizeLayoutEntries([{value: 'k:Unknown', x: 0.5, y: 0.5}], valid), null);
  assert.equal(normalizeLayoutEntries([{value: 'b:0', x: 1.5, y: 0.5}], valid), null);
  assert.equal(normalizeLayoutEntries([{value: 'b:0', x: 0.5, y: 0.5, scale: 'big'}], valid), null);
  assert.equal(normalizeLayoutEntries(new Array(19).fill({value: 'b:0', x: 0.5, y: 0.5}), valid, 18), null);
});

test('all 5 fixed layout presets are valid, bounded, non-overlapping, and support keys and wheel modes', () => {
  assert.equal(LAYOUT_PRESET_META.length, 5);
  assert.deepEqual(LAYOUT_PRESET_META.map((p) => p.id), ['balanced', 'fps', 'moba', 'office', 'compact']);
  assert.equal(getLayoutPreset('nonexistent'), null);

  for (const {id} of LAYOUT_PRESET_META) {
    for (const mode of ['keys', 'wheel']) {
      const entries = getLayoutPreset(id, mode);
      assert.ok(Array.isArray(entries) && entries.length >= 6 && entries.length <= 18,
        `preset ${id} (${mode}) count=${entries?.length}`);
      for (const entry of entries) {
        assert.ok(/^(w:wasd|b:[012]|s:(up|down)|k:[A-Za-z0-9]+)$/.test(entry.value),
          `preset ${id} invalid binding ${entry.value}`);
        assert.ok(entry.x >= 0 && entry.x <= 1 && entry.y >= 0 && entry.y <= 1,
          `preset ${id} out-of-bounds (${entry.x}, ${entry.y})`);
        assert.ok(entry.scale >= MIN_LAYOUT_SCALE && entry.scale <= MAX_LAYOUT_SCALE,
          `preset ${id} invalid scale ${entry.scale}`);
      }
      // Verify no two buttons sit on top of each other (normalized separation >= 0.08).
      for (let i = 0; i < entries.length; i++) {
        for (let j = i + 1; j < entries.length; j++) {
          const dist = Math.hypot(entries[i].x - entries[j].x, entries[i].y - entries[j].y);
          assert.ok(dist >= 0.08,
            `preset ${id} (${mode}) overlap between ${entries[i].value} and ${entries[j].value}: dist=${dist.toFixed(3)}`);
        }
      }
    }
  }
});

test('parseReticlePreference defaults to true and respects explicit false', () => {
  assert.equal(parseReticlePreference(null), true);
  assert.equal(parseReticlePreference(undefined), true);
  assert.equal(parseReticlePreference('true'), true);
  assert.equal(parseReticlePreference(true), true);
  assert.equal(parseReticlePreference('anything-else'), true);
  assert.equal(parseReticlePreference('false'), false);
  assert.equal(parseReticlePreference(false), false);
});
