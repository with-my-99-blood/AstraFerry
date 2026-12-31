const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const guard = require("./input-guard.js");
const oldKey = "remote-input.fullscreen-layout.v1";
const key = "remote-input.profiles.v1";
const left = {value:"b:0", x:0.32, y:0.88, shape:"circle", opacity:0.65, scale:1};
const labels = new Set(["b:0","w:wasd"]);
const read = file => fs.readFileSync(path.join(__dirname, file), "utf8");

function translator(origin, search, language, saved) {
  const context = vm.createContext({
    document: {documentElement:{}, querySelectorAll:() => []},
    location: {origin, search}, navigator: {language}, URLSearchParams,
    localStorage: {getItem: () => saved},
  });
  return vm.runInContext(read("locale.js") + "\nuiText", context);
}

test("only the bundled Android origin takes its language from the app", () => {
  const host = "https://example.org";
  const app = "https://controller.invalid";
  const text = "等待配对";
  assert.equal(translator(host, "?lang=en", "zh-CN", "auto")(text), text);
  assert.equal(translator(host, "", "en-US", null)(text), "Waiting to pair");
  assert.equal(translator(host, "", "en-GB", "zh")(text), text);
  assert.equal(translator(host, "", "zh-CN", "en")(text), "Waiting to pair");
  assert.equal(translator(app, "?lang=zh", "en", "en")(text), text);
  assert.equal(translator(app, "?lang=en", "zh", "zh")(text), "Waiting to pair");
});

test("English covers controller labels, accessibility text and literal UI messages", () => {
  const translate = translator("https://example.org", "", "en");
  const labels = new Set();
  for (const m of read("index.html").matchAll(/>([^<>]+)<|(?:aria-label|title|placeholder)="([^"]+)"/g)) {
    labels.add((m[1] ?? m[2]).trim());
  }
  for (const file of fs.readdirSync(__dirname).filter(f => f.endsWith(".js"))) {
    for (const m of read(file).matchAll(/uiText\("([^"\n]+)"\)/g)) labels.add(m[1]);
  }
  assert.deepEqual([...labels].filter(s => /\p{Script=Han}/u.test(s) &&
    s !== "简体中文" && translate(s) === s), []);
});

test("portable layout round-trip only includes button settings", () => {
  const code = guard.exportLayout([{...left, token:"private", url:"private", name:"private"}], labels);
  assert.doesNotMatch(code, /private/);
  assert.deepEqual(guard.importLayout(code, labels), [left]);
  const base = JSON.parse(code);
  for (const bad of [
    {...base,version:2}, {...base,extra:"unrelated"}, {...base,keys:Array(19).fill(left)},
    ...[{x:-0.1},{value:"k:NoSuchCode"},{scale:3},{opacity:2},{shape:"hidden"},{url:"private"}]
      .map(fields => ({...base,keys:[{...left,...fields}]})),
  ]) assert.throws(() => guard.importLayout(JSON.stringify(bad), labels));
  assert.throws(() => guard.importLayout(" ".repeat(8193), labels));
});

// Execute both production scripts with lightweight event targets and a real storage boundary.
function setup(initial = {}, locale = "en", offline = false) {
  class Element {
    dataset = {};
    children = [];
    hidden = true;
    value = "";
    listeners = {};
    style = {setProperty(){}};
    classList = {toggle(){}, add(){}, remove(){}};
    setPointerCapture(id) { this.captured = id; }
    setAttribute(name, value) { this[name] = value; }
    getAttribute(name) { return this[name]; }
    querySelectorAll() { return []; }
    querySelector(selector) { return selector === ".layout-kicker" ? new Element() : null; }
    closest() { return this; }
    append(...els) { this.children.push(...els); }
    replaceChildren(...els) { this.children = els; }
    addEventListener(name, handler) { (this.listeners[name] ??= []).push(handler); }
    dispatchEvent(event) { for (const handler of this.listeners[event.type] ?? []) handler(event); }
    click() { if (!this.disabled) this.dispatchEvent({type:"click"}); }
    focus() { document.activeElement = this; }
    select() { this.focus(); }
    getBoundingClientRect() { return {left:0, top:0, width:900, height:450}; }
  }
  const values = new Map(Object.entries(initial));
  const localStorage = {
    getItem: k => values.get(k) ?? null,
    setItem: (k,v) => values.set(k,v),
  };
  const elements = new Map([...read("index.html").matchAll(/\bid="([^"]+)"/g)].map(m => [m[1],new Element()]));
  const $ = id => elements.get(id);
  const document = Object.assign(new Element(), {body:new Element(), documentElement:{},
    getElementById:$, createElement:() => new Element()});
  document.body.dataset.state = offline ? "settings" : "connected";
  $("screen-input").dataset.enabled = String(!offline);
  const events = [];
  document.addEventListener("remote-layout-edit", e => events.push(e.detail.editing));
  const ctx = vm.createContext({
    document, window:new Element(), navigator:{language:locale}, localStorage, RemoteInputGuard:guard,
    CustomEvent: class {constructor(type,options){this.type=type;this.detail=options?.detail;}},
    Option: class {constructor(text,value){this.text=text;this.value=value;}},
    MutationObserver: class {observe(){}},
  });
  for (const file of ["locale.js","controls.js","layout.js"]) vm.runInContext(read(file),ctx);
  if (offline) return {$,document,events,values,localStorage,ctx};
  document.fullscreenElement = $("console");
  document.dispatchEvent({type:"fullscreenchange"});
  $("fullscreen-layout-toggle").click();
  return {$,document,events,values,localStorage,ctx};
}

test("offline settings save a profile for a later paired session without a video stream", () => {
  const {$,values,events} = setup({}, "zh-CN", true);
  assert.equal($("local-settings").hidden,false);
  assert.equal($("local-preferences").children.length,3);
  $("local-edit").click();
  assert.equal($("local-settings").hidden,true);
  $("profile-code").value = guard.exportLayout([left],labels);
  $("profile-import").click();
  $("profile-name").value = "弓箭";
  $("layout-save").click();
  assert.deepEqual(events,[true,false]);
  assert.equal($("local-settings").hidden,false);
  const paired = setup(Object.fromEntries(values));
  assert.equal(paired.$("profile-name").value,"弓箭");
  paired.$("layout-save").click();
  assert.equal(paired.$("fullscreen-layout-layer").children[0].dataset.button,"0");
  $("local-edit").click();
  $("profile-delete").click();
  $("layout-cancel").click();
  assert.equal(JSON.parse(values.get(key)).items.length,2);
});

test("dragging the closed dock does not expand it", () => {
  const {$} = setup();
  $("layout-cancel").click();
  const root = $("console").dataset;
  const dock = $("fullscreen-dock-toggle");
  for (const type of ["pointerdown","pointermove","pointerup"]) {
    dock.dispatchEvent({type,pointerId:1,clientX:type==="pointerdown"?850:30,clientY:type==="pointerdown"?20:410});
  }
  dock.click();
  assert.equal(root.dockLeft,"true");
  assert.equal(root.dockBottom,"true");
  assert.equal(root.dockExpanded,"false");
});

test("landscape lock toggles, releases on exit and ignores late completion", async () => {
  const {$,document,ctx} = setup();
  $("layout-cancel").click();
  const toggle = $("landscape-toggle");
  let locked = false;
  let finish;
  ctx.window.screen = {orientation:{
    lock:async mode => {locked = mode;},
    unlock:() => {locked = false;},
  }};
  toggle.click();
  await new Promise(resolve => setImmediate(resolve));
  assert.equal(locked,"landscape");
  assert.equal(toggle["aria-pressed"],"true");
  toggle.click();
  assert.equal(locked,false);
  toggle.click();
  await new Promise(resolve => setImmediate(resolve));
  document.fullscreenElement = null;
  document.dispatchEvent({type:"fullscreenchange"});
  assert.equal(locked,false);
  document.fullscreenElement = $("console");
  document.dispatchEvent({type:"fullscreenchange"});
  ctx.window.screen.orientation.lock = () => new Promise(resolve => {finish = resolve;});
  toggle.click();
  document.fullscreenElement = null;
  document.dispatchEvent({type:"fullscreenchange"});
  locked = true;
  finish();
  await new Promise(resolve => setImmediate(resolve));
  assert.equal(locked,false);
  assert.equal(toggle["aria-pressed"],"false");
});

test("editor copies, renames, switches, deletes and saves without changing the legacy record", () => {
  const legacy = JSON.stringify([left]);
  const {$,values,events} = setup({[oldKey]:legacy});
  assert.deepEqual(events,[true]);
  assert.equal($("fullscreen-layout-layer").children[0].dataset.button, undefined);
  $("profile-copy").click();
  $("profile-name").value = "Aim";
  $("layout-opacity").valueAsNumber = 35;
  $("layout-opacity").dispatchEvent({type:"input"});
  $("profile-new").click();
  assert.equal($("profile-select").children.length,3);
  $("profile-delete").click();
  $("profile-select").value = "0";
  $("profile-select").dispatchEvent({type:"change"});
  $("layout-save").click();
  const saved = JSON.parse(values.get(key));
  assert.equal(saved.active,0);
  assert.equal(saved.items.length,2);
  assert.equal(saved.items[0].entries[0].opacity,0.65);
  assert.equal(saved.items[1].name,"Aim");
  assert.equal(saved.items[1].entries[0].opacity,0.35);
  assert.equal(values.get(oldKey),legacy);
  assert.deepEqual(events,[true,false]);
  assert.equal($("fullscreen-layout-layer").children[0].dataset.button,"0");
});

test("import is preview-only, cancel discards changes, last profile cannot be deleted", () => {
  const {$,values,events} = setup({[oldKey]:JSON.stringify([left])}, "zh-CN");
  assert.equal($("profile-delete").disabled,true);
  $("profile-export").click();
  assert.deepEqual(guard.importLayout($("profile-code").value,labels),[left]);
  $("profile-import").click();
  assert.equal($("profile-select").children.length,2);
  assert.equal(values.has(key),false);
  $("layout-cancel").click();
  assert.deepEqual(events,[true,false]);
  assert.equal(values.has(key),false);
  $("fullscreen-layout-toggle").click();
  assert.equal($("profile-select").children.length,1);
  assert.equal($("profile-code").value,"");
});

test("keyboard fallback keeps editing active and handles quota errors without losing the draft", () => {
  for (const id of ["profile-code","profile-name"]) {
    const {$,document,events,localStorage} = setup();
    $(id).focus();
    document.fullscreenElement = null;
    document.dispatchEvent({type:"fullscreenchange"});
    assert.equal($("console").dataset.immersive,"true");
    $("profile-name").value = "Keep me";
    localStorage.setItem = () => { throw Error("No space"); };
    $("layout-save").click();
    assert.equal($("profile-name").value,"Keep me");
    assert.equal($("profile-error").hidden,false);
    assert.deepEqual(events,[true]);
  }
});

test("movement defaults to virtual wheel and keeps fullscreen and layout pills in sync", () => {
  const {$,values} = setup({}, "zh-CN");
  assert.equal($("console").dataset.moveMode, "wheel");
  assert.equal($("fullscreen-move-wheel").getAttribute("aria-pressed"), "true");
  assert.equal($("fullscreen-move-keys").getAttribute("aria-pressed"), "false");
  assert.equal($("layout-move-wheel").getAttribute("aria-pressed"), "true");
  assert.equal($("move-mode-wheel").getAttribute("aria-pressed"), "true");
  assert.equal($("fullscreen-move-mode").getAttribute("aria-pressed"), "true");
  assert.equal($("fullscreen-layout-layer").children.length, 1);

  $("fullscreen-move-keys").click();
  assert.equal($("console").dataset.moveMode, "keys");
  assert.equal(values.get("remote-input.move-mode.v1"), "keys");
  assert.equal($("fullscreen-move-keys").getAttribute("aria-pressed"), "true");
  assert.equal($("layout-move-keys").getAttribute("aria-pressed"), "true");
  assert.equal($("move-mode-keys").getAttribute("aria-pressed"), "true");
  assert.equal($("fullscreen-move-mode").getAttribute("aria-pressed"), "false");
  assert.equal($("fullscreen-layout-layer").children.length, 0);

  $("layout-move-wheel").click();
  assert.equal($("console").dataset.moveMode, "wheel");
  assert.equal(values.get("remote-input.move-mode.v1"), "wheel");
  assert.equal($("fullscreen-move-wheel").getAttribute("aria-pressed"), "true");
  assert.equal($("fullscreen-layout-layer").children.length, 1);

  const savedKeys = setup({"remote-input.move-mode.v1": "keys"}, "zh-CN");
  assert.equal(savedKeys.$("console").dataset.moveMode, "keys");
  assert.equal(savedKeys.$("fullscreen-move-keys").getAttribute("aria-pressed"), "true");
  assert.equal(savedKeys.$("fullscreen-move-wheel").getAttribute("aria-pressed"), "false");
});
