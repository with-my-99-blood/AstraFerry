"use strict";

const $ = (id) => document.getElementById(id);
const look = $("look-zone");
const video = $("video");
const pairCode = $("pair-code");
const keyPanel = $("keyboard-panel");
const keyToggle = $("keyboard-toggle");
const controlLabel = "input-control-v1";
const motionLabel = "input-motion-v1";
const maxDelta = 32767;
const shortcutKeys = [
  ["Ctrl + C", "ControlLeft", "KeyC"],
  ["Ctrl + V", "ControlLeft", "KeyV"],
  ["Ctrl + Z", "ControlLeft", "KeyZ"],
  ["Alt + Tab", "AltLeft", "Tab"],
  ["Win + D", "MetaLeft", "KeyD"],
  ["Shift + Tab", "ShiftLeft", "Tab"],
];

const keyboardRows = [
  ["Escape", ...Array.from({length: 12}, (_, i) => "F" + (i + 1))],
  Array.from({length: 12}, (_, i) => "F" + (i + 13)),
  ["Backquote", ..."1234567890".split("").map(n => "Digit" + n), "Minus", "Equal", "Backspace"],
  ["Tab", ..."QWERTYUIOP".split("").map(c => "Key" + c), "BracketLeft", "BracketRight", "Backslash"],
  ["CapsLock", ..."ASDFGHJKL".split("").map(c => "Key" + c), "Semicolon", "Quote", "Enter"],
  ["ShiftLeft", "IntlBackslash", ..."ZXCVBNM".split("").map(c => "Key" + c), "Comma", "Period", "Slash", "ShiftRight"],
  ["ControlLeft", "MetaLeft", "AltLeft", "Space", "AltRight", "MetaRight", "ContextMenu", "ControlRight"],
  ["PrintScreen", "ScrollLock", "Pause", "Insert", "Delete", "Home", "End", "PageUp", "PageDown", "ArrowUp", "ArrowLeft", "ArrowDown", "ArrowRight"],
  ["NumLock", "NumpadDivide", "NumpadMultiply", "NumpadSubtract", "Numpad7", "Numpad8", "Numpad9", "NumpadAdd"],
  ["Numpad4", "Numpad5", "Numpad6", "Numpad1", "Numpad2", "Numpad3", "NumpadEnter", "Numpad0", "NumpadDecimal"],
  ["NumpadEqual", "NumpadComma", "IntlRo", "IntlYen"],
];
const keyNames = {
  Escape: "Esc", Backquote: "`", Minus: "-", Equal: "=", Backspace: "退格", Tab: "Tab",
  BracketLeft: "[", BracketRight: "]", Backslash: "\\", CapsLock: "Caps", Semicolon: ";",
  Quote: "'", Enter: "Enter", ShiftLeft: "L Shift", ShiftRight: "R Shift", Comma: ",",
  Period: ".", Slash: "/", ControlLeft: "L Ctrl", ControlRight: "R Ctrl",
  MetaLeft: "L Win", MetaRight: "R Win", AltLeft: "L Alt", AltRight: "R Alt",
  Space: "空格", ContextMenu: "菜单", PrintScreen: "PrtSc", ScrollLock: "ScrLk",
  Insert: "Ins", Delete: "Del", PageUp: "PgUp", PageDown: "PgDn",
  ArrowUp: "↑", ArrowLeft: "←", ArrowDown: "↓", ArrowRight: "→",
  NumLock: "Num", NumpadDivide: "小键 /", NumpadMultiply: "小键 *", NumpadSubtract: "小键 -",
  NumpadAdd: "小键 +", NumpadDecimal: "小键 .", NumpadEnter: "小键 ↵",
  NumpadEqual: "小键 =", NumpadComma: "小键 ,", IntlBackslash: "ISO \\",
  IntlRo: "JIS ろ", IntlYen: "JIS ¥",
};
const encoder = new TextEncoder();
const keyBytes = new Map(keyboardRows.flat().map((code) => [code, encoder.encode(code)]));
const owners = new Map();
const contactButtons = new Map();
let session;
let lookContact;
let locked = false;
let xPending = 0;
let yPending = 0;
let motionFrame = 0;
let hostInfo = {};

function setStatus(state, message) {
  document.body.dataset.state = state;
  $("status").textContent = message;
  $("connect").disabled = state === "connecting" || state === "connected";
  $("disconnect").disabled = state !== "connecting" && state !== "connected";
  pairCode.disabled = $("connect").disabled;
  $("pointer-lock").disabled = state !== "connected";
}

function frame(opcode, size) {
  const bytes = new Uint8Array(size);
  bytes.set([1, opcode]);
  return bytes;
}

function resetFrame(epoch) {
  const bytes = frame(1, 6);
  new DataView(bytes.buffer).setUint32(2, epoch, true);
  return bytes;
}

function motionPacket(epoch, seq, x, y) {
  const bytes = frame(4, 18);
  const data = new DataView(bytes.buffer);
  data.setUint32(2, epoch, true);
  data.setUint32(6, seq, true);
  data.setInt32(10, x, true);
  data.setInt32(14, y, true);
  return bytes;
}

function sendControl(s, message) {
  if (session !== s || s.control.readyState !== "open") return false;
  try {
    if (s.control.bufferedAmount > 32768) throw new Error("控制通道积压");
    s.control.send(message);
    return true;
  } catch {
    closeSession(s, "连接中断，请重新配对。", "error");
    return false;
  }
}

function active() {
  return session?.ready === true;
}

function sendTransition(identity, down) {
  if (!active()) return false;
  const id = identity.slice(2);
  if (identity.startsWith("k:")) {
    const key = keyBytes.get(id);
    const bytes = frame(2, 3 + key.length);
    bytes[2] = Number(down);
    bytes.set(key, 3);
    return sendControl(session, bytes);
  }
  const bytes = frame(3, 4);
  bytes[2] = Number(id);
  bytes[3] = Number(down);
  return sendControl(session, bytes);
}

function identityFor(button) {
  return button.dataset.key ? "k:" + button.dataset.key : "b:" + button.dataset.button;
}

function updateHeld() {
  for (const button of document.querySelectorAll("[data-key], [data-button]")) {
    const inputs = owners.get(identityFor(button));
    const pressed = button.dataset.sticky ? inputs?.has(button) : inputs?.size > 0;
    button.classList.toggle("held", Boolean(pressed));
    if (button.dataset.sticky) button.setAttribute("aria-pressed", String(Boolean(pressed)));
  }
}

function hold(identity, source) {
  if (!active()) return;
  let current = owners.get(identity);
  if (!current) {
    if (!sendTransition(identity, true)) return;
    current = new Set();
    owners.set(identity, current);
  }
  current.add(source);
  updateHeld();
}

function release(identity, source) {
  const current = owners.get(identity);
  if (!current?.delete(source)) return;
  if (current.size === 0) {
    owners.delete(identity);
    sendTransition(identity, false);
  }
  updateHeld();
}

function tap(codes) {
  const source = Symbol("tap");
  for (const code of codes) hold("k:" + code, source);
  for (const code of [...codes].reverse()) release("k:" + code, source);
}

function clearLocalInput() {
  owners.clear();
  contactButtons.clear();
  lookContact = undefined;
  look.classList.remove("held");
  xPending = 0;
  yPending = 0;
  cancelAnimationFrame(motionFrame);
  motionFrame = 0;
  updateHeld();
}

function resetInput(s) {
  clearLocalInput();
  if (session !== s || s.control.readyState !== "open" || s.motion.readyState !== "open") return;
  if (s.epoch === 0xffffffff) {
    closeSession(s, "输入会话已到期，请重新配对。", "error");
    return;
  }
  s.ready = false;
  s.seq = 0;
  s.epoch += 1;
  s.resetAt = performance.now();
  sendControl(s, resetFrame(s.epoch));
}

function addMotion(x, y) {
  if (!active() || !Number.isFinite(x) || !Number.isFinite(y)) return;
  const sensitivity = $("sensitivity").valueAsNumber;
  xPending = Math.max(-maxDelta, Math.min(maxDelta, xPending + x * sensitivity));
  yPending = Math.max(-maxDelta, Math.min(maxDelta, yPending + y * sensitivity));
  if (!motionFrame) motionFrame = requestAnimationFrame(flushMotion);
}

function flushMotion() {
  motionFrame = 0;
  const s = session;
  if (!s?.ready) return;
  const x = Math.trunc(xPending);
  const y = Math.trunc(yPending);
  xPending -= x;
  yPending -= y;
  if ((!x && !y) || s.motion.readyState !== "open" || s.motion.bufferedAmount > 512) return;
  if (s.seq > 0xffffffff) {
    resetInput(s);
    if (session !== s) return;
    return;
  }
  try {
    s.motion.send(motionPacket(s.epoch, s.seq++, x, y));
  } catch {
    closeSession(s, "移动通道已断开，请重新配对。", "error");
  }
}

function closeSession(s, message, state = "idle") {
  if (session !== s) return;
  session = undefined;
  clearTimeout(s.connectTimer);
  clearInterval(s.heartbeat);
  s.abort.abort();
  s.pc.close();
  clearLocalInput();
  if (document.pointerLockElement === look) document.exitPointerLock();
  video.srcObject = null;
  $("video-empty").hidden = false;
  setStatus(state, message);
}

function waitForCandidates(pc, signal) {
  if (pc.iceGatheringState === "complete") return Promise.resolve();
  return new Promise((resolve, reject) => {
    const timer = setTimeout(() => finish(new Error("收集连接地址超时。")), 8000);
    const check = () => {
      if (pc.iceGatheringState === "complete") finish();
    };
    const abort = () => finish(new Error("连接已取消。"));
    function finish(error) {
      clearTimeout(timer);
      pc.removeEventListener("icegatheringstatechange", check);
      signal.removeEventListener("abort", abort);
      if (error) reject(error);
      else resolve();
    }
    pc.addEventListener("icegatheringstatechange", check);
    signal.addEventListener("abort", abort);
    if (signal.aborted) abort();
    else check();
  });
}

async function connect(token) {
  if (session) return;
  if (!window.RTCPeerConnection) {
    setStatus("error", "当前浏览器不支持 WebRTC。");
    return;
  }
  const pc = new RTCPeerConnection({iceServers: []});
  const s = {
    pc, abort: new AbortController(), epoch: 0, seq: 0, ready: false,
    control: pc.createDataChannel(controlLabel, {ordered: true}),
    motion: pc.createDataChannel(motionLabel, {ordered: false, maxRetransmits: 0}),
    pongAt: performance.now(), resetAt: 0,
  };
  session = s;
  setStatus("connecting", "正在与 Windows 主机建立连接…");
  s.connectTimer = setTimeout(() => closeSession(s, "连接超时，请确认两台设备在同一网络。", "error"), 15000);

  pc.addEventListener("track", ({track}) => {
    if (session !== s) return;
    video.srcObject = new MediaStream([track]);
    video.play().catch(() => {});
    track.addEventListener("ended", () => {
      if (session === s) $("video-empty").hidden = false;
    });
  });
  pc.addEventListener("connectionstatechange", () => {
    if (["failed", "disconnected", "closed"].includes(pc.connectionState)) {
      closeSession(s, "与主机的连接已断开。", "error");
    }
  });
  const opened = () => {
    if (session !== s || s.epoch !== 0) return;
    if (s.control.readyState !== "open" || s.motion.readyState !== "open") return;
    resetInput(s);
    s.pongAt = performance.now();
    s.heartbeat = setInterval(() => {
      const now = performance.now();
      if (now - s.pongAt > 6000 || (!s.ready && now - s.resetAt > 5000)) {
        closeSession(s, "主机未响应，请重新配对。", "error");
      } else {
        sendControl(s, "ping");
      }
    }, 1000);
  };
  for (const channel of [s.control, s.motion]) {
    channel.addEventListener("open", opened);
    channel.addEventListener("close", () => closeSession(s, "输入通道已关闭。", "error"));
    channel.addEventListener("error", () => closeSession(s, "输入通道出错，请重新配对。", "error"));
  }
  s.control.addEventListener("message", ({data}) => {
    if (session !== s || typeof data !== "string" || data.length > 128) return;
    if (data === "pong") {
      s.pongAt = performance.now();
      return;
    }
    let response;
    try { response = JSON.parse(data); } catch { return; }
    if (response?.type === "ready" && response.epoch === s.epoch && s.epoch !== 0) {
      s.ready = true;
      clearTimeout(s.connectTimer);
      pairCode.value = "";
      setStatus("connected", hostInfo.dryRun ? "已连接 · 演练模式" : "已连接 · 键鼠可用");
    }
  });

  try {
    pc.addTransceiver("video", {direction: "recvonly"});
    await pc.setLocalDescription(await pc.createOffer());
    await waitForCandidates(pc, s.abort.signal);
    const response = await fetch("/api/offer", {
      method: "POST",
      headers: {"Content-Type": "application/json", Authorization: "Bearer " + token},
      body: JSON.stringify(pc.localDescription),
      cache: "no-store",
      signal: s.abort.signal,
    });
    if (response.status === 401 || response.status === 403) throw new Error("配对被拒绝。请检查主机地址和配对码。");
    if (response.status === 409) throw new Error("主机正被另一个会话控制。");
    if (response.status === 503) throw new Error("主机暂不可用，请查看主机终端。");
    if (!response.ok) throw new Error("主机未能建立会话（" + response.status + "）。");
    await pc.setRemoteDescription(await response.json());
  } catch (error) {
    closeSession(s, error.message || "连接失败。", "error");
  }
}

for (const row of keyboardRows) {
  const group = document.createElement("div");
  group.className = "keyboard-row";
  for (const code of row) {
    const button = document.createElement("button");
    button.type = "button";
    button.className = "key";
    button.dataset.key = code;
    button.textContent = keyNames[code] ?? code.replace(/^(Key|Digit)/, "").replace(/^Numpad/, "小键 ");
    if (/^(Shift|Control|Alt|Meta)(Left|Right)$/.test(code)) {
      button.classList.add("modifier");
      button.dataset.sticky = "true";
      button.setAttribute("aria-pressed", "false");
    }
    if (code === "Space" || code === "Backspace") button.classList.add("wide");
    group.append(button);
  }
  $("keyboard-keys").append(group);
}
shortcutKeys.forEach(([label, ...codes]) => {
  const button = document.createElement("button");
  button.type = "button";
  button.textContent = label;
  button.addEventListener("click", () => tap(codes));
  $("shortcuts").append(button);
});

$("pair-form").addEventListener("submit", (event) => {
  event.preventDefault();
  const token = pairCode.value.trim();
  if (!/^[A-Za-z0-9_-]{32}$/.test(token)) {
    setStatus("error", "请粘贴主机窗口显示的 32 位配对码。");
    return;
  }
  connect(token).catch(() => setStatus("error", "无法初始化 WebRTC 连接。"));
});
$("disconnect").addEventListener("click", () => {
  const s = session;
  if (!s) return;
  sendControl(s, "bye");
  closeSession(s, "已断开。");
});
video.addEventListener("playing", () => {
  if (video.srcObject) $("video-empty").hidden = true;
});
keyToggle.addEventListener("click", () => {
  keyPanel.hidden = !keyPanel.hidden;
  keyToggle.setAttribute("aria-expanded", String(!keyPanel.hidden));
  if (!keyPanel.hidden) keyPanel.scrollIntoView({block: "nearest"});
});
$("sensitivity").addEventListener("input", (event) => {
  $("sensitivity-value").textContent = event.target.valueAsNumber.toFixed(2) + "×";
});

document.addEventListener("pointerdown", (event) => {
  const button = event.target.closest?.("[data-key], [data-button]");
  if (!active() || !button || button.dataset.sticky || event.button !== 0) return;
  event.preventDefault();
  const identity = identityFor(button);
  button.setPointerCapture(event.pointerId);
  contactButtons.set(event.pointerId, identity);
  hold(identity, event.pointerId);
});
function finishPointer(event) {
  if (event.pointerId === lookContact?.id) {
    lookContact = undefined;
    look.classList.remove("held");
  }
  const identity = contactButtons.get(event.pointerId);
  if (identity) {
    contactButtons.delete(event.pointerId);
    release(identity, event.pointerId);
  }
}
for (const name of ["pointerup", "pointercancel", "lostpointercapture"]) {
  document.addEventListener(name, finishPointer);
}
document.addEventListener("click", (event) => {
  const button = event.target.closest?.("[data-key], [data-button]");
  if (!active() || !button) return;
  const identity = identityFor(button);
  if (button.dataset.sticky) {
    if (owners.get(identity)?.has(button)) release(identity, button);
    else hold(identity, button);
  } else if (event.detail === 0) {
    hold(identity, button);
    release(identity, button);
  }
});

look.addEventListener("pointerdown", (event) => {
  if (!active() || locked || lookContact || event.button !== 0) return;
  event.preventDefault();
  look.setPointerCapture(event.pointerId);
  lookContact = {id: event.pointerId, x: event.clientX, y: event.clientY};
  look.classList.add("held");
});
look.addEventListener("pointermove", (event) => {
  if (event.pointerId !== lookContact?.id) return;
  addMotion(event.clientX - lookContact.x, event.clientY - lookContact.y);
  lookContact.x = event.clientX;
  lookContact.y = event.clientY;
});

$("pointer-lock").addEventListener("click", async () => {
  if (!active()) return;
  if (locked) {
    document.exitPointerLock();
    return;
  }
  if (!look.requestPointerLock) {
    $("look-indicator").textContent = "浏览器不支持锁定，可拖动此区域";
    return;
  }
  try {
    await look.requestPointerLock({unadjustedMovement: true});
  } catch {
    if (!active()) return;
    try { await look.requestPointerLock(); } catch {
      $("look-indicator").textContent = "锁定失败，可拖动此区域";
    }
  }
});
document.addEventListener("pointerlockerror", () => {
  if (!locked) $("look-indicator").textContent = "锁定失败，可拖动此区域";
});
document.addEventListener("pointerlockchange", () => {
  const wasLocked = locked;
  locked = document.pointerLockElement === look;
  look.dataset.locked = String(locked);
  $("pointer-lock").setAttribute("aria-pressed", String(locked));
  $("look-indicator").textContent = locked ? "已锁定 · 按 Esc 退出" : "左手按住移动键，右手滑动视角。";
  if (wasLocked && !locked && session) resetInput(session);
});
document.addEventListener("mousemove", (event) => {
  if (locked) addMotion(event.movementX, event.movementY);
});
document.addEventListener("mousedown", (event) => {
  if (!active() || !locked || event.button < 0 || event.button > 4) return;
  event.preventDefault();
  hold("b:" + event.button, "physical-mouse");
});
document.addEventListener("mouseup", (event) => {
  release("b:" + event.button, "physical-mouse");
});
look.addEventListener("contextmenu", (event) => event.preventDefault());
look.addEventListener("wheel", (event) => {
  if (!active()) return;
  event.preventDefault();
  const mode = event.deltaMode;
  const scale = mode === 1 ? 40 : mode === 2 ? 120 : 1;
  const delta = (value) => Math.max(-maxDelta, Math.min(maxDelta, Math.round(value * scale)));
  const bytes = frame(5, 10);
  const data = new DataView(bytes.buffer);
  data.setInt32(2, delta(event.deltaX), true);
  data.setInt32(6, delta(-event.deltaY), true);
  sendControl(session, bytes);
}, {passive: false});

document.addEventListener("keydown", (event) => {
  if (!active() || !keyBytes.has(event.code)) return;
  if (locked && event.code === "Escape") return;
  if (!locked && event.target.closest?.("input, textarea, select, button, [contenteditable]")) return;
  event.preventDefault();
  if (!event.repeat) hold("k:" + event.code, "physical-keyboard");
});
document.addEventListener("keyup", (event) => {
  if (owners.get("k:" + event.code)?.has("physical-keyboard")) {
    event.preventDefault();
    release("k:" + event.code, "physical-keyboard");
  }
});
window.addEventListener("blur", () => {
  if (session?.epoch) resetInput(session);
});
document.addEventListener("visibilitychange", () => {
  if (document.hidden && session?.epoch) resetInput(session);
});
window.addEventListener("pagehide", () => {
  if (session) closeSession(session, "已离开控制页面。");
});
setStatus("idle", "等待配对");
fetch("/api/info", {cache: "no-store"})
  .then((response) => response.ok ? response.json() : {})
  .then((info) => {
    hostInfo = info;
    if (info.video === false) $("video-empty").querySelector("p").textContent = "主机已关闭视频，键鼠仍可用";
  })
  .catch(() => {});
