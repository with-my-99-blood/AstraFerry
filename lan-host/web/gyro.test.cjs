const test = require("node:test");
const assert = require("node:assert/strict");
const {create, rotate} = require("./gyro.js");
const {packet} = require("./gamepad.js");

test("rotate natural sensor frame into each display orientation", () => {
  assert.deepEqual(rotate(1, 2, 0), [1, 2]);
  assert.deepEqual(rotate(1, 2, 90), [-2, 1]);
  assert.deepEqual(rotate(1, 2, -90), [2, -1]);
  assert.deepEqual(rotate(1, 2, 180), [-1, -2]);
});

test("angular integration is independent of sample frequency, with invert and gain", () => {
  for (const step of [10, 20, 40]) {
    const m = create();
    let x = 0, y = 0;
    for (let t = 0; t <= 1000; t += step) {
      const d = m.sample(t, 5, -10, 0, 2, true, true);
      if (d) { x += d.dx; y += d.dy; }
    }
    assert.ok(Math.abs(x - 240) < 0.001);
    assert.ok(Math.abs(y - 120) < 0.001);
  }
});

test("no jumps on resume, sensor gaps, invalid sample or rotation", () => {
  const m = create();
  const step = (t, angle = 0, aim = true) => m.sample(t, 30, 40, angle, 1, false, aim);
  assert.equal(step(5), undefined);
  assert.equal(step(20, 0, false), undefined);
  assert.equal(step(30), undefined);
  assert.equal(step(200), undefined);
  assert.equal(step(210, 90), undefined);
  assert.ok(step(220, 90).dy > 0);
  assert.equal(step(NaN), undefined);
  m.reset();
  assert.equal(step(240), undefined);
});

test("calibration removes drift, rejects moving samples and never moves while calibrating", () => {
  const m = create();
  m.calibrate();
  assert.equal(m.sample(0, 60, 0, 0, 1, false, true).state, "retry");
  m.calibrate();
  for (let i = 1; i <= 8; i++) {
    const r = m.sample(i * 100, 1, 0.6, 0, 1, false, true);
    assert.equal(r.state, i === 8 ? "calibrated" : "calibrating");
    assert.equal(r.dx, undefined);
  }
  m.sample(850, 1, 0.6, 0, 1, false, true);
  const d = m.sample(860, 1.1, 0.4, 0, 1, false, true);
  assert.equal(d.dx, 0);
  assert.equal(d.dy, 0);
});

test("gyro adds only to the right stick, saturates without wrapping and releases", () => {
  const pad = {axes: [0, 0, 0.5, 0], buttons: []};
  const raw = packet(1, pad);
  const mixed = packet(1, pad, 0.12, [1.1, 0.5]);
  assert.deepEqual(mixed.slice(0, 14), raw.slice(0, 14));
  const view = new DataView(mixed.buffer);
  assert.equal(view.getInt16(14, true), 32767);
  assert.equal(view.getInt16(16, true), -16383);
  assert.deepEqual(packet(1, pad), raw);
});
