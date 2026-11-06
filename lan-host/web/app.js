"use strict";

const $ = (id) => document.getElementById(id);
const look = $("look-zone");
const video = $("video");
const screenInput = $("screen-input");
const marker = $("screen-contact");
const videoEmpty = $("video-empty");
const videoStatus = $("video-status");
const videoPlay = $("video-play");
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
let reconnectTimer;
let lookContact;
let screenContact;
let screenMode = "touch";
let locked = false;
let xPending = 0;
let yPending = 0;
let positionPending;
let motionFrame = 0;
let hostInfo = {};

function setStatus(state, message) {
  document.body.dataset.state = state;
  $("status").textContent = message;
  $("connect").disabled = state === "connecting" || state === "connected";
  $("disconnect").disabled = state !== "connecting" && state !== "connected";
  pairCode.disabled = $("connect").disabled;
  $("pointer-lock").disabled = !active();
  updateScreen();
}

function videoAvailable() {
  return Boolean(video.srcObject && !video.paused && video.videoWidth && video.readyState >= 2);
}

function updateScreen() {
  const enabled = active() && videoAvailable();
  screenInput.dataset.enabled = String(enabled);
  screenInput.dataset.mode = screenMode;
  for (const mode of ["touch", "look"]) {
    const button = $("screen-" + mode);
    button.disabled = !enabled;
    button.setAttribute("aria-pressed", String(mode === screenMode));
  }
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

function positionPacket(s, seq, point, button, down) {
  const bytes = button === undefined ? frame(6, 14) : frame(7, 16);
  const data = new DataView(bytes.buffer);
  data.setUint32(2, s.epoch, true);
  data.setUint32(6, seq, true);
  data.setUint16(10, point.x, true);
  data.setUint16(12, point.y, true);
  if (button !== undefined) {
    bytes[14] = button;
    bytes[15] = Number(down);
  }
  return bytes;
}

function takeSequence(s) {
  if (s.seq > 0xffffffff) {
    resetInput(s);
    return;
  }
  return s.seq++;
}

function sendControl(s, message) {
  if (session !== s || s.control.readyState !== "open") return false;
  try {
    if (s.control.bufferedAmount > 32768) throw new Error("控制通道积压");
    s.control.send(message);
    return true;
  } catch {
    loseConnection(s, "控制通道已中断。");
    return false;
  }
}

function active() {
  return session?.ready === true && !session.transportInterrupted;
}

function sendTransition(identity, down, point) {
  if (!active()) return false;
  const id = identity.slice(2);
  if (identity.startsWith("k:")) {
    const key = keyBytes.get(id);
    const bytes = frame(2, 3 + key.length);
    bytes[2] = Number(down);
    bytes.set(key, 3);
    return sendControl(session, bytes);
  }
  if (point) {
    const s = session;
    const seq = takeSequence(s);
    if (seq === undefined) return false;
    // A delayed hover or drag must not move the cursor before this click.
    positionPending = undefined;
    xPending = 0;
    yPending = 0;
    return sendControl(s, positionPacket(s, seq, point, Number(id), down));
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

function hold(identity, source, point) {
  if (!active()) return false;
  let current = owners.get(identity);
  if (!current) {
    if (!sendTransition(identity, true, point)) return false;
    current = new Set();
    owners.set(identity, current);
  } else if (point) {
    queuePosition(point);
  }
  current.add(source);
  updateHeld();
  return true;
}

function release(identity, source, point) {
  const current = owners.get(identity);
  if (!current?.delete(source)) return;
  if (current.size === 0) {
    owners.delete(identity);
    sendTransition(identity, false, point);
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
  screenContact = undefined;
  look.classList.remove("held");
  screenInput.classList.remove("held");
  marker.hidden = true;
  xPending = 0;
  yPending = 0;
  positionPending = undefined;
  cancelAnimationFrame(motionFrame);
  motionFrame = 0;
  updateHeld();
}

function resetInput(s) {
  if (session !== s || s.control.readyState !== "open" || s.motion.readyState !== "open") return;
  if (s.epoch !== 0 && !s.ready) return;
  clearLocalInput();
  if (s.epoch === 0xffffffff) {
    closeSession(s, "输入会话已到期，请重新配对。", "error");
    return;
  }
  s.ready = false;
  s.seq = 0;
  s.epoch += 1;
  s.resetAt = performance.now();
  s.resetSentAt = s.resetAt;
  if (s.everReady) setStatus("connected", "正在恢复控制…");
  sendControl(s, resetFrame(s.epoch));
}

function addMotion(x, y) {
  if (!active() || !Number.isFinite(x) || !Number.isFinite(y)) return;
  positionPending = undefined;
  const sensitivity = $("sensitivity").valueAsNumber;
  xPending = Math.max(-maxDelta, Math.min(maxDelta, xPending + x * sensitivity));
  yPending = Math.max(-maxDelta, Math.min(maxDelta, yPending + y * sensitivity));
  if (!motionFrame) motionFrame = requestAnimationFrame(flushMotion);
}

function queuePosition(point) {
  positionPending = point;
  xPending = 0;
  yPending = 0;
  if (!motionFrame) motionFrame = requestAnimationFrame(flushMotion);
}

function flushMotion() {
  motionFrame = 0;
  const s = session;
  if (!active()) return;
  const point = positionPending;
  positionPending = undefined;
  const x = Math.trunc(xPending);
  const y = Math.trunc(yPending);
  xPending -= x;
  yPending -= y;
  if ((!point && !x && !y) || s.motion.readyState !== "open" || s.motion.bufferedAmount > 512) return;
  const seq = takeSequence(s);
  if (seq === undefined) return;
  try {
    s.motion.send(point ? positionPacket(s, seq, point) : motionPacket(s.epoch, seq, x, y));
  } catch {
    loseConnection(s, "移动通道已中断。");
  }
}

function closeSession(s, message, state = "idle") {
  if (session !== s) return;
  session = undefined;
  clearTimeout(s.connectTimer);
  clearTimeout(s.videoTimer);
  clearInterval(s.heartbeat);
  s.abort.abort();
  s.pc.close();
  clearLocalInput();
  if ([look, screenInput].includes(document.pointerLockElement)) document.exitPointerLock();
  video.srcObject = null;
  showVideoPlaceholder(hostInfo.video === false ? "主机已关闭视频，键鼠仍可用" : "等待主机画面");
  setStatus(state, message);
}

function loseConnection(s, message, retryable = true) {
  if (session !== s) return;
  const retry = retryable && (s.everReady || s.attempt > 0) && s.attempt < 3 && !document.hidden;
  closeSession(s, message, "error");
  if (!retry) return;
  const attempt = s.attempt + 1;
  setStatus("connecting", "连接中断 · 正在重连 " + attempt + "/3");
  reconnectTimer = setTimeout(() => {
    reconnectTimer = undefined;
    connect(s.token, attempt).catch(() => setStatus("error", "无法重新建立连接。"));
  }, attempt * 1500);
}

function showVideoPlaceholder(message, canPlay = false) {
  videoStatus.textContent = message;
  videoPlay.hidden = !canPlay;
  videoEmpty.hidden = false;
}

function playVideo(s) {
  if (session !== s || !video.srcObject) return;
  video.play().catch(() => {
    if (session === s) showVideoPlaceholder("浏览器暂停了自动播放", true);
  });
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

async function connect(token, attempt = 0) {
  if (session) return;
  if (!window.RTCPeerConnection) {
    setStatus("error", "当前浏览器不支持 WebRTC。");
    return;
  }
  const pc = new RTCPeerConnection({iceServers: []});
  const s = {
    pc, token, attempt, abort: new AbortController(), epoch: 0, seq: 0,
    ready: false, everReady: false, transportInterrupted: false,
    control: pc.createDataChannel(controlLabel, {ordered: true}),
    motion: pc.createDataChannel(motionLabel, {ordered: false, maxRetransmits: 0}),
    pongAt: performance.now(), tickAt: 0, resetAt: 0, resetSentAt: 0,
  };
  session = s;
  setStatus("connecting", attempt ? "正在重连 " + attempt + "/3" : "正在与 Windows 主机建立连接…");
  s.connectTimer = setTimeout(() => loseConnection(s, "连接超时，请确认两台设备在同一网络。"), 15000);

  pc.addEventListener("track", ({track}) => {
    if (session !== s) return;
    video.srcObject = new MediaStream([track]);
    showVideoPlaceholder("正在接收主机画面…", true);
    playVideo(s);
    track.addEventListener("ended", () => {
      if (session !== s) return;
      if (screenContact || lookContact?.surface === screenInput || document.pointerLockElement === screenInput) resetInput(s);
      video.srcObject = null;
      showVideoPlaceholder("主机画面已结束");
      updateScreen();
    });
  });
  pc.addEventListener("connectionstatechange", () => {
    if (session !== s) return;
    if (["failed", "closed"].includes(pc.connectionState)) {
      loseConnection(s, "与主机的连接已断开。");
    } else if (pc.connectionState === "disconnected" && s.everReady) {
      s.transportInterrupted = true;
      resetInput(s);
      if (session === s) setStatus("connected", "网络波动 · 等待恢复控制");
    } else if (pc.connectionState === "connected" && s.transportInterrupted) {
      s.transportInterrupted = false;
      if (s.ready) readyStatus(s);
      else sendControl(s, resetFrame(s.epoch));
    }
  });
  const opened = () => {
    if (session !== s || s.epoch !== 0) return;
    if (s.control.readyState !== "open" || s.motion.readyState !== "open") return;
    resetInput(s);
    if (session !== s) return;
    s.pongAt = s.tickAt = performance.now();
    s.heartbeat = setInterval(() => heartbeat(s), 1000);
    sendControl(s, "ping");
  };
  for (const channel of [s.control, s.motion]) {
    channel.addEventListener("open", opened);
    channel.addEventListener("close", () => loseConnection(s, "输入通道已关闭。"));
    channel.addEventListener("error", () => loseConnection(s, "输入通道出错，请重新配对。"));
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
      if (s.ready) return;
      s.ready = true;
      s.everReady = true;
      s.attempt = 0;
      clearTimeout(s.connectTimer);
      pairCode.value = "";
      readyStatus(s);
      if (hostInfo.video !== false && !videoAvailable()) {
        clearTimeout(s.videoTimer);
        s.videoTimer = setTimeout(() => {
          if (session === s && !videoAvailable()) {
            showVideoPlaceholder("还未收到画面，可在主机终端检查采集状态", Boolean(video.srcObject));
          }
        }, 6000);
      }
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
    s.offerStatus = response.status;
    if (response.status === 401 || response.status === 403) throw new Error("配对被拒绝。请检查主机地址和配对码。");
    if (response.status === 409) throw new Error("主机正被另一个会话控制。");
    if (response.status === 503) throw new Error("主机暂不可用，请查看主机终端。");
    if (!response.ok) throw new Error("主机未能建立会话（" + response.status + "）。");
    await pc.setRemoteDescription(await response.json());
  } catch (error) {
    loseConnection(s, error.message || "连接失败。", ![401, 403, 503].includes(s.offerStatus));
  }
}

function heartbeat(s) {
  if (session !== s) return;
  const now = performance.now();
  const timerResumed = now - s.tickAt > 3000;
  s.tickAt = now;
  if (timerResumed) {
    // A suspended or stalled browser deserves a fresh round trip.
    s.pongAt = now;
    if (!s.ready) s.resetAt = now;
  }
  if (now - s.pongAt > 9000 || (!s.ready && now - s.resetAt > 8000)) {
    loseConnection(s, "主机未响应，请重新配对。");
    return;
  }
  if (!sendControl(s, "ping")) return;
  if (!s.ready && now - s.resetSentAt > 1500) {
    s.resetSentAt = now;
    sendControl(s, resetFrame(s.epoch));
  }
}

function readyStatus(s) {
  if (s.transportInterrupted) setStatus("connected", "网络波动 · 等待恢复控制");
  else setStatus("connected", hostInfo.dryRun ? "已连接 · 演练模式" : "已连接 · 键鼠可用");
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
  if (!s) {
    clearTimeout(reconnectTimer);
    reconnectTimer = undefined;
    setStatus("idle", "已断开。");
    return;
  }
  try {
    if (s.control.readyState === "open") s.control.send("bye");
  } catch {
    // Closing the peer also tells the host to release held input.
  }
  closeSession(s, "已断开。");
});
video.addEventListener("playing", () => {
  if (!video.srcObject) return;
  clearTimeout(session?.videoTimer);
  videoEmpty.hidden = true;
  updateScreen();
});
video.addEventListener("pause", () => {
  if (!session || !video.srcObject) return;
  if (screenContact || lookContact?.surface === screenInput) resetInput(session);
  showVideoPlaceholder("画面已暂停", true);
  updateScreen();
});
video.addEventListener("error", () => {
  if (!session || !video.srcObject) return;
  if (screenContact || lookContact?.surface === screenInput) resetInput(session);
  showVideoPlaceholder("浏览器无法播放主机画面，可尝试重新播放", true);
  updateScreen();
});
videoPlay.addEventListener("click", () => playVideo(session));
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
  if (!active() || !button || button.dataset.sticky || (event.button !== 0 && event.pointerType !== "touch")) return;
  event.preventDefault();
  const identity = identityFor(button);
  capturePointer(button, event.pointerId);
  contactButtons.set(event.pointerId, identity);
  hold(identity, event.pointerId);
});
function finishPointer(event) {
  if (event.pointerId === lookContact?.id) {
    lookContact.surface.classList.remove("held");
    lookContact = undefined;
  }
  if (event.pointerId === screenContact?.id) {
    const contact = screenContact;
    screenContact = undefined;
    screenInput.classList.remove("held");
    marker.hidden = true;
    const point = event.type === "pointerup" ? screenPoint(event, true) ?? contact.point : contact.point;
    release(contact.identity, contact.id, point);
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

function capturePointer(surface, id) {
  // Some embedded browsers reject capture for an otherwise valid touch.
  // Document-level release handling still applies in that case.
  try { surface.setPointerCapture(id); } catch {}
}

function startLook(event, surface) {
  if (!active() || locked || lookContact || screenContact ||
      (event.button !== 0 && event.pointerType !== "touch")) return;
  event.preventDefault();
  capturePointer(surface, event.pointerId);
  positionPending = undefined;
  lookContact = {id: event.pointerId, x: event.clientX, y: event.clientY, surface};
  surface.classList.add("held");
}

look.addEventListener("pointerdown", (event) => startLook(event, look));
document.addEventListener("pointermove", (event) => {
  if (event.pointerId !== lookContact?.id) return;
  addMotion(event.clientX - lookContact.x, event.clientY - lookContact.y);
  lookContact.x = event.clientX;
  lookContact.y = event.clientY;
});

function screenPoint(event, clamp = false) {
  if (!videoAvailable()) return null;
  const bounds = video.getBoundingClientRect();
  const scale = Math.min(bounds.width / video.videoWidth, bounds.height / video.videoHeight);
  if (scale <= 0) return null;
  const width = video.videoWidth * scale;
  const height = video.videoHeight * scale;
  const left = bounds.left + (bounds.width - width) / 2;
  const top = bounds.top + (bounds.height - height) / 2;
  const x = (event.clientX - left) / width;
  const y = (event.clientY - top) / height;
  if (!clamp && (x < 0 || x > 1 || y < 0 || y > 1)) return null;
  const fraction = (n) => Math.max(0, Math.min(1, n));
  return {
    x: Math.round(fraction(x) * 65535), y: Math.round(fraction(y) * 65535),
    localX: left - bounds.left + fraction(x) * width,
    localY: top - bounds.top + fraction(y) * height,
  };
}

function showContact(point) {
  marker.style.left = point.localX + "px";
  marker.style.top = point.localY + "px";
  marker.hidden = false;
}

screenInput.addEventListener("pointerdown", (event) => {
  if (!active() || locked || screenContact || lookContact) return;
  const point = screenPoint(event);
  if (!point) return;
  if (screenMode === "look") {
    startLook(event, screenInput);
    return;
  }
  const button = event.pointerType === "touch" ? 0 : event.button;
  if (button < 0 || button > 4) return;
  event.preventDefault();
  const identity = "b:" + button;
  if (!hold(identity, event.pointerId, point)) return;
  capturePointer(screenInput, event.pointerId);
  screenContact = {id: event.pointerId, identity, point};
  screenInput.classList.add("held");
  showContact(point);
});
document.addEventListener("pointermove", (event) => {
  if (!active() || locked || screenMode !== "touch" || event.pointerId !== screenContact?.id) return;
  const point = screenPoint(event, true);
  if (!point) return;
  screenContact.point = point;
  showContact(point);
  queuePosition(point);
});
screenInput.addEventListener("pointermove", (event) => {
  if (!active() || locked || screenMode !== "touch" || screenContact || lookContact || event.pointerType !== "mouse") return;
  const point = screenPoint(event);
  if (point) queuePosition(point);
});

for (const mode of ["touch", "look"]) {
  $("screen-" + mode).addEventListener("click", () => {
    if (!active() || mode === screenMode) return;
    screenMode = mode;
    if (locked) document.exitPointerLock();
    resetInput(session);
    updateScreen();
  });
}

$("pointer-lock").addEventListener("click", async () => {
  if (!active()) return;
  if (locked) {
    document.exitPointerLock();
    return;
  }
  const target = videoAvailable() ? screenInput : look;
  if (!target.requestPointerLock) {
    $("look-indicator").textContent = "浏览器不支持锁定，可拖动此区域";
    return;
  }
  if (target === screenInput && screenMode !== "look") {
    screenMode = "look";
    resetInput(session);
    updateScreen();
  }
  try {
    await target.requestPointerLock({unadjustedMovement: true});
  } catch {
    if (!session) return;
    try { await target.requestPointerLock(); } catch {
      $("look-indicator").textContent = "锁定失败，可拖动此区域";
    }
  }
});
document.addEventListener("pointerlockerror", () => {
  if (!locked) $("look-indicator").textContent = "锁定失败，可拖动此区域";
});
document.addEventListener("pointerlockchange", () => {
  const wasLocked = locked;
  locked = [look, screenInput].includes(document.pointerLockElement);
  if (locked && !session) {
    document.exitPointerLock();
    return;
  }
  look.dataset.locked = String(document.pointerLockElement === look);
  screenInput.dataset.locked = String(document.pointerLockElement === screenInput);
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
function scrollMouse(event) {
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
}
for (const surface of [look, screenInput]) {
  surface.addEventListener("contextmenu", (event) => event.preventDefault());
  surface.addEventListener("wheel", scrollMouse, {passive: false});
}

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
  if (session?.ready && (owners.size || lookContact || screenContact || locked)) resetInput(session);
});
document.addEventListener("visibilitychange", () => {
  const s = session;
  if (!s?.epoch) return;
  if (document.hidden) resetInput(s);
  else heartbeat(s);
});
window.addEventListener("pagehide", () => {
  clearTimeout(reconnectTimer);
  if (session) closeSession(session, "已离开控制页面。");
});
setStatus("idle", "等待配对");
fetch("/api/info", {cache: "no-store"})
  .then((response) => response.ok ? response.json() : {})
  .then((info) => {
    hostInfo = info;
    $("video-mode-status").textContent = info.video === false ? "无画面" :
      info.testPattern ? "彩色测试图" : info.video ? "实时桌面" : "等待画面";
    if (info.video === false) showVideoPlaceholder("主机已关闭视频，键鼠仍可用");
    if (session?.ready) readyStatus(session);
  })
  .catch(() => {});
