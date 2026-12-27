const test = require("node:test");
const assert = require("node:assert/strict");
const vm = require("node:vm");
const fs = require("node:fs");

function pairedController() {
  const fields = {}, calls = [], frames = [], motion = [];
  let now = 0;
  const $ = id => fields[id] ??= {
    attrs: {"aria-pressed": String(id === "gyro-ads")},
    valueAsNumber: id === "pad-dead" ? 12 : 1,
    hidden: true,
    addEventListener(name, fn) { this[name] = fn; },
    getAttribute(name) { return this.attrs[name]; },
    setAttribute(name, v) { this.attrs[name] = v; }
  };
  const ctx = vm.createContext({
    $, linkedApp: true, location: {set href(v) { calls.push(v); }},
    window: {addEventListener(){}, removeEventListener(){}}, document: {addEventListener(){}},
    clearTimeout(){}, setTimeout(){}, performance:{now:()=>now},
    requestAnimationFrame(fn){ctx.tick=fn;}, cancelAnimationFrame(){},
    session:{gamepad:true,ready:true,epoch:3,control:{bufferedAmount:0}},
    owners:new Map(), active:()=>true, uiText:v=>v,
    sendControl(s,p){frames.push([...p]);return true;},
    addMotion(...args){motion.push(args);}
  });
  for (const name of ["gamepad","gyro"]) {
    vm.runInContext(fs.readFileSync(require.resolve("./" + name + ".js"), "utf8"), ctx);
  }
  return {ctx, $, calls, frames, motion, tick(t){now=t;ctx.tick(t);}};
}

test("paired Android callbacks reach controller packets and LT gates gyro motion", async () => {
  const {ctx, $, calls, frames, motion, tick} = pairedController();
  $("pad-toggle").click();
  await $("gyro-toggle").click();
  assert.deepEqual(calls, ["remoteinput://devices/1","remoteinput://devices/3"]);
  const pad = ctx.window.astraPad, gyro = ctx.window.astraGyro;
  const buttons = Array(16).fill(0);
  const axes = [0,0,0,0];
  pad.receive(6, axes, buttons);
  tick(10);
  ctx.session.padState = "connected";
  gyro.receive(0, 0, 10, 0);
  gyro.receive(10, 0, 10, 0);
  assert.equal(motion.length, 0);
  buttons[6] = 0.5;
  buttons[7] = 0.25;
  pad.receive(6, axes, buttons);
  tick(30);
  assert.deepEqual(frames[1].slice(0,10),[1,9,3,0,0,0,0,0,128,64]);
  gyro.receive(30, 0, 10, 0);
  gyro.receive(40, 0, 10, 0);
  assert.equal(motion.length, 1);
  assert.equal(motion[0][0], -1.2);
  $("gyro-stick").click();
  gyro.receive(50, 0, -120, 0);
  gyro.receive(60, 0, -120, 0);
  tick(62);
  assert.deepEqual(frames.at(-1).slice(14),[255,127,0,0]);
  tick(148);
  assert.deepEqual(frames.at(-1).slice(14),[0,0,0,0]);
  pad.receive(null,null,null);
  assert.deepEqual(frames.at(-1),[1,10,3,0,0,0]);
  pad.stop();
  gyro.stop();
  assert.deepEqual(calls.slice(-2),["remoteinput://devices/2","remoteinput://devices/0"]);
});

test("after a stalled frame the held button cannot reconnect until centered", () => {
  const {ctx, $, frames, tick} = pairedController();
  $("pad-toggle").click();
  const buttons = Array(16).fill(0);
  ctx.window.astraPad.receive(1,[0,0,0,0],buttons);
  tick(1);
  buttons[0] = 1;
  tick(21);
  tick(500);
  tick(600);
  assert.deepEqual(frames.map(p=>p[1]),[9,9,10]);
  buttons[0] = 0;
  tick(620);
  assert.equal(frames.at(-1)[1],9);
  ctx.session.padState = "center";
  buttons[3] = 1;
  tick(700);
  assert.equal(frames.length,4);
});
