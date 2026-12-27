const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const vm = require("node:vm");
const {stick, select, packet, atRest} = require("./gamepad.js");

function makePad(index = 0) {
  return {index, connected: true, mapping: "standard", axes: [0, 0, 0, 0], buttons: Array(16).fill(0)};
}

test("both sticks use radial dead zone and signed Y-up extremes", () => {
  assert.deepEqual(stick(0.06, -0.08, 0.12), [0, 0]);
  assert.deepEqual(stick(-1, 0, 0.1), [-32768, 0]);
  assert.deepEqual(stick(0, -1, 0), [0, 32767]);
  assert.deepEqual(stick(1, 1, 0), [23170, -23170]);
  assert.deepEqual(stick(Infinity, NaN, 0), [0, 0]);
});

test("standard buttons, triggers and little-endian epoch round-trip", () => {
  const pad = makePad();
  assert.ok(atRest(packet(1, pad)));
  pad.axes = [-1, 0, 0, -1];
  pad.buttons.fill({pressed: true, value: 1});
  pad.buttons[6] = {pressed: false, value: 0.25};
  pad.buttons[7] = 0.73;
  const bytes = packet(0x12345678, pad);
  assert.equal(atRest(bytes), false);
  assert.deepEqual([...bytes], [1,9,120,86,52,18,255,243,64,186,0,128,0,0,0,0,255,127]);
  assert.deepEqual([...packet(0x12345678)], [1,10,120,86,52,18]);
});

test("retain the selected pad and reject ambiguous device mappings", () => {
  const pads = [null, {...makePad(1), mapping: ""}, makePad(2), makePad(3)];
  assert.equal(select(pads).index, 2);
  assert.equal(select(pads, 3).index, 3);
  pads[3].connected = false;
  assert.equal(select(pads, 3), undefined);
});

test("no input before opt-in and neutral, heartbeat, blur detach and epoch isolation", () => {
  const pad = makePad();
  const listeners = {}, sent = [], fields = {};
  const node = id => fields[id] ??= {valueAsNumber: 12, setAttribute(){},
    addEventListener(name, fn){listeners[id + name] = fn;}};
  const ctx = {window:node("win"), document:node("doc"), $:node, linkedApp:false,
    navigator:{getGamepads:()=>[pad]}, requestAnimationFrame(fn){ctx.tick = fn;},cancelAnimationFrame(){},
    active:()=>true, session:{ready:true,epoch:1,control:{bufferedAmount:0}},
    sendControl(s,bytes){sent.push([...bytes]);return true;},uiText:x=>x};
  vm.runInNewContext(fs.readFileSync(require.resolve("./gamepad.js"), "utf8"), ctx);
  listeners["pad-toggleclick"]();
  assert.equal(ctx.tick, undefined);
  ctx.session.gamepad = true;
  listeners["pad-toggleclick"]();
  pad.buttons[0] = 1;
  ctx.tick(0);
  assert.equal(sent.length, 0);
  pad.buttons[0] = 0;
  ctx.tick(16);
  ctx.tick(50);
  ctx.tick(116);
  assert.equal(sent.length, 2);
  listeners.winblur();
  assert.deepEqual(sent[2], [1,10,1,0,0,0]);
  ctx.tick(200);
  listeners.winfocus();
  ctx.session.epoch++;
  ctx.tick(216);
  assert.equal(sent[3][2], 2);
  ctx.window.astraPad.stop();
  assert.deepEqual(sent[4], [1,10,2,0,0,0]);
});
