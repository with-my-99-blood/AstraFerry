const test = require("node:test");
const assert = require("node:assert/strict");
const vm = require("node:vm");
const fs = require("node:fs");
const path = require("node:path");
const guard = require("./input-guard.js");

function controller() {
  function target(dataset = {}) {
    const handlers = {};
    return {
      dataset, classList: {add() {}, remove() {}}, contains: () => false,
      closest(selector) { return selector.includes("[data-key]") || selector.includes(".layout-key") ? this : null; },
      addEventListener(type, fn) { (handlers[type] ??= []).push(fn); },
      fire(type, pointerId, clientX, button) {
        const event = {type, pointerId, clientX, clientY: 30, button: 0,
          pointerType: "touch", target: button ?? this, preventDefault() { this.prevented = true; }};
        for (const fn of handlers[type] ?? []) fn(event);
        return event;
      },
    };
  }
  const log = [];
  const ctx = {
    document: target(), window: target(), screenInput: target({enabled: "true"}), look: target(),
    marker: {style: {}}, $: () => target(), screenMode: "touch", locked: false,
    active: () => true, videoAvailable: () => true, RemoteInputGuard: guard, uiText: text => text,
    video: {videoWidth: 800, videoHeight: 400,
      getBoundingClientRect: () => ({width: 800, height: 400, top: 0, left: 0})},
    now: 0, performance: {now: () => ctx.now}, lastDesktopTap: undefined,
    screenContact: null, lookContact: null, wheelContact: null, scrollHold: null, twoFingerScroll: null,
    surfaceTouches: new Map(), contactButtons: new Map(), pendingKeyboardTouches: new Map(),
    identityFor: b => b.dataset.key ? "k:" + b.dataset.key : "b:" + b.dataset.button,
    hold(id, source, point) { log.push(["down", id, point?.x]); return true; },
    release(id, source, point) { log.push(["up", id, point?.x]); },
    addMotion: (x,y) => log.push(["move", x,y]), queuePosition: p => log.push(["drag", p.x]),
  };
  vm.runInNewContext(fs.readFileSync(path.join(__dirname, "app-pointer.js"), "utf8"), ctx);
  return {ctx, log, target};
}

test("wide landscape preserves aspect ratio and excludes both side bars", () => {
  const {ctx} = controller();
  Object.assign(ctx.video, {videoWidth:1600,videoHeight:1000,
    getBoundingClientRect:()=>({width:2800,height:1272,top:0,left:0})});
  assert.equal(ctx.screenPoint({clientX:50,clientY:636}),null);
  assert.equal(ctx.screenPoint({clientX:2750,clientY:636}),null);
  const center = ctx.screenPoint({clientX:1400,clientY:636});
  assert.deepEqual([center.x,center.y],[32768,32768]);
  assert.equal(ctx.screenPoint({clientX:50,clientY:636},true).x,0);
  assert.equal(ctx.screenPoint({clientX:2750,clientY:636},true).x,65535);
});

test("two slightly displaced taps send exactly two clicks at one desktop pixel", () => {
  const {ctx, log} = controller();
  for (const x of [100, 111]) {
    ctx.screenInput.fire("pointerdown", 1, x);
    ctx.document.fire("pointermove", 1, x + 2);
    ctx.window.fire("pointerup", 1, x + 3);
    ctx.now += 150;
  }
  assert.deepEqual(log.map(row => row[0]), ["down","up","down","up"]);
  assert.equal(new Set(log.map(row => row[2])).size, 1);
});

test("slow taps stay separate and deliberate dragging still moves", () => {
  const {ctx, log} = controller();
  ctx.screenInput.fire("pointerdown", 1, 100);
  ctx.window.fire("pointerup", 1, 100);
  ctx.now += 500;
  ctx.screenInput.fire("pointerdown", 2, 110);
  ctx.document.fire("pointermove", 2, 160);
  ctx.window.fire("pointerup", 2, 160);
  assert.notEqual(log[0][2], log[2][2]);
  assert.equal(log[3][0], "drag");
});

test("charge survives context menu, simultaneous movement and dragging off button", () => {
  const {ctx, log, target} = controller();
  const attack = target({button: "0"});
  ctx.document.fire("pointerdown", 1, 150, attack);
  ctx.now += 4000;
  assert.ok(ctx.window.fire("contextmenu", 1, 150, attack).prevented);
  ctx.document.fire("pointerdown", 2, 80, target({key:"KeyW"}));
  ctx.document.fire("pointermove", 2, 100);
  ctx.document.fire("pointermove", 1, 152);
  ctx.document.fire("pointermove", 1, 210);
  ctx.window.fire("pointercancel", 2, 100);
  ctx.window.fire("pointerup", 1, 210);
  ctx.document.fire("lostpointercapture", 1, 210);
  assert.deepEqual(log.map(row => row.slice(0,2)),
    [["down","b:0"],["down","k:KeyW"],["move",60],["up","k:KeyW"],["up","b:0"]]);
});

test("appearance survives reload, transparent keys and old layouts are supported", () => {
  const base = {value:"k:KeyE", x:0.5, y:0.2, scale:1};
  const entries = [base, {...base, shape:"circle", opacity:0}, {...base, shape:"square", opacity:0.55}];
  assert.deepEqual(guard.normalizeLayoutEntries(JSON.parse(JSON.stringify(entries))), entries);
});
