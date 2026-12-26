const test = require("node:test");
const assert = require("node:assert/strict");
const {describe} = require("./connection-check.js");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");

test("reports use closed categories even when host and exception contain secrets", () => {
  const secret = "192.168.99.89?secret=abc";
  const result = describe({step: secret, token: secret, offerStatus: secret, attempt: secret,
    hostInfo: {version:secret}, message:secret, pc:{localDescription:secret}}, true, true);
  assert.equal(result.report, "AstraFerry / Android / host / - / retry 0");
  assert.ok(!JSON.stringify(result).includes(secret));
  for (const step of ["__proto__", "constructor", ["code"], null]) {
    assert.equal(describe({step}, false, true).title, "Reach host");
  }
});

test("relay and LAN conflicts have different remedies, both languages cover all stages", () => {
  assert.match(describe({step:"offer", offerStatus:409}, false, true).hint, /other controller/);
  assert.match(describe({step:"claim", offerStatus:409, rendezvous:true}, false, true).hint, /one-time/);
  for (const step of ["browser","host","code","claim","gather","offer","transport","input","live","video"]) {
    const zh = describe({step}, false, false);
    const en = describe({step}, false, true);
    assert.match(zh.hint, /\p{Script=Han}/u);
    assert.doesNotMatch(en.hint, /\p{Script=Han}/u);
    assert.equal(zh.report, en.report);
    assert.ok(en.report.includes(" / " + step + " / "));
  }
});

test("Android errors distinguish verification, service, authorization and storage", () => {
  for (const [offerStatus, hint] of [[495,/Verify/],[521,/port/],[401,/expired/],[507,/Unlock/],[504,/firewall/]]) {
    const result = describe({offerStatus, step:"host", attempt:2}, true, true);
    assert.match(result.hint, hint);
    assert.equal(result.report, "AstraFerry / Android / host / " + offerStatus + " / retry 2");
  }
});

test("failure UI copies only the safe line, with manual fallback on insecure HTTP", async () => {
  const elements = {};
  const $ = id => elements[id] ||= {addEventListener(event, callback) { this[event] = callback; }};
  const context = vm.createContext({$, navigator:{}, linkedApp:false, uiText:x=>x,
    document:{documentElement:{lang:"en"}, addEventListener() {}}});
  for (const file of ["connection-check.js", "app-session.js"]) {
    vm.runInContext(fs.readFileSync(path.join(__dirname, file), "utf8"), context);
  }
  context.showFailure({step:"input",token:"SENSITIVE"});
  const field = $("failure-report");
  field.focus = () => {};
  field.select = () => { field.selected = true; };
  await $("failure-copy").click();
  assert.equal(field.selected, true);
  let copied;
  context.navigator.clipboard = {writeText: async text => {copied = text;}};
  await $("failure-copy").click();
  assert.equal(copied, "AstraFerry / Web / input / - / retry 0");
});
