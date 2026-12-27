"use strict";

const $ = (id) => document.getElementById(id);
const look = $("look-zone");
const video = $("video");
const remoteAudio = $("remote-audio");
const screenInput = $("screen-input");
const marker = $("screen-contact");
const videoEmpty = $("video-empty");
const videoStatus = $("video-status");
const videoPlay = $("video-play");
const inputPausedNote = $("input-paused-note");
const pairCode = $("pair-code");
const textForm = $("text-entry");
const textDraft = $("text-draft");
const textStatus = $("text-status");
const imeBar = $("ime-bar");
const imeInput = $("ime-input");
const imeStatus = $("ime-status");
const imeToggles = [$("ime-toggle"), $("keyboard-ime-toggle"), $("fullscreen-ime-toggle")];
const modifierLatchToggle = $("modifier-latch-toggle");
const keyboardNote = $("keyboard-note");
const mobileKeysContainer = $("mobile-keys");
const controlLabel = "input-control-v1";
const motionLabel = "input-motion-v1";
const maxDelta = 32767;
const linkedApp = location.origin === "https://controller.invalid";
const desktopStatus = {
  protected: uiText("Windows 安全桌面 · 控制暂停"),
  elevated: uiText("键鼠已暂停 · 当前窗口需要管理员权限"),
  blocked: uiText("Windows 暂停接收远程键鼠"),
};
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
  Escape: "Esc", Backquote: "`", Minus: "-", Equal: "=", Backspace: uiText("退格"), Tab: "Tab",
  BracketLeft: "[", BracketRight: "]", Backslash: "\\", CapsLock: "Caps", Semicolon: ";",
  Quote: "'", Enter: "Enter", ShiftLeft: "L Shift", ShiftRight: "R Shift", Comma: ",",
  Period: ".", Slash: "/", ControlLeft: "L Ctrl", ControlRight: "R Ctrl",
  MetaLeft: "L Win", MetaRight: "R Win", AltLeft: "L Alt", AltRight: "R Alt",
  Space: uiText("空格"), ContextMenu: uiText("菜单"), PrintScreen: "PrtSc", ScrollLock: "ScrLk",
  Insert: "Ins", Delete: "Del", PageUp: "PgUp", PageDown: "PgDn",
  ArrowUp: "↑", ArrowLeft: "←", ArrowDown: "↓", ArrowRight: "→",
  NumLock: "Num", NumpadDivide: uiText("小键 /"), NumpadMultiply: uiText("小键 *"), NumpadSubtract: uiText("小键 -"),
  NumpadAdd: uiText("小键 +"), NumpadDecimal: uiText("小键 ."), NumpadEnter: uiText("小键 ↵"),
  NumpadEqual: uiText("小键 ="), NumpadComma: uiText("小键 ,"), IntlBackslash: "ISO \\",
  IntlRo: "JIS ろ", IntlYen: "JIS ¥",
};
const encoder = new TextEncoder();
const keyBytes = new Map(keyboardRows.flat().map((code) => [code, encoder.encode(code)]));
const owners = new Map();
let lastDesktopTap;
const contactButtons = new Map();
const pendingKeyboardTouches = new Map();
const surfaceTouches = new Map();
const wheelCodes = ["KeyW", "KeyA", "KeyS", "KeyD"];
const modifierLatch = RemoteInputGuard.createModifierLatchState();
const modifierLatchOwner = Symbol("modifier-latch");
const modifierShortNames = {
  ControlLeft: "Ctrl", ControlRight: "R Ctrl",
  ShiftLeft: "Shift", ShiftRight: "R Shift",
  AltLeft: "Alt", AltRight: "R Alt",
  MetaLeft: "Win", MetaRight: "R Win",
};
let session;
let reconnectTimer;
let reconnectOnReturn = false;
let lookContact;
let screenContact;
let wheelContact;
let scrollHold;
let twoFingerScroll;
let screenMode = "touch";
let locked = false;
let lockedAt = 0;
let xPending = 0;
let yPending = 0;
let positionPending;
let motionFrame = 0;
let wheelX = 0;
let wheelY = 0;
let wheelFrame = 0;
let hostInfo = {};
let composingText = false;
let imeComposing = false;
let mobileLayer = "abc";

function setStatus(state, message) {
  if (state !== "error") $("failure-check").hidden = true;
  document.body.dataset.state = state;
  $("status").textContent = message;
  $("connect").disabled = state === "connecting" || state === "connected";
  $("disconnect").disabled = state !== "connecting" && state !== "connected";
  pairCode.disabled = linkedApp || $("connect").disabled;
  $("pointer-lock").disabled = !active();
  $("text-toggle").disabled = !active();
  $("text-send").disabled = !active();
  for (const toggle of imeToggles) {
    if (toggle) toggle.disabled = !active();
  }
  if (modifierLatchToggle) modifierLatchToggle.disabled = !active() && !modifierLatch.enabled;
  const desktop = session?.desktopState;
  const protectedDesktop = desktop === "protected";
  textDraft.disabled = protectedDesktop;
  if (imeInput) imeInput.disabled = protectedDesktop || !active();
  $("keyboard-toggle").disabled = protectedDesktop;
  $("fullscreen-keyboard-toggle").disabled = protectedDesktop;
  const notice = desktop === "elevated" ? uiText("当前窗口以管理员权限运行，普通主机无法控制。请在电脑停止主机，再点「以管理员身份重开」并重新配对。") :
    desktop === "blocked" ? uiText("Windows 暂停接收键鼠。可在电脑上切换窗口后重试。") : "";
  inputPausedNote.textContent = notice;
  inputPausedNote.hidden = !notice;
  updateSessionTools();
  updateScreen();
}

function videoAvailable() {
  return Boolean(session?.videoTrack && video.srcObject && !video.paused && video.videoWidth && video.readyState >= 2);
}

function updateScreen() {
  const hasPicture = Boolean(session?.videoTrack && video.srcObject && video.videoWidth && !session.videoUnavailable);
  const directAim = screenMode === "look" && hasPicture;
  const frameReady = videoAvailable() && !session?.awaitingDesktopFrame;
  const enabled = active() && hasPicture &&
    (frameReady || (directAim && session.awaitingDesktopFrame));
  screenInput.dataset.enabled = String(enabled);
  screenInput.dataset.mode = screenMode;
  $("console").dataset.directAim = String(directAim);
  for (const mode of ["touch", "look"]) {
    const button = $("screen-" + mode);
    button.disabled = !active() || !hasPicture;
    button.setAttribute("aria-pressed", String(mode === screenMode));
  }
  updateLookHint();
}

function updateLookHint() {
  $("look-indicator").textContent = locked ? uiText("鼠标已锁定 · 按 Esc 退出") :
    screenMode === "look" && $("console").dataset.directAim === "true" ?
      uiText("视角已锁定 · 直接滑动画面转镜头") : uiText("左手按住移动键，右手滑动视角。");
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
    if (s.control.bufferedAmount > 32768) throw new Error(uiText("控制通道积压"));
    s.control.send(message);
    return true;
  } catch {
    loseConnection(s, uiText("控制通道已中断。"));
    return false;
  }
}

function active() {
  return session?.ready === true && session.desktopState === "available" && !session.transportInterrupted &&
    $("console").dataset.layoutEditing !== "true";
}

function keyPacket(code, down) {
  const key = keyBytes.get(code);
  const bytes = frame(2, 3 + key.length);
  bytes[2] = Number(down);
  bytes.set(key, 3);
  return bytes;
}

function sendTransition(identity, down, point) {
  if (!active()) return false;
  const id = identity.slice(2);
  if (identity.startsWith("k:")) return sendControl(session, keyPacket(id, down));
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
    const pressed = Boolean(inputs?.size > 0);
    button.classList.toggle("held", pressed);
    if (button.dataset.modifierKey) {
      const latched = modifierLatch.latched.has(button.dataset.key);
      button.classList.toggle("latched", latched);
      button.setAttribute("aria-pressed", String(pressed));
    }
  }
}

function syncModifierLatchUI() {
  if (!modifierLatchToggle) return;
  modifierLatchToggle.setAttribute("aria-pressed", String(modifierLatch.enabled));
  modifierLatchToggle.classList.toggle("active", modifierLatch.enabled);
  if (keyboardNote) {
    if (modifierLatch.enabled) {
      const names = Array.from(modifierLatch.latched).map((code) => modifierShortNames[code] || code);
      keyboardNote.textContent = names.length ?
        uiText("已开启选中修饰（已锁定：") + names.join(" + ") + uiText("）：点按按键发送组合键，再点「选中修饰」全部释放。") :
        uiText("已开启选中修饰：点按 Ctrl / Shift / Alt / Win 锁定按下，再点「选中修饰」全部释放。");
    } else {
      keyboardNote.textContent = uiText("点按「选中修饰」可锁定组合修饰键；长按字母键可输入上方符号。");
    }
  }
}

function setModifierLatchMode(enabled) {
  const result = RemoteInputGuard.setModifierLatchEnabled(modifierLatch, enabled);
  for (const code of result.released) {
    release("k:" + code, modifierLatchOwner);
  }
  syncModifierLatchUI();
  updateHeld();
}

function toggleModifierLatchKey(code) {
  if (!active() || !modifierLatch.enabled || !code) return;
  const result = RemoteInputGuard.toggleLatchedModifier(modifierLatch, code);
  if (result.action === "hold") {
    if (!hold("k:" + code, modifierLatchOwner)) {
      modifierLatch.latched.delete(code);
    }
  } else if (result.action === "release") {
    release("k:" + code, modifierLatchOwner);
  }
  syncModifierLatchUI();
  updateHeld();
}

function stopScrollHold(pointerId) {
  if (!scrollHold) return;
  if (pointerId !== undefined && scrollHold.pointerId !== pointerId) return;
  clearTimeout(scrollHold.delayTimer);
  clearInterval(scrollHold.intervalTimer);
  scrollHold.button?.classList.remove("held");
  scrollHold = undefined;
}

function startScrollHold(button, pointerId, pointerType) {
  const delta = RemoteInputGuard.scrollButtonDelta(button.dataset.scroll);
  if (!delta || !active()) return false;
  stopScrollHold();
  queueWheel(0, delta);
  capturePointer(button, pointerId);
  button.classList.add("held");
  const current = {
    pointerId,
    button,
    pointerType,
    delta,
    delayTimer: 0,
    intervalTimer: 0,
  };
  current.delayTimer = setTimeout(() => {
    if (scrollHold !== current) return;
    if (!active() || !button.isConnected || button.closest("[hidden]")) {
      stopScrollHold();
      return;
    }
    queueWheel(0, delta);
    current.intervalTimer = setInterval(() => {
      if (scrollHold !== current || !active() || !button.isConnected || button.closest("[hidden]")) {
        stopScrollHold();
        return;
      }
      queueWheel(0, delta);
    }, RemoteInputGuard.SCROLL_REPEAT_INTERVAL_MS);
  }, RemoteInputGuard.SCROLL_REPEAT_DELAY_MS);
  scrollHold = current;
  return true;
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

function resetWheelVisual(element) {
  if (!element) return;
  element.classList.remove("held");
  const knob = element.querySelector(".move-wheel-knob");
  if (knob) knob.style.transform = "";
  for (const dir of element.querySelectorAll(".wheel-dir")) dir.classList.remove("active");
}

function clearPendingKeyboardTouches() {
  for (const pending of pendingKeyboardTouches.values()) clearTimeout(pending.timer);
  pendingKeyboardTouches.clear();
}

function clearLocalInput() {
  window.astraGyro?.reset();
  const latched = RemoteInputGuard.resetModifierLatch(modifierLatch);
  for (const code of latched.released) {
    release("k:" + code, modifierLatchOwner);
  }
  syncModifierLatchUI();
  stopScrollHold();
  owners.clear();
  lastDesktopTap = undefined;
  contactButtons.clear();
  clearPendingKeyboardTouches();
  surfaceTouches.clear();
  twoFingerScroll = undefined;
  lookContact = undefined;
  screenContact = undefined;
  if (wheelContact) {
    resetWheelVisual(wheelContact.element);
    wheelContact = undefined;
  }
  look.classList.remove("held");
  screenInput.classList.remove("held");
  marker.hidden = true;
  xPending = 0;
  yPending = 0;
  positionPending = undefined;
  cancelAnimationFrame(motionFrame);
  motionFrame = 0;
  wheelX = 0;
  wheelY = 0;
  cancelAnimationFrame(wheelFrame);
  wheelFrame = 0;
  updateHeld();
}

function resetInput(s, force = false) {
  if (session !== s || s.control.readyState !== "open" || s.motion.readyState !== "open") return;
  if (s.desktopState !== "available" || (!force && s.epoch !== 0 && !s.ready)) return;
  clearLocalInput();
  if (s.epoch === 0xffffffff) {
    closeSession(s, uiText("输入会话已到期，请重新配对。"), "error");
    return;
  }
  s.ready = false;
  s.seq = 0;
  s.epoch += 1;
  s.resetAt = performance.now();
  s.resetSentAt = s.resetAt;
  if (s.everReady) setStatus("connected", uiText("正在恢复控制…"));
  if (s.desktopResume !== undefined) {
    if (!sendControl(s, "desktop-ready:" + s.desktopResume)) return;
    s.desktopResume = undefined;
  }
  sendControl(s, resetFrame(s.epoch));
}

function addMotion(x, y, scale) {
  if (!active() || !Number.isFinite(x) || !Number.isFinite(y)) return;
  positionPending = undefined;
  const sensitivity = scale ?? RemoteInputGuard.clampSensitivity($("sensitivity").valueAsNumber);
  xPending = RemoteInputGuard.accumulateDelta(xPending, x, sensitivity, maxDelta);
  yPending = RemoteInputGuard.accumulateDelta(yPending, y, sensitivity, maxDelta);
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
  if (!active()) {
    xPending = 0;
    yPending = 0;
    positionPending = undefined;
    return;
  }
  const point = positionPending;
  positionPending = undefined;
  if (!Number.isFinite(xPending) || !Number.isFinite(yPending)) {
    xPending = 0;
    yPending = 0;
  }
  const x = Math.trunc(xPending);
  const y = Math.trunc(yPending);
  xPending -= x;
  yPending -= y;
  if (s.motion.readyState !== "open" || s.motion.bufferedAmount > 512) {
    xPending = 0;
    yPending = 0;
    return;
  }
  if (!point && !x && !y) return;
  const seq = takeSequence(s);
  if (seq === undefined) return;
  try {
    s.motion.send(point ? positionPacket(s, seq, point) : motionPacket(s.epoch, seq, x, y));
  } catch {
    loseConnection(s, uiText("移动通道已中断。"));
  }
}
