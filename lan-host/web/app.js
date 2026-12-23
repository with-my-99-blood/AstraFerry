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
  protected: "Windows 安全桌面 · 控制暂停",
  elevated: "键鼠已暂停 · 当前窗口需要管理员权限",
  blocked: "Windows 暂停接收远程键鼠",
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
  const notice = desktop === "elevated" ? "当前窗口以管理员权限运行，普通主机无法控制。请在电脑停止主机，再点「以管理员身份重开」并重新配对。" :
    desktop === "blocked" ? "Windows 暂停接收键鼠。可在电脑上切换窗口后重试。" : "";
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
  $("look-indicator").textContent = locked ? "鼠标已锁定 · 按 Esc 退出" :
    screenMode === "look" && $("console").dataset.directAim === "true" ?
      "视角已锁定 · 直接滑动画面转镜头" : "左手按住移动键，右手滑动视角。";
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
        "已开启选中修饰（已锁定：" + names.join(" + ") + "）：点按按键发送组合键，再点「选中修饰」全部释放。" :
        "已开启选中修饰：点按 Ctrl / Shift / Alt / Win 锁定按下，再点「选中修饰」全部释放。";
    } else {
      keyboardNote.textContent = "点按「选中修饰」可锁定组合修饰键；长按字母键可输入上方符号。";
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
  const latched = RemoteInputGuard.resetModifierLatch(modifierLatch);
  for (const code of latched.released) {
    release("k:" + code, modifierLatchOwner);
  }
  syncModifierLatchUI();
  stopScrollHold();
  owners.clear();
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
    closeSession(s, "输入会话已到期，请重新配对。", "error");
    return;
  }
  s.ready = false;
  s.seq = 0;
  s.epoch += 1;
  s.resetAt = performance.now();
  s.resetSentAt = s.resetAt;
  if (s.everReady) setStatus("connected", "正在恢复控制…");
  if (s.desktopResume !== undefined) {
    if (!sendControl(s, "desktop-ready:" + s.desktopResume)) return;
    s.desktopResume = undefined;
  }
  sendControl(s, resetFrame(s.epoch));
}

function addMotion(x, y) {
  if (!active() || !Number.isFinite(x) || !Number.isFinite(y)) return;
  positionPending = undefined;
  const sensitivity = RemoteInputGuard.clampSensitivity($("sensitivity").valueAsNumber);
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
    loseConnection(s, "移动通道已中断。");
  }
}

function closeSession(s, message, state = "idle") {
  if (session !== s) return;
  session = undefined;
  clearTimeout(s.connectTimer);
  clearTimeout(s.videoTimer);
  clearInterval(s.heartbeat);
  cancelDesktopFrame(s);
  s.abort.abort();
  s.pc?.close();
  clearLocalInput();
  hideTextEntry(true);
  closeImeBar();
  if ([look, screenInput].includes(document.pointerLockElement)) document.exitPointerLock();
  video.srcObject = null;
  video.muted = true;
  remoteAudio.pause();
  remoteAudio.srcObject = null;
  remoteAudio.muted = true;
  $("connection-diagnostics").hidden = true;
  showSessionMenu(false);
  showVideoPlaceholder(hostInfo.video === false ? "主机已关闭视频，键鼠仍可用" : "等待主机画面");
  updateVideoMode(hostInfo);
  setStatus(state, message);
}

function loseConnection(s, message, retryable = true) {
  if (session !== s) return;
  reconnectOnReturn = linkedApp && document.hidden && retryable && s.everReady;
  const retry = !s.rendezvous && retryable && (linkedApp || s.everReady || s.attempt > 0) && s.attempt < 3 && !document.hidden;
  if (s.rendezvous && s.everReady) message = "连接已断开，请用主机上的新配对码连接。";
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
  if (session?.desktopState === "protected") {
    message = session.windowsLocked ? "电脑已锁定，请在电脑上解锁。此处无法输入 Windows PIN。" :
      "Windows 正在保护登录或确认界面。返回普通桌面后自动恢复。";
    canPlay = false;
  }
  videoStatus.textContent = message;
  videoPlay.hidden = !canPlay;
  videoEmpty.hidden = false;
}

function cancelDesktopFrame(s) {
  if (s.desktopFrameCallback !== undefined) {
    video.cancelVideoFrameCallback?.(s.desktopFrameCallback);
    s.desktopFrameCallback = undefined;
  }
}

function showRecoveredVideo(s) {
  if (session !== s || s.desktopState === "protected" || s.videoUnavailable || !videoAvailable()) return;
  s.awaitingDesktopFrame = false;
  cancelDesktopFrame(s);
  videoEmpty.hidden = true;
  readyStatus(s);
}

function waitForDesktopFrame(s) {
  if (s.hostInfo.video === false) {
    showVideoPlaceholder("主机已关闭视频");
    return;
  }
  cancelDesktopFrame(s);
  s.awaitingDesktopFrame = true;
  s.desktopResumeTime = video.currentTime;
  showVideoPlaceholder("正在恢复桌面画面…", Boolean(video.srcObject && video.paused));
  if (video.requestVideoFrameCallback) {
    s.desktopFrameCallback = video.requestVideoFrameCallback(() => {
      s.desktopFrameCallback = undefined;
      showRecoveredVideo(s);
    });
  }
}

function updateDesktopState(s, state, resume, windowsLocked = false) {
  if (state !== "available" && !Object.hasOwn(desktopStatus, state)) return;
  s.windowsLocked = state === "protected" && windowsLocked === true;
  if (state === "protected" && s.desktopState === "protected") {
    showVideoPlaceholder(desktopStatus.protected);
    return;
  }
  if (!RemoteInputGuard.shouldProcessDesktopState(s.desktopState, s.lastDesktopResume, state, resume)) return;
  const wasProtected = s.desktopState === "protected";
  s.lastDecodedAt = performance.now();
  s.desktopState = state;
  if (state === "protected") {
    s.everReady = true; // authenticated channel remains usable while waiting for Windows
    cancelDesktopFrame(s);
    clearTimeout(s.videoTimer);
    hideTextEntry(true);
    closeImeBar();
    if (!$("keyboard-panel").hidden) $("keyboard-close").click();
    showVideoPlaceholder(desktopStatus.protected);
  } else if (wasProtected) {
    waitForDesktopFrame(s);
  }
  if (state === "available") {
    if (Number.isInteger(resume) && resume > 0 && resume <= 0xffffffff) {
      s.desktopResume = resume;
      s.lastDesktopResume = resume;
    }
    setStatus("connected", "正在恢复控制…");
    resetInput(s, true);
    return;
  }
  // The session stays connected. Clear local gestures and suppress input
  // until the host has released its old state and acknowledged a new epoch.
  s.ready = false;
  s.desktopResume = undefined;
  clearTimeout(s.connectTimer);
  clearLocalInput();
  setStatus("connected", desktopStatus[state]);
}

function updateVideoMode(info) {
  $("video-mode-status").textContent = info.video === false ? "无画面" :
    info.testPattern ? "彩色测试图" : info.video ? "实时桌面" : "等待画面";
}

function playVideo(s) {
  if (session !== s || !video.srcObject) return;
  video.muted = true;
  video.play().catch(() => {
    if (session !== s) return;
    if (s.hostInfo.video !== false) {
      showVideoPlaceholder("浏览器暂停了自动播放", true);
    }
  });
}

function playAudio(s) {
  if (session !== s || !s.audioEnabled || !remoteAudio.srcObject) return;
  const attempt = s.audioPlayAttempt = (s.audioPlayAttempt || 0) + 1;
  remoteAudio.muted = false;
  remoteAudio.play().catch(() => {
    if (session !== s || !s.audioEnabled || s.audioPlayAttempt !== attempt) return;
    s.audioEnabled = false;
    remoteAudio.muted = true;
    remoteAudio.pause();
    featureStatus("点「开启手机声音」播放声音，画面可继续操作。");
    updateSessionTools();
  });
}

function featureStatus(message) {
  $("session-feature-status").textContent = message;
}

function showSessionMenu(show) {
  $("session-menu").hidden = !show;
  $("session-tools").setAttribute("aria-expanded", String(show));
  if (show) updateSessionTools();
  if (show && session) updateStreamQuality(session);
  if (!show && session?.confirming) {
    session.confirming = undefined;
    featureStatus("");
    updateSessionTools();
  }
  if (!show && !session) featureStatus("");
}

function updateSessionTools() {
  const s = session;
  const info = s?.hostInfo;
  const protectedDesktop = s?.desktopState === "protected";
  const canRestore = protectedDesktop && info?.virtualScreen && s?.privacyOn;
  $("restore-display").hidden = !canRestore;
  $("restore-display").disabled = Boolean(s?.privacyPending);
  $("protected-actions").hidden = !canRestore;
  videoEmpty.classList.toggle("is-protected", protectedDesktop);
  $("login-from-menu").hidden = !linkedApp || !s?.everReady;
  const tools = $("session-tools");
  tools.hidden = !s;
  if (tools.hidden) showSessionMenu(false);
  const target = $("video-target");
  target.hidden = !info?.videoWidth || !info?.video;
  if (!target.hidden) {
    const height = Math.floor(info.videoWidth * 9 / 32) * 2;
    const encoding = s.videoEncoder === "h264_nvenc" ? "显卡编码" :
      s.videoEncoder === "libx264" ? "软件编码" : s.videoEncoder === "libvpx" ? "VP8 兼容" : "准备编码";
    target.textContent = "目标 " + height + "p / " + info.videoFPS + "帧 · " + encoding;
  }
  const audio = $("audio-toggle");
  audio.hidden = !info?.audio;
  audio.disabled = !s?.audioTrack || s.audioUnavailable === true;
  audio.textContent = s?.audioEnabled ? "关闭手机声音" : "开启手机声音";
  audio.setAttribute("aria-pressed", String(Boolean(s?.audioEnabled)));
  const speakers = $("speaker-mute-toggle");
  speakers.hidden = !info?.speakerMute;
  speakers.disabled = Boolean(s?.speakerMutePending) || s?.control?.readyState !== "open";
  speakers.textContent = s?.speakerMutePending ? "正在切换电脑声音…" :
    s?.speakerMuted ? "恢复电脑原来声音" : "静音电脑扬声器";
  speakers.setAttribute("aria-pressed", String(Boolean(s?.speakerMuted)));
  const privacy = $("privacy-toggle");
  privacy.hidden = !info?.privacy;
  privacy.disabled = Boolean(s?.privacyPending) || (!s?.privacyOn && (!active() || !videoAvailable()));
  privacy.textContent = s?.privacyPending ? "正在切换隐私屏…" :
    s?.privacyOn ? "关闭电脑隐私屏" :
    s?.confirming === "privacy" ? "确认开启" : info?.virtualScreen ? "仅使用虚拟显示器" : "开启电脑遮罩";
  privacy.setAttribute("aria-pressed", String(Boolean(s?.privacyOn)));
  const game = $("launch-game");
  game.hidden = !info?.game;
  game.disabled = !active() || Boolean(s?.gamePending);
  game.textContent = s?.confirming === "game" ? "确认启动游戏" : "启动已授权游戏";
}

$("session-tools").addEventListener("click", () => showSessionMenu($("session-menu").hidden));
$("session-menu-close").addEventListener("click", () => showSessionMenu(false));
$("copy-diagnostics").addEventListener("click", async () => {
  const s = session;
  if (!s?.pc) return;
  try {
    const report = await s.pc.getStats();
    if (session !== s) return;
    const rows = Array.from(report.values());
    const fields = ["kind", "codecId", "framesPerSecond", "frameWidth", "frameHeight", "framesDecoded",
      "framesDropped", "packetsReceived", "packetsLost", "jitter", "jitterBufferDelay", "jitterBufferEmittedCount",
      "jitterBufferMinimumDelay", "jitterBufferTargetDelay", "totalDecodeTime", "totalProcessingDelay",
      "decoderImplementation", "powerEfficientDecoder", "freezeCount"];
    const incoming = rows.filter(item => item.type === "inbound-rtp").map(item => {
      const result = Object.fromEntries(fields.filter(key => item[key] !== undefined).map(key => [key, item[key]]));
      result.codec = report.get(item.codecId)?.mimeType;
      return result;
    });
    const transport = rows.find(item => item.type === "transport" && item.selectedCandidatePairId);
    const pair = report.get(transport?.selectedCandidatePairId);
    const version = document.querySelector(".client-build")?.textContent.trim() || "unknown";
    const diagnostic = JSON.stringify({version, browser: navigator.userAgent,
      targetVideo: {profile: s.hostInfo.videoProfile, width: s.hostInfo.videoWidth,
        fps: s.hostInfo.videoFPS, bitrateKbps: s.hostInfo.videoBitrateKbps, encoder: s.videoEncoder},
      state: s.pc.connectionState, networkRoundTripMs: Number.isFinite(pair?.currentRoundTripTime) ?
        Math.round(pair.currentRoundTripTime * 1000) : undefined,
      immediateVideo: s.pc.currentRemoteDescription?.sdp.includes("www.webrtc.org/experiments/rtp-hdrext/playout-delay"),
      separateAudio: remoteAudio.srcObject?.getAudioTracks().length === 1 && video.srcObject?.getAudioTracks().length === 0,
      receivers: s.pc.getReceivers().map(receiver => ({kind: receiver.track.kind, jitterBufferTarget: receiver.jitterBufferTarget,
        playoutDelayHint: receiver.playoutDelayHint})), incoming}, null, 2);
    const draft = $("connection-diagnostics");
    draft.value = diagnostic;
    try {
      await navigator.clipboard.writeText(diagnostic);
      if (session === s) featureStatus("诊断已复制，可直接粘贴分享。");
    } catch {
      if (session !== s) return;
      draft.hidden = false;
      draft.focus();
      draft.select();
      featureStatus("请长按下方诊断信息复制。");
    }
  } catch {
    if (session === s) featureStatus("连接诊断暂不可用，请稍后重试。");
  }
});
$("audio-toggle").addEventListener("click", () => {
  const s = session;
  if (!s?.audioTrack || s.audioUnavailable) return;
  s.audioEnabled = !s.audioEnabled;
  remoteAudio.muted = !s.audioEnabled;
  featureStatus(s.audioEnabled ? "正在播放主机声音。" : "手机声音已关闭。");
  updateSessionTools();
  if (s.audioEnabled) playAudio(s);
  else {
    s.audioPlayAttempt = (s.audioPlayAttempt || 0) + 1;
    remoteAudio.pause();
  }
});
$("speaker-mute-toggle").addEventListener("click", () => {
  const s = session;
  if (!s?.hostInfo?.speakerMute || s.speakerMutePending) return;
  if (sendControl(s, s.speakerMuted ? "speaker-mute-off" : "speaker-mute-on")) {
    s.speakerMutePending = true;
    updateSessionTools();
  }
});
$("restore-display").addEventListener("click", () => {
  if (session?.privacyOn && session.desktopState === "protected") $("privacy-toggle").click();
});
$("privacy-toggle").addEventListener("click", () => {
  const s = session;
  if (!s?.hostInfo?.privacy || s.privacyPending || (!s.privacyOn && !active())) return;
  if (!s.privacyOn && s.confirming !== "privacy") {
    s.confirming = "privacy";
    featureStatus(s.hostInfo.virtualScreen ? "保留桌面分辨率并停用实体屏。锁屏时可在手机点「恢复实体屏」，断线后自动尝试恢复。" :
      "遮罩可能露出鼠标和系统界面。电脑按 Esc 可退出。");
    updateSessionTools();
    return;
  }
  s.confirming = undefined;
  if (sendControl(s, s.privacyOn ? "privacy-off" : "privacy-on")) {
    s.privacyPending = true;
    updateSessionTools();
  }
});
$("launch-game").addEventListener("click", () => {
  const s = session;
  if (!s?.hostInfo?.game || !active() || s.gamePending) return;
  if (s.confirming !== "game") {
    s.confirming = "game";
    featureStatus("只会启动你在电脑上选定的游戏。");
    updateSessionTools();
    return;
  }
  s.confirming = undefined;
  if (sendControl(s, "launch-game")) {
    s.gamePending = true;
    featureStatus("正在向主机发送启动请求…");
    updateSessionTools();
  }
});
document.addEventListener("remote-layout-edit", (event) => {
  const s = session;
  if (event.detail?.editing) {
    showSessionMenu(false);
    closeImeBar();
    if (s?.ready) resetInput(s);
  }
  if (s) readyStatus(s);
});
document.addEventListener("remote-move-mode-change", () => {
  releaseWheelContact();
  for (const [pointerId, entry] of [...contactButtons.entries()]) {
    if (wheelCodes.includes(entry.identity.slice(2))) {
      contactButtons.delete(pointerId);
      release(entry.identity, pointerId);
    }
  }
});

function waitForCandidates(pc, signal, timeout) {
  if (pc.iceGatheringState === "complete") return Promise.resolve();
  return new Promise((resolve, reject) => {
    const timer = setTimeout(() => finish(new Error("收集连接地址超时。")), timeout);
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

async function claimInvite(s) {
  const response = await fetch("/api/relay/claim", {
    method: "POST",
    headers: {"Content-Type": "application/json"},
    body: JSON.stringify({invite: s.token}),
    cache: "no-store",
    signal: s.abort.signal,
  });
  if (response.status === 429) throw new Error("配对尝试过于频繁，请稍后再试。");
  if ([400, 401, 404, 409, 410].includes(response.status)) {
    throw new Error("配对码无效、已使用或过期，请查看主机上的新码。");
  }
  if (!response.ok) throw new Error("配对服务暂不可用。");
  return response.json();
}

async function connect(token, attempt = 0) {
  if (session) return;
  reconnectOnReturn = false;
  if (!window.RTCPeerConnection) {
    setStatus("error", "当前浏览器不支持 WebRTC。");
    return;
  }
  const rendezvous = hostInfo.rendezvous === true;
  const s = {
    token, attempt, rendezvous, abort: new AbortController(), epoch: 0, seq: 0,
    ready: false, everReady: false, transportInterrupted: false,
    desktopState: "available", awaitingDesktopFrame: false,
    pongAt: performance.now(), tickAt: 0, resetAt: 0, resetSentAt: 0,
  };
  session = s;
  setStatus("connecting", attempt ? "正在重连 " + attempt + "/3" : "正在与 Windows 主机建立连接…");
  s.connectTimer = setTimeout(() => loseConnection(s, rendezvous ?
    "连接超时，请检查主机和配对服务。" : "连接超时，请确认两台设备在同一网络。"), rendezvous ? 48000 : linkedApp ? 24000 : 15000);

  try {
    if (linkedApp) {
      const probe = await fetch("/api/info?retry=" + Number(attempt > 0), {cache: "no-store", signal: s.abort.signal});
      s.offerStatus = probe.status;
      if (session !== s) return;
      if (probe.status === 401) throw new Error("配对邀请已失效，请在电脑上重新添加手机。");
      if (!probe.ok) throw new Error("无法验证这台电脑。请检查组网状态、地址和主机是否启动。");
      const verified = await probe.json();
      if (session !== s) return;
      hostInfo = verified;
      s.route = hostInfo.route;
    }
    const claim = rendezvous ? await claimInvite(s) : null;
    if (session !== s) return;
    s.hostInfo = claim || hostInfo;
    s.audioEnabled = s.hostInfo.audio === true;
    if (claim) {
      pairCode.value = "";
      s.token = "";
    }
    updateVideoMode(s.hostInfo);
    if (s.hostInfo.video === false) showVideoPlaceholder("主机已关闭视频，键鼠仍可用");
    const pc = s.pc = new RTCPeerConnection({iceServers: claim?.iceServers || []});
    s.control = pc.createDataChannel(controlLabel, {ordered: true});
    s.motion = pc.createDataChannel(motionLabel, {ordered: false, maxRetransmits: 0});
    listenForPeer(s);
    pc.addTransceiver("video", {direction: "recvonly"});
    if (s.hostInfo.audio) pc.addTransceiver("audio", {direction: "recvonly"});
    const offers = await RemoteVideoOffer.create(pc, s.hostInfo);
    if (session !== s) return;
    try {
      await pc.setLocalDescription(offers.offer);
    } catch (error) {
      if (offers.offer === offers.original) throw error;
      await pc.setLocalDescription(offers.original);
    }
    await waitForCandidates(pc, s.abort.signal, rendezvous ? 14000 : 8000);
    const response = linkedApp ?
      await fetch("/api/local-offer?sdp=" + encodeURIComponent(JSON.stringify(pc.localDescription)),
        {cache: "no-store", signal: s.abort.signal}) :
      await fetch(rendezvous ? "/api/relay/offer" : "/api/offer", {
      method: "POST",
      headers: {"Content-Type": "application/json", Authorization: "Bearer " + (claim?.ticket || token)},
      body: JSON.stringify(pc.localDescription),
      cache: "no-store",
      signal: s.abort.signal,
    });
    s.offerStatus = response.status;
    if (rendezvous && [401, 404, 409, 410].includes(response.status)) {
      throw new Error("这次配对已失效，请使用主机上的新码。");
    }
    if (linkedApp && response.status === 401) throw new Error("这台手机的授权已失效，请重新扫码添加。");
    if (response.status === 401 || response.status === 403) throw new Error("配对被拒绝。请检查主机地址和配对码。");
    if (response.status === 409) throw new Error("主机正被另一个会话控制。");
    if (response.status === 503) throw new Error("主机暂不可用，请查看主机窗口。");
    if (!response.ok) throw new Error("主机未能建立会话（" + response.status + "）。");
    await pc.setRemoteDescription(await response.json());
    for (const receiver of pc.getReceivers()) preferLowLatency(receiver);
  } catch (error) {
    loseConnection(s, error.message || "连接失败。", ![401, 403, 503].includes(s.offerStatus));
  }
}

function preferLowLatency(receiver) {
  // Request small buffers on both independent tracks. Sender stream IDs keep
  // video outside audio's synchronization group, even on older receivers.
  // A target is a request; the browser retains its network safety minimum.
  for (const property of ["jitterBufferTarget", "playoutDelayHint"]) {
    if (receiver && property in receiver) {
      try { receiver[property] = 0; } catch { /* Older browser: keep its default. */ }
    }
  }
}

async function updateStreamQuality(s) {
  if (session !== s || !s.pc || s.statsPending) return;
  s.statsPending = true;
  try {
    const report = await s.pc.getStats();
    if (session !== s) return;
    const streams = Array.from(report.values());
    const incoming = streams.find(item => item.type === "inbound-rtp" && item.kind === "video");
    const display = $("stream-quality");
    if (!incoming || !incoming.framesDecoded) {
      display.hidden = true;
      return;
    }
    const previous = s.videoStats;
    if (linkedApp && s.ready && s.desktopState === "available" && !s.videoUnavailable && !document.hidden) {
      if (!previous || previous.framesDecoded !== incoming.framesDecoded) {
        s.lastDecodedAt = performance.now();
        s.attempt = 0;
      } else if (performance.now() - s.lastDecodedAt > 10000) {
        loseConnection(s, "画面中断，重新检测线路。");
        return;
      }
    } else s.lastDecodedAt = performance.now();
    const elapsed = previous?.id === incoming.id ? incoming.timestamp - previous.timestamp : 0;
    if (!previous || previous.id !== incoming.id || elapsed >= 750) s.videoStats = incoming;
    const parts = [];
    if (incoming.frameWidth && incoming.frameHeight) parts.push(incoming.frameWidth + "×" + incoming.frameHeight);
    // A first packet burst makes some browsers report hundreds of FPS.
    // Measure over a real interval instead of displaying that startup estimate.
    const fps = elapsed >= 750 ? 1000 * (incoming.framesDecoded - previous.framesDecoded) / elapsed : undefined;
    if (Number.isFinite(fps) && fps >= 0) parts.push("画面 " + Math.round(fps) + " 帧/秒");
    if (elapsed >= 750) {
      const rate = (incoming.bytesReceived - previous.bytesReceived) * 8 / (incoming.timestamp - previous.timestamp) / 1000;
      if (Number.isFinite(rate) && rate >= 0) parts.push(rate.toFixed(1) + " Mb/s");
    }
    const transport = streams.find(item => item.type === "transport" && item.selectedCandidatePairId);
    const pair = report.get(transport?.selectedCandidatePairId) ||
      streams.find(item => item.type === "candidate-pair" && item.nominated && item.state === "succeeded");
    if (Number.isFinite(pair?.currentRoundTripTime)) parts.push("网络往返 " + Math.round(pair.currentRoundTripTime * 1000) + " 毫秒");
    const candidate = report.get(pair?.remoteCandidateId);
    if (s.hostInfo.route && candidate?.address) {
      parts.push("主机 " + candidate.address);
    }
    const codec = report.get(incoming.codecId)?.mimeType?.split("/")[1];
    if (codec) parts.push(codec);
    if (candidate?.candidateType === "relay") parts.push("TURN 中继");
    else if (s.route) parts.push(s.route + " 连接");
    if (s.targetKbps) parts.push("目标 " + (s.targetKbps / 1000).toFixed(1) + " Mb/s");
    if (elapsed >= 750) {
      const lost = Math.max(0, incoming.packetsLost - previous.packetsLost);
      const received = incoming.packetsReceived - previous.packetsReceived;
      const loss = lost / (received + lost);
      if (Number.isFinite(loss)) parts.push("丢包 " + (loss * 100).toFixed(1) + "%");
      if (s.hostInfo.adaptive && s.ready && !document.hidden && !s.transportInterrupted) {
        const direction = RemoteInputGuard.sampleNetwork(s, loss, received + lost, elapsed, pair?.currentRoundTripTime);
        if (direction) sendControl(s, "quality-" + direction);
      }
    }
    const emitted = incoming.jitterBufferEmittedCount - (previous?.id === incoming.id ? previous.jitterBufferEmittedCount : 0);
    const delay = incoming.jitterBufferDelay - (previous?.id === incoming.id ? previous.jitterBufferDelay : 0);
    if (emitted > 0 && Number.isFinite(delay) && delay >= 0) parts.push("接收缓冲 " + Math.round(delay * 1000 / emitted) + " 毫秒");
    display.textContent = parts.join(" · ");
    display.title = "接收缓冲仅是手机端等待时间，不包含电脑采集、编码和屏幕显示时间。";
    display.hidden = parts.length === 0;
  } catch { /* Connection may have ended, or stats are unavailable. */ }
  finally { s.statsPending = false; }
}

function listenForPeer(s) {
  const pc = s.pc;
  pc.addEventListener("track", ({track, receiver}) => {
    if (session !== s) return;
    preferLowLatency(receiver);
    if (track.kind === "audio") {
      s.audioTrack = track;
      s.audioMedia = new MediaStream([track]);
      remoteAudio.srcObject = s.audioMedia;
      updateSessionTools();
      playAudio(s);
      track.addEventListener("ended", () => {
        if (session !== s) return;
        remoteAudio.pause();
        remoteAudio.srcObject = null;
        remoteAudio.muted = true;
        s.audioPlayAttempt = (s.audioPlayAttempt || 0) + 1;
        s.audioTrack = null;
        featureStatus("主机声音已结束。");
        updateSessionTools();
      });
      return;
    }
    s.videoTrack = track;
    s.videoMedia = new MediaStream([track]);
    video.srcObject = s.videoMedia;
    showVideoPlaceholder("正在接收主机画面…", true);
    playVideo(s);
    track.addEventListener("ended", () => {
      if (session !== s) return;
      if (screenContact || lookContact?.surface === screenInput || document.pointerLockElement === screenInput) resetInput(s);
      s.videoMedia.removeTrack(track);
      s.videoTrack = null;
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
      if (session === s) readyStatus(s);
    } else if (pc.connectionState === "connected" && s.transportInterrupted) {
      s.transportInterrupted = false;
      if (s.ready || s.desktopState !== "available") readyStatus(s);
      else if (s.epoch) sendControl(s, resetFrame(s.epoch));
    }
  });
  const opened = () => {
    if (session !== s || s.heartbeat) return;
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
    if (response?.type === "video-config") {
      s.targetKbps = response.kbps;
      if (["h264_nvenc", "libx264", "libvpx"].includes(response.encoder)) s.videoEncoder = response.encoder;
      updateSessionTools();
      return;
    }
    if (response?.type === "desktop") {
      updateDesktopState(s, response.state, response.resume, response.locked);
      return;
    }
    if (response?.type === "video") {
      if (response.state === "unavailable") {
        s.videoUnavailable = true;
        clearTimeout(s.videoTimer);
        cancelDesktopFrame(s);
        showVideoPlaceholder("主机画面暂不可用，请检查电脑上的主机");
        updateScreen();
      } else if (response.state === "available") {
        s.videoUnavailable = false;
        if (s.desktopState !== "protected") waitForDesktopFrame(s);
      }
      return;
    }
    if (response?.type === "audio") {
      s.audioUnavailable = response.state === "unavailable";
      featureStatus(s.audioUnavailable ? "主机声音暂不可用。" : "主机声音正在恢复。");
      updateSessionTools();
      return;
    }
    if (response?.type === "privacy") {
      s.privacyPending = false;
      s.privacyOn = response.state === "on";
      featureStatus(s.privacyOn ? "电脑隐私屏已开启。在电脑按 Esc 也可退出。" :
        response.state === "unavailable" ? (s.hostInfo.virtualScreen ?
          "虚拟屏未能保持桌面分辨率或恢复显示，请检查电脑显示设置。" : "此电脑暂无法开启隐私屏。") : "电脑隐私屏已关闭。");
      updateSessionTools();
      return;
    }
    if (response?.type === "speaker-mute") {
      s.speakerMutePending = false;
      s.speakerMuted = response.muted === true;
      featureStatus(response.reason === "audio-not-ready" ? "声音同传尚未就绪，电脑保持原状。请稍后重试。" : response.state === "unavailable" ?
        (s.speakerMuted ? "恢复电脑声音失败，请在电脑检查播放设备。" : "无法静音，请在电脑检查播放设备。") :
        s.speakerMuted ? "电脑扬声器已静音，手机声音独立控制。断线后恢复原状。" : "电脑声音已恢复原状。");
      updateSessionTools();
      return;
    }
    if (response?.type === "game") {
      s.gamePending = false;
      featureStatus(response.state === "started" ? "游戏已启动。" :
        response.state === "running" ? "游戏已经在运行。" : "无法启动，请在电脑上检查已授权的游戏。");
      updateSessionTools();
      return;
    }
    if (response?.type === "ready" && s.desktopState === "available" &&
        response.epoch === s.epoch && s.epoch !== 0) {
      if (s.ready) return;
      s.ready = true;
      s.everReady = true;
      if (!linkedApp || s.hostInfo.video === false) s.attempt = 0;
      clearTimeout(s.connectTimer);
      pairCode.value = "";
      readyStatus(s);
      if (s.hostInfo.video !== false && !s.awaitingDesktopFrame && !videoAvailable()) {
        clearTimeout(s.videoTimer);
        s.videoTimer = setTimeout(() => {
          if (session === s && !videoAvailable()) {
            if (linkedApp && s.attempt < 3 && !s.videoUnavailable && s.desktopState === "available") {
              loseConnection(s, "未收到视频，正在切换线路。");
              return;
            }
            showVideoPlaceholder("还未收到画面，可在主机终端检查采集状态", Boolean(video.srcObject));
          }
        }, 6000);
      }
    }
  });

}

function reapStaleInputs(s) {
  if (locked && ![look, screenInput].includes(document.pointerLockElement)) {
    locked = false;
    resetInput(s);
    return;
  }
  if (!Number.isFinite(xPending) || !Number.isFinite(yPending)) {
    xPending = 0;
    yPending = 0;
  }
  if (wheelContact && (!wheelContact.element?.isConnected || wheelContact.element.closest("[hidden]"))) {
    releaseWheelContact();
  }
  if (scrollHold && (!scrollHold.button?.isConnected || scrollHold.button.closest("[hidden]") || !active())) {
    stopScrollHold();
  }
  const now = performance.now();
  for (const [pointerId, touch] of [...surfaceTouches.entries()]) {
    if (now - touch.lastAt > 5000 || !touch.surface?.isConnected || touch.surface.closest("[hidden]")) {
      releaseSurfaceTouch(pointerId);
    }
  }
  if (twoFingerScroll && (!active() || locked)) {
    twoFingerScroll = undefined;
  }
  for (const [pointerId, entry] of [...contactButtons.entries()]) {
    if (!entry.element?.isConnected || entry.element.closest("[hidden]")) {
      contactButtons.delete(pointerId);
      release(entry.identity, pointerId);
    }
  }
}

function heartbeat(s) {
  if (session !== s) return;
  const now = performance.now();
  const timerResumed = now - s.tickAt > 3000;
  s.tickAt = now;
  if (timerResumed) {
    // A suspended or stalled browser deserves a fresh round trip, and any held
    // buttons or touches from before the stall must be released.
    s.pongAt = now;
    if (!s.ready) s.resetAt = now;
    if (s.ready && (owners.size || lookContact || screenContact || wheelContact || locked)) {
      resetInput(s);
      if (session !== s) return;
    }
  }
  reapStaleInputs(s);
  if (session !== s) return;
  const resetPending = !s.ready && s.desktopState === "available" && s.epoch !== 0;
  if (now - s.pongAt > 9000 || (resetPending && now - s.resetAt > 8000)) {
    loseConnection(s, "主机未响应，请重新配对。");
    return;
  }
  if (!sendControl(s, "ping")) return;
  updateStreamQuality(s);
  if (resetPending && now - s.resetSentAt > 1500) {
    s.resetSentAt = now;
    sendControl(s, resetFrame(s.epoch));
  }
}

function readyStatus(s) {
  if (s.desktopState !== "available") setStatus("connected", desktopStatus[s.desktopState]);
  else if (s.transportInterrupted) setStatus("connected", "网络波动 · 等待恢复控制");
  else if (!s.ready) setStatus("connected", "正在恢复控制…");
  else if (s.awaitingDesktopFrame) setStatus("connected", "键鼠已恢复 · 等待画面");
  else setStatus("connected", s.hostInfo.dryRun ? "已连接 · 演练模式" : "已连接 · 键鼠可用");
}

function createKeyButton(code) {
  const button = document.createElement("button");
  button.type = "button";
  button.className = "key";
  button.dataset.key = code;
  button.textContent = keyNames[code] ?? code.replace(/^(Key|Digit)/, "").replace(/^Numpad/, "小键 ");
  if (/^(Shift|Control|Alt|Meta)(Left|Right)$/.test(code)) {
    button.classList.add("modifier");
    button.dataset.modifierKey = "true";
    button.setAttribute("aria-pressed", "false");
  }
  if (code === "Space" || code === "Backspace") button.classList.add("wide");
  return button;
}

function appendKeyboardRows(container, rows) {
  for (const row of rows) {
    const group = document.createElement("div");
    group.className = "keyboard-row";
    for (const code of row) group.append(createKeyButton(code));
    container.append(group);
  }
}

const mobileSymMap = {
  "!": ["ShiftLeft", "Digit1"], "@": ["ShiftLeft", "Digit2"], "#": ["ShiftLeft", "Digit3"],
  "$": ["ShiftLeft", "Digit4"], "%": ["ShiftLeft", "Digit5"], "^": ["ShiftLeft", "Digit6"],
  "&": ["ShiftLeft", "Digit7"], "*": ["ShiftLeft", "Digit8"], "(": ["ShiftLeft", "Digit9"],
  ")": ["ShiftLeft", "Digit0"], "-": ["Minus"], "_": ["ShiftLeft", "Minus"],
  "=": ["Equal"], "+": ["ShiftLeft", "Equal"], "[": ["BracketLeft"], "]": ["BracketRight"],
  "{": ["ShiftLeft", "BracketLeft"], "}": ["ShiftLeft", "BracketRight"],
  "\\": ["Backslash"], "|": ["ShiftLeft", "Backslash"], "~": ["ShiftLeft", "Backquote"],
  "`": ["Backquote"], ";": ["Semicolon"], ":": ["ShiftLeft", "Semicolon"],
  "'": ["Quote"], "\"": ["ShiftLeft", "Quote"], "<": ["ShiftLeft", "Comma"],
  ">": ["ShiftLeft", "Period"], ",": ["Comma"], ".": ["Period"],
  "/": ["Slash"], "?": ["ShiftLeft", "Slash"],
};

function makeMobileKey(spec) {
  const button = document.createElement("button");
  button.type = "button";
  button.className = "key mkey";
  if (spec.cls) button.classList.add(...spec.cls.split(" "));
  if (spec.flex) button.style.flex = String(spec.flex);
  if (spec.aria) button.setAttribute("aria-label", spec.aria);

  if (spec.layer) {
    button.dataset.mobileLayer = spec.layer;
    button.textContent = spec.label;
    return button;
  }
  if (spec.action === "ime") {
    button.dataset.mobileAction = "ime";
    button.innerHTML = "<span class=\"mkey-ime-zh\">中</span><span class=\"mkey-ime-en\">英</span>";
    return button;
  }
  if (spec.tapCodes) {
    button.dataset.tapCodes = spec.tapCodes.join(",");
    button.textContent = spec.label;
    return button;
  }

  button.dataset.key = spec.code;
  if (spec.modifier) {
    button.classList.add("modifier");
    button.dataset.modifierKey = "true";
    button.setAttribute("aria-pressed", "false");
  }
  const hint = spec.noHint ? null : RemoteInputGuard.getMobileSecondaryHint(spec.code);
  if (hint) {
    button.classList.add("mkey-dual");
    button.dataset.secondaryCodes = hint.codes.join(",");
    button.dataset.secondaryLabel = hint.label;
    const hintEl = document.createElement("span");
    hintEl.className = "mkey-hint";
    hintEl.setAttribute("aria-hidden", "true");
    hintEl.textContent = hint.label;
    const mainEl = document.createElement("span");
    mainEl.className = "mkey-main";
    mainEl.textContent = spec.label;
    button.append(hintEl, mainEl);
  } else {
    button.textContent = spec.label;
  }
  return button;
}

function renderMobileKeyboard(layer = "abc") {
  if (!mobileKeysContainer) return;
  mobileLayer = layer === "num" || layer === "sym" ? layer : "abc";
  mobileKeysContainer.replaceChildren();
  let rows;
  if (mobileLayer === "abc") {
    rows = [
      {cls: "mobile-row", keys: "QWERTYUIOP".split("").map((ch) => ({code: "Key" + ch, label: ch}))},
      {cls: "mobile-row mobile-row-indent", keys: "ASDFGHJKL".split("").map((ch) => ({code: "Key" + ch, label: ch}))},
      {cls: "mobile-row", keys: [
        {code: "ShiftLeft", label: "⇧", cls: "mkey-fn", flex: 1.45, modifier: true, noHint: true, aria: "Shift"},
        ..."ZXCVBNM".split("").map((ch) => ({code: "Key" + ch, label: ch})),
        {code: "Backspace", label: "⌫", cls: "mkey-fn", flex: 1.45, noHint: true, aria: "退格"},
      ]},
      {cls: "mobile-row", keys: [
        {layer: "sym", label: "符", cls: "mkey-fn", flex: 1.25, aria: "切换到符号键盘"},
        {layer: "num", label: "123", cls: "mkey-fn", flex: 1.35, aria: "切换到数字与功能键"},
        {code: "Comma", label: ",", flex: 1, aria: "逗号，长按感叹号"},
        {code: "Space", label: "空格", cls: "mkey-space", flex: 2.7, noHint: true, aria: "空格"},
        {code: "Period", label: ".", flex: 1, aria: "句号，长按问号"},
        {action: "ime", cls: "mkey-fn mkey-ime", flex: 1.35, aria: "中英切换（Shift）"},
        {code: "Enter", label: "↵", cls: "mkey-fn mkey-enter", flex: 1.45, noHint: true, aria: "回车"},
      ]},
    ];
  } else if (mobileLayer === "num") {
    rows = [
      {cls: "mobile-row", keys: "1234567890".split("").map((n) => ({code: "Digit" + n, label: n, noHint: true}))},
      {cls: "mobile-row", keys: Array.from({length: 10}, (_, i) => ({code: "F" + (i + 1), label: "F" + (i + 1), cls: "mkey-small", noHint: true}))},
      {cls: "mobile-row", keys: [
        {code: "F11", label: "F11", cls: "mkey-small", noHint: true},
        {code: "F12", label: "F12", cls: "mkey-small", noHint: true},
        {code: "Home", label: "Home", cls: "mkey-small", noHint: true},
        {code: "End", label: "End", cls: "mkey-small", noHint: true},
        {code: "PageUp", label: "PgUp", cls: "mkey-small", noHint: true},
        {code: "PageDown", label: "PgDn", cls: "mkey-small", noHint: true},
        {code: "ArrowUp", label: "↑", cls: "mkey-fn", noHint: true, aria: "方向上"},
        {code: "CapsLock", label: "Caps", cls: "mkey-small mkey-fn", noHint: true},
        {code: "Backspace", label: "⌫", cls: "mkey-fn", flex: 1.35, noHint: true, aria: "退格"},
      ]},
      {cls: "mobile-row", keys: [
        {layer: "sym", label: "符", cls: "mkey-fn", flex: 1.25, aria: "切换到符号键盘"},
        {layer: "abc", label: "ABC", cls: "mkey-fn", flex: 1.35, aria: "返回字母键盘"},
        {code: "ArrowLeft", label: "←", cls: "mkey-fn", flex: 1, noHint: true, aria: "方向左"},
        {code: "ArrowDown", label: "↓", cls: "mkey-fn", flex: 1, noHint: true, aria: "方向下"},
        {code: "ArrowRight", label: "→", cls: "mkey-fn", flex: 1, noHint: true, aria: "方向右"},
        {code: "Space", label: "空格", cls: "mkey-space", flex: 2.05, noHint: true, aria: "空格"},
        {code: "Enter", label: "↵", cls: "mkey-fn mkey-enter", flex: 1.45, noHint: true, aria: "回车"},
      ]},
    ];
  } else {
    const symKey = (ch) => ({label: ch, tapCodes: mobileSymMap[ch], aria: "符号 " + ch});
    rows = [
      {cls: "mobile-row", keys: ["!", "@", "#", "$", "%", "^", "&", "*", "(", ")"].map(symKey)},
      {cls: "mobile-row", keys: ["-", "_", "=", "+", "[", "]", "{", "}", "\\", "|"].map(symKey)},
      {cls: "mobile-row", keys: [
        ...["~", "`", ";", ":", "'", "\"", "<", ">"].map(symKey),
        {code: "Backspace", label: "⌫", cls: "mkey-fn", flex: 1.45, noHint: true, aria: "退格"},
      ]},
      {cls: "mobile-row", keys: [
        {layer: "abc", label: "ABC", cls: "mkey-fn", flex: 1.35, aria: "返回字母键盘"},
        {layer: "num", label: "123", cls: "mkey-fn", flex: 1.25, aria: "切换到数字键盘"},
        symKey(","),
        {code: "Space", label: "空格", cls: "mkey-space", flex: 2.2, noHint: true, aria: "空格"},
        symKey("."),
        symKey("/"),
        symKey("?"),
        {code: "Enter", label: "↵", cls: "mkey-fn mkey-enter", flex: 1.45, noHint: true, aria: "回车"},
      ]},
    ];
  }
  for (const rowSpec of rows) {
    const row = document.createElement("div");
    row.className = rowSpec.cls;
    for (const keySpec of rowSpec.keys) row.append(makeMobileKey(keySpec));
    mobileKeysContainer.append(row);
  }
  updateHeld();
}

renderMobileKeyboard("abc");
document.addEventListener("remote-keyboard-close", () => {
  if (mobileLayer !== "abc") renderMobileKeyboard("abc");
});
if (modifierLatchToggle) {
  modifierLatchToggle.addEventListener("click", () => {
    if (!active() && !modifierLatch.enabled) return;
    setModifierLatchMode(!modifierLatch.enabled);
  });
}
syncModifierLatchUI();

appendKeyboardRows($("compact-keys"), [
  ["Backspace", "Enter", "Space", "Home", "End", "PageUp", "PageDown", "ArrowUp", "ArrowLeft", "ArrowDown", "ArrowRight"],
  ["F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "F11", "F12"],
]);
appendKeyboardRows($("keyboard-keys"), keyboardRows);
shortcutKeys.forEach(([label, ...codes]) => {
  const button = document.createElement("button");
  button.type = "button";
  button.textContent = label;
  button.addEventListener("click", () => tap(codes));
  $("shortcuts").append(button);
});

$("pair-form").addEventListener("submit", async (event) => {
  event.preventDefault();
  await infoReady;
  if (session || reconnectTimer) return;
  if (linkedApp) return connect("");
  const rendezvous = hostInfo.rendezvous === true;
  const token = rendezvous ? pairCode.value.toUpperCase().replace(/[\s-]/g, "") : pairCode.value.trim();
  const valid = rendezvous ? /^[A-Z0-9]{12}$/.test(token) : /^[A-Za-z0-9_-]{32}$/.test(token);
  if (!valid) {
    setStatus("error", rendezvous ? "请输入主机上的 12 位一次性配对码。" : "请粘贴主机窗口显示的 32 位配对码。");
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
    if (s.control?.readyState === "open") s.control.send("bye");
  } catch {
    // Closing the peer also tells the host to release held input.
  }
  closeSession(s, "已断开。");
});
video.addEventListener("playing", () => {
  if (!session?.videoTrack || session.desktopState === "protected" || session.videoUnavailable) return;
  clearTimeout(session?.videoTimer);
  if (!session?.awaitingDesktopFrame) {
    videoEmpty.hidden = true;
    updateSessionTools();
    updateScreen();
  }
});
video.addEventListener("timeupdate", () => {
  const s = session;
  if (s?.awaitingDesktopFrame && video.currentTime > s.desktopResumeTime) showRecoveredVideo(s);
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
const sensitivityStorageKey = "remote-input.sensitivity.v1";

function readSavedSensitivity() {
  try {
    const raw = Number(localStorage.getItem(sensitivityStorageKey));
    if (Number.isFinite(raw) && raw > 0) return RemoteInputGuard.clampSensitivity(raw);
  } catch {}
  return 1;
}

function applySensitivity(raw, persist = true) {
  const value = RemoteInputGuard.clampSensitivity(raw);
  const label = value.toFixed(2) + "×";
  for (const id of ["sensitivity", "menu-sensitivity"]) {
    const slider = $(id);
    if (slider && slider.valueAsNumber !== value) slider.value = String(value);
  }
  for (const id of ["sensitivity-value", "menu-sensitivity-value"]) {
    const output = $(id);
    if (output) output.textContent = label;
  }
  if (persist) {
    try { localStorage.setItem(sensitivityStorageKey, String(value)); } catch {}
  }
  return value;
}

for (const id of ["sensitivity", "menu-sensitivity"]) {
  $(id)?.addEventListener("input", (event) => {
    applySensitivity(event.target.valueAsNumber, true);
  });
}
applySensitivity(readSavedSensitivity(), false);

const reticleStorageKey = "remote-input.reticle.v1";

function readSavedReticle() {
  try {
    return RemoteInputGuard.parseReticlePreference(localStorage.getItem(reticleStorageKey));
  } catch {
    return true;
  }
}

let reticleVisible = readSavedReticle();

function applyReticle(visible, persist = true) {
  reticleVisible = Boolean(visible);
  screenInput.dataset.reticle = String(reticleVisible);
  const toggle = $("reticle-toggle");
  if (toggle) {
    toggle.setAttribute("aria-pressed", String(reticleVisible));
    toggle.textContent = reticleVisible ? "锁视角中心准星：显示" : "锁视角中心准星：隐藏";
  }
  if (persist) {
    try { localStorage.setItem(reticleStorageKey, String(reticleVisible)); } catch {}
  }
  return reticleVisible;
}

$("reticle-toggle")?.addEventListener("click", () => {
  applyReticle(!reticleVisible, true);
});
applyReticle(reticleVisible, false);

function resetImeBuffer() {
  if (!imeInput) return;
  imeInput.value = RemoteInputGuard.IME_SENTINEL;
  try { imeInput.setSelectionRange(1, 1); } catch {}
}

function openImeBar() {
  if (!active() || !imeBar || !imeInput) return;
  if (locked) document.exitPointerLock();
  hideTextEntry(true);
  imeBar.hidden = false;
  for (const toggle of imeToggles) {
    if (toggle) toggle.setAttribute("aria-expanded", "true");
  }
  imeComposing = false;
  if (imeStatus) imeStatus.textContent = "中文选词后自动发送，退格与回车实时同步。";
  resetImeBuffer();
  imeInput.focus();
  try { imeInput.setSelectionRange(1, 1); } catch {}
}

function closeImeBar() {
  if (!imeBar || !imeInput) return;
  imeComposing = false;
  imeInput.blur();
  imeInput.value = "";
  imeBar.hidden = true;
  for (const toggle of imeToggles) {
    if (toggle) toggle.setAttribute("aria-expanded", "false");
  }
}

function sendImeText(text) {
  if (!active() || !text) return;
  const chars = Array.from(text.replace(/\r\n?/g, "\n"));
  const s = session;
  for (let i = 0; i < chars.length; i += 64) {
    const chunk = chars.slice(i, i + 64).join("");
    let packets;
    try { packets = encodeDraft(chunk); }
    catch { continue; }
    for (const packet of packets) {
      if (!sendControl(s, packet)) return;
    }
  }
  if (imeStatus) {
    const preview = text.length > 18 ? text.slice(0, 18) + "…" : text;
    imeStatus.textContent = "已发送：" + preview;
  }
}

for (const toggle of imeToggles) {
  toggle?.addEventListener("click", () => {
    if (!active()) return;
    if (imeBar.hidden) openImeBar();
    else closeImeBar();
  });
}
$("ime-close")?.addEventListener("click", () => closeImeBar());
imeInput?.addEventListener("focus", () => {
  if (!imeComposing && imeInput.value === "") resetImeBuffer();
});
imeInput?.addEventListener("compositionstart", () => {
  imeComposing = true;
});
imeInput?.addEventListener("compositionend", () => {
  imeComposing = false;
  const parsed = RemoteInputGuard.parseImeInput(imeInput.value, "insertCompositionText");
  resetImeBuffer();
  if (!active()) return;
  if (parsed.action === "text") sendImeText(parsed.text);
  else if (parsed.action === "enter") tap(["Enter"]);
});
imeInput?.addEventListener("beforeinput", (event) => {
  if (imeComposing || event.isComposing) return;
  if (event.inputType === "insertLineBreak" || event.inputType === "insertParagraph") {
    event.preventDefault();
    if (active()) tap(["Enter"]);
    resetImeBuffer();
  }
});
imeInput?.addEventListener("keydown", (event) => {
  if (imeComposing || event.isComposing) return;
  if (event.key === "Backspace") {
    if (imeInput.value === RemoteInputGuard.IME_SENTINEL || imeInput.value === "") {
      event.preventDefault();
      if (active()) tap(["Backspace"]);
      resetImeBuffer();
    }
    return;
  }
  if (event.key === "Enter") {
    event.preventDefault();
    const parsed = RemoteInputGuard.parseImeInput(imeInput.value);
    resetImeBuffer();
    if (active()) {
      if (parsed.action === "text") sendImeText(parsed.text);
      tap(["Enter"]);
    }
    return;
  }
  if (event.key === "Escape") {
    event.preventDefault();
    closeImeBar();
  }
});
imeInput?.addEventListener("input", (event) => {
  if (imeComposing || event.isComposing) return;
  const parsed = RemoteInputGuard.parseImeInput(imeInput.value, event.inputType);
  resetImeBuffer();
  if (!active()) return;
  if (parsed.action === "backspace") tap(["Backspace"]);
  else if (parsed.action === "enter") tap(["Enter"]);
  else if (parsed.action === "text") sendImeText(parsed.text);
});

function hideTextEntry(discard = false) {
  composingText = false;
  textDraft.blur();
  if (discard) textDraft.value = "";
  textForm.hidden = true;
  $("text-toggle").setAttribute("aria-expanded", "false");
  textStatus.textContent = "";
}

function encodeDraft(value) {
  if (value.length > 160) throw new Error("内容较长，请分段发送。");
  const packets = [];
  let text = [];
  function flush() {
    if (!text.length) return;
    const bytes = frame(8, 2 + text.length);
    bytes.set(text, 2);
    packets.push(bytes);
    text = [];
  }
  for (const character of value.replace(/\r\n?/g, "\n")) {
    if (character === "\n" || character === "\t") {
      flush();
      const code = character === "\n" ? "Enter" : "Tab";
      packets.push(keyPacket(code, true), keyPacket(code, false));
    } else {
      const codepoint = character.codePointAt(0);
      if (codepoint < 32 || (codepoint >= 127 && codepoint <= 159)) {
        throw new Error("文字中有无法发送的控制字符。");
      }
      const bytes = encoder.encode(character);
      if (text.length + bytes.length > 16) flush();
      text.push(...bytes);
    }
  }
  flush();
  if (packets.length > 32) throw new Error("内容较长，请分段发送。");
  return packets;
}

$("text-toggle").addEventListener("click", () => {
  if (!active()) return;
  if (locked) document.exitPointerLock();
  closeImeBar();
  if (owners.size || lookContact || screenContact) resetInput(session);
  $("keyboard-close").click();
  textForm.hidden = false;
  $("text-toggle").setAttribute("aria-expanded", "true");
  textStatus.textContent = "";
  textDraft.focus();
});
$("text-close").addEventListener("click", () => hideTextEntry());
textDraft.addEventListener("compositionstart", () => { composingText = true; });
textDraft.addEventListener("compositionend", () => { composingText = false; });
textDraft.addEventListener("keydown", (event) => {
  if (event.key === "Enter" && (event.ctrlKey || event.metaKey) && !event.isComposing) {
    event.preventDefault();
    textForm.requestSubmit();
  }
});
textForm.addEventListener("submit", (event) => {
  event.preventDefault();
  if (!active()) return;
  if (composingText) {
    textStatus.textContent = "请先选定输入法里的文字。";
    return;
  }
  if (owners.size) {
    resetInput(session);
    textStatus.textContent = "已请求释放按键，请再点一次发送。";
    return;
  }
  let packets;
  try { packets = encodeDraft(textDraft.value); }
  catch (error) {
    textStatus.textContent = error.message;
    return;
  }
  if (!packets.length) return;
  const s = session;
  for (const packet of packets) if (!sendControl(s, packet)) return;
  textDraft.value = "";
  textStatus.textContent = "已发送";
});

function releaseLookContact() {
  if (!lookContact) return;
  lookContact.surface.classList.remove("held");
  lookContact = undefined;
}

function releaseScreenContact(event) {
  if (!screenContact) return;
  const contact = screenContact;
  screenContact = undefined;
  screenInput.classList.remove("held");
  marker.hidden = true;
  const point = event?.type === "pointerup" ? screenPoint(event, true) ?? contact.point : contact.point;
  release(contact.identity, contact.id, point);
}

function releaseWheelContact() {
  if (!wheelContact) return;
  const contact = wheelContact;
  wheelContact = undefined;
  resetWheelVisual(contact.element);
  for (const code of contact.keys) {
    release("k:" + code, contact.source);
  }
}

function updateWheelFromEvent(event) {
  if (!wheelContact) return;
  const contact = wheelContact;
  const state = RemoteInputGuard.computeWheelState(
    event.clientX - contact.cx,
    event.clientY - contact.cy,
    contact.radius,
  );
  contact.lastAt = performance.now();
  const knob = contact.element.querySelector(".move-wheel-knob");
  if (knob) {
    knob.style.transform = `translate(${state.knobX.toFixed(1)}px, ${state.knobY.toFixed(1)}px)`;
  }
  for (const code of wheelCodes) {
    const wanted = state.keys[code];
    const dir = contact.element.querySelector(`.wheel-dir[data-dir="${code}"]`);
    if (dir) dir.classList.toggle("active", wanted);
    if (wanted && !contact.keys.has(code)) {
      if (hold("k:" + code, contact.source)) contact.keys.add(code);
    } else if (!wanted && contact.keys.has(code)) {
      contact.keys.delete(code);
      release("k:" + code, contact.source);
    }
  }
}

function cancelPendingKeyboardTouch(pointerId) {
  const pending = pendingKeyboardTouches.get(pointerId);
  if (!pending) return null;
  clearTimeout(pending.timer);
  pendingKeyboardTouches.delete(pointerId);
  return pending;
}

function releaseContactButton(pointerId) {
  const entry = contactButtons.get(pointerId);
  if (!entry) return;
  contactButtons.delete(pointerId);
  release(entry.identity, pointerId);
}

function flashButton(button) {
  if (!button) return;
  button.classList.add("held");
  setTimeout(() => {
    if (!button.dataset.key || !owners.get("k:" + button.dataset.key)?.size) {
      button.classList.remove("held");
    }
  }, 130);
}

function trackSurfaceTouchDown(event, surface) {
  if (event.pointerType !== "touch") return false;
  const now = performance.now();
  for (const [id, entry] of [...surfaceTouches.entries()]) {
    if (now - entry.lastAt > 4000) surfaceTouches.delete(id);
  }
  surfaceTouches.set(event.pointerId, {
    id: event.pointerId,
    surface,
    x: event.clientX,
    y: event.clientY,
    lastAt: now,
  });
  const onSurface = Array.from(surfaceTouches.values()).filter((entry) => entry.surface === surface);
  if (onSurface.length < 2) return false;
  if (screenContact) releaseScreenContact();
  if (lookContact) releaseLookContact();
  xPending = 0;
  yPending = 0;
  positionPending = undefined;
  event.preventDefault();
  capturePointer(surface, event.pointerId);
  if (!twoFingerScroll || twoFingerScroll.surface !== surface) {
    const [p1, p2] = onSurface;
    twoFingerScroll = {
      surface,
      ids: [p1.id, p2.id],
      lastMidY: (p1.y + p2.y) / 2,
      remainderY: 0,
    };
  }
  return true;
}

function handleSurfaceTouchMove(event) {
  const tracked = surfaceTouches.get(event.pointerId);
  if (!tracked) return false;
  tracked.x = event.clientX;
  tracked.y = event.clientY;
  tracked.lastAt = performance.now();
  if (!twoFingerScroll || !twoFingerScroll.ids.includes(event.pointerId)) return false;
  if (!active() || locked) {
    twoFingerScroll = undefined;
    return true;
  }
  const p1 = surfaceTouches.get(twoFingerScroll.ids[0]);
  const p2 = surfaceTouches.get(twoFingerScroll.ids[1]);
  if (!p1 || !p2) {
    twoFingerScroll = undefined;
    return true;
  }
  const midY = (p1.y + p2.y) / 2;
  const dy = midY - twoFingerScroll.lastMidY;
  twoFingerScroll.lastMidY = midY;
  const step = RemoteInputGuard.computeTwoFingerWheelDelta(dy, twoFingerScroll.remainderY);
  twoFingerScroll.remainderY = step.remainder;
  if (step.delta !== 0) queueWheel(0, step.delta);
  return true;
}

function releaseSurfaceTouch(pointerId) {
  surfaceTouches.delete(pointerId);
  if (twoFingerScroll?.ids.includes(pointerId)) {
    twoFingerScroll = undefined;
  }
}

document.addEventListener("pointerdown", (event) => {
  const wheel = event.target.closest?.("[data-wheel='wasd']");
  if (wheel) {
    if (!active() || locked || (event.button !== 0 && event.pointerType !== "touch")) return;
    if (wheelContact && RemoteInputGuard.isContactOrphaned(wheelContact, event, performance.now())) {
      releaseWheelContact();
    }
    if (wheelContact) return;
    event.preventDefault();
    finishPointer(event);
    const rect = wheel.getBoundingClientRect();
    const radius = Math.max(16, Math.min(rect.width, rect.height) * 0.36);
    capturePointer(wheel, event.pointerId);
    wheelContact = {
      id: event.pointerId,
      element: wheel,
      pointerType: event.pointerType,
      kind: "wheel",
      source: "wheel:" + event.pointerId,
      cx: rect.left + rect.width / 2,
      cy: rect.top + rect.height / 2,
      radius,
      lastAt: performance.now(),
      keys: new Set(),
    };
    wheel.classList.add("held");
    updateWheelFromEvent(event);
    return;
  }
  const scrollBtn = event.target.closest?.("[data-scroll]");
  if (scrollBtn) {
    if (!active() || (event.button !== 0 && event.pointerType !== "touch")) return;
    event.preventDefault();
    finishPointer(event);
    startScrollHold(scrollBtn, event.pointerId, event.pointerType);
    return;
  }
  const button = event.target.closest?.("[data-key], [data-button]");
  if (!active() || !button || (event.button !== 0 && event.pointerType !== "touch")) return;
  if (button.dataset.modifierKey && modifierLatch.enabled) return;
  if (button.dataset.secondaryCodes) {
    cancelPendingKeyboardTouch(event.pointerId);
    const primaryCode = button.dataset.key;
    const secondaryCodes = button.dataset.secondaryCodes.split(",");
    const pointerId = event.pointerId;
    const pending = {
      pointerId,
      kind: "mobile-secondary",
      primaryCode,
      secondaryCodes,
      element: button,
      startX: event.clientX,
      startY: event.clientY,
      firedSecondary: false,
      timer: setTimeout(() => {
        if (pendingKeyboardTouches.get(pointerId) !== pending) return;
        pending.firedSecondary = true;
        pendingKeyboardTouches.delete(pointerId);
        if (!active() || !button.isConnected || button.closest("[hidden]")) return;
        flashButton(button);
        tap(secondaryCodes);
      }, 300),
    };
    pendingKeyboardTouches.set(pointerId, pending);
    return;
  }
  // On touchscreens, allow vertical scrolling over the expanded keyboard panel
  // without blocking the browser gesture or firing accidental keystrokes.
  if (event.pointerType === "touch" && button.closest("#keyboard-panel")) {
    cancelPendingKeyboardTouch(event.pointerId);
    const identity = identityFor(button);
    const pointerId = event.pointerId;
    const pending = {
      pointerId,
      kind: "kb-hold",
      identity,
      element: button,
      startX: event.clientX,
      startY: event.clientY,
      timer: setTimeout(() => {
        if (pendingKeyboardTouches.get(pointerId) !== pending) return;
        pendingKeyboardTouches.delete(pointerId);
        if (!active() || !button.isConnected || button.closest("[hidden]")) return;
        if (hold(identity, pointerId)) {
          contactButtons.set(pointerId, {identity, element: button, pointerType: "touch"});
        }
      }, 120),
    };
    pendingKeyboardTouches.set(pointerId, pending);
    return;
  }
  event.preventDefault();
  // Release any orphaned state for this pointerId before binding a new button.
  finishPointer(event);
  const identity = identityFor(button);
  if (!hold(identity, event.pointerId)) return;
  capturePointer(button, event.pointerId);
  contactButtons.set(event.pointerId, {identity, element: button, pointerType: event.pointerType});
});
function finishPointer(event) {
  releaseSurfaceTouch(event.pointerId);
  if (event.pointerId === scrollHold?.pointerId) {
    stopScrollHold(event.pointerId);
  }
  if (event.pointerId === lookContact?.id) {
    releaseLookContact();
  }
  if (event.pointerId === screenContact?.id) {
    releaseScreenContact(event);
  }
  if (event.pointerId === wheelContact?.id) {
    releaseWheelContact();
  }
  const pending = cancelPendingKeyboardTouch(event.pointerId);
  if (pending && event.type === "pointerup" && active() &&
      RemoteInputGuard.isTapWithinThreshold(pending.startX, pending.startY, event.clientX, event.clientY)) {
    if (pending.kind === "mobile-secondary") {
      if (!pending.firedSecondary) {
        flashButton(pending.element);
        tap([pending.primaryCode]);
      }
    } else {
      const source = Symbol("kb-tap");
      if (hold(pending.identity, source)) release(pending.identity, source);
    }
  }
  releaseContactButton(event.pointerId);
}
for (const name of ["pointerup", "pointercancel"]) {
  window.addEventListener(name, finishPointer, true);
}
document.addEventListener("lostpointercapture", finishPointer);
document.addEventListener("click", (event) => {
  const layerBtn = event.target.closest?.("[data-mobile-layer]");
  if (layerBtn) {
    renderMobileKeyboard(layerBtn.dataset.mobileLayer);
    return;
  }
  const imeActionBtn = event.target.closest?.("[data-mobile-action='ime']");
  if (imeActionBtn) {
    if (active()) {
      flashButton(imeActionBtn);
      tap(["ShiftLeft"]);
    }
    return;
  }
  const tapBtn = event.target.closest?.("[data-tap-codes]");
  if (tapBtn) {
    if (active()) {
      flashButton(tapBtn);
      tap(tapBtn.dataset.tapCodes.split(","));
    }
    return;
  }
  const scrollBtn = event.target.closest?.("[data-scroll]");
  if (scrollBtn && event.detail === 0) {
    const delta = RemoteInputGuard.scrollButtonDelta(scrollBtn.dataset.scroll);
    if (delta && active()) queueWheel(0, delta);
    return;
  }
  const button = event.target.closest?.("[data-key], [data-button]");
  if (!active() || !button) return;
  if (button.dataset.modifierKey && modifierLatch.enabled) {
    toggleModifierLatchKey(button.dataset.key);
    return;
  }
  if (event.detail === 0) {
    const identity = identityFor(button);
    hold(identity, button);
    release(identity, button);
  }
});

function capturePointer(surface, id) {
  // Some embedded browsers reject capture for an otherwise valid touch.
  // Window-level release handling still applies in that case.
  try { surface.setPointerCapture(id); } catch {}
}

function clearOrphanedContacts(event) {
  const now = performance.now();
  if (lookContact && RemoteInputGuard.isContactOrphaned(lookContact, event, now)) {
    releaseLookContact();
  }
  if (screenContact && RemoteInputGuard.isContactOrphaned(screenContact, event, now)) {
    releaseScreenContact();
  }
}

function startLook(event, surface) {
  if (!active() || locked || (event.button !== 0 && event.pointerType !== "touch")) return;
  if (trackSurfaceTouchDown(event, surface)) return;
  clearOrphanedContacts(event);
  if (lookContact || screenContact || twoFingerScroll) return;
  event.preventDefault();
  capturePointer(surface, event.pointerId);
  positionPending = undefined;
  lookContact = {
    id: event.pointerId, x: event.clientX, y: event.clientY,
    surface, pointerType: event.pointerType, kind: "look", lastAt: performance.now(),
  };
  surface.classList.add("held");
}

look.addEventListener("pointerdown", (event) => startLook(event, look));
document.addEventListener("pointermove", (event) => {
  const pending = pendingKeyboardTouches.get(event.pointerId);
  if (pending && !RemoteInputGuard.isTapWithinThreshold(pending.startX, pending.startY, event.clientX, event.clientY)) {
    cancelPendingKeyboardTouch(event.pointerId);
  }
  if (handleSurfaceTouchMove(event)) return;
  if (RemoteInputGuard.isMouseButtonsReleased(event)) {
    if (event.pointerId === lookContact?.id || event.pointerId === screenContact?.id ||
        event.pointerId === wheelContact?.id || event.pointerId === scrollHold?.pointerId ||
        contactButtons.has(event.pointerId)) {
      finishPointer(event);
      return;
    }
  }
  if (event.pointerId === wheelContact?.id) {
    if (!active() || locked) {
      releaseWheelContact();
      return;
    }
    updateWheelFromEvent(event);
    return;
  }
  if (event.pointerId !== lookContact?.id) return;
  if (!active()) {
    releaseLookContact();
    return;
  }
  const delta = RemoteInputGuard.filterRelativeDelta(event.clientX - lookContact.x, event.clientY - lookContact.y);
  lookContact.x = event.clientX;
  lookContact.y = event.clientY;
  lookContact.lastAt = performance.now();
  if (delta) addMotion(delta.dx, delta.dy);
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
  if (screenInput.dataset.enabled !== "true" || !active() || locked) return;
  if (screenMode === "look") {
    startLook(event, screenInput);
    return;
  }
  if (trackSurfaceTouchDown(event, screenInput)) return;
  clearOrphanedContacts(event);
  if (screenContact || lookContact || twoFingerScroll) return;
  const point = screenPoint(event);
  if (!point) return;
  const button = event.pointerType === "touch" ? 0 : event.button;
  if (button < 0 || button > 4) return;
  event.preventDefault();
  const identity = "b:" + button;
  if (!hold(identity, event.pointerId, point)) return;
  capturePointer(screenInput, event.pointerId);
  screenContact = {
    id: event.pointerId, identity, point,
    pointerType: event.pointerType, kind: "screen", lastAt: performance.now(),
  };
  screenInput.classList.add("held");
  showContact(point);
});
document.addEventListener("pointermove", (event) => {
  if (event.pointerId !== screenContact?.id) return;
  if (!active() || locked || screenMode !== "touch" || RemoteInputGuard.isMouseButtonsReleased(event)) {
    releaseScreenContact(event);
    return;
  }
  const point = screenPoint(event, true);
  if (!point) return;
  screenContact.point = point;
  screenContact.lastAt = performance.now();
  showContact(point);
  queuePosition(point);
});
screenInput.addEventListener("pointermove", (event) => {
  if (screenInput.dataset.enabled !== "true" || !active() || locked || screenMode !== "touch" ||
      screenContact || lookContact || event.pointerType !== "mouse") return;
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
  const target = videoAvailable() || $("console").dataset.directAim === "true" ? screenInput : look;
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
  if (locked) lockedAt = performance.now();
  if (locked && !session) {
    document.exitPointerLock();
    return;
  }
  look.dataset.locked = String(document.pointerLockElement === look);
  screenInput.dataset.locked = String(document.pointerLockElement === screenInput);
  $("pointer-lock").setAttribute("aria-pressed", String(locked));
  $("pointer-lock").textContent = locked ? "解除锁定" : "锁定鼠标";
  updateLookHint();
  if (wasLocked && !locked && session) resetInput(session);
});
document.addEventListener("mousemove", (event) => {
  if (!locked) return;
  if (![look, screenInput].includes(document.pointerLockElement)) {
    locked = false;
    if (session) resetInput(session);
    return;
  }
  const heldButtons = [];
  for (let btn = 0; btn <= 4; btn++) {
    if (owners.get("b:" + btn)?.has("physical-mouse")) heldButtons.push(btn);
  }
  if (heldButtons.length) {
    for (const btn of RemoteInputGuard.releasedPhysicalButtons(event.buttons, heldButtons)) {
      release("b:" + btn, "physical-mouse");
    }
  }
  const delta = RemoteInputGuard.filterLockedDelta(event.movementX, event.movementY, performance.now() - lockedAt);
  if (delta) addMotion(delta.dx, delta.dy);
});
document.addEventListener("mousedown", (event) => {
  if (!active() || !locked || event.button < 0 || event.button > 4) return;
  event.preventDefault();
  hold("b:" + event.button, "physical-mouse");
});
document.addEventListener("mouseup", (event) => {
  release("b:" + event.button, "physical-mouse");
});
function flushWheel() {
  wheelFrame = 0;
  if (!active()) {
    wheelX = 0;
    wheelY = 0;
    return;
  }
  const dx = Math.max(-maxDelta, Math.min(maxDelta, Math.round(wheelX)));
  const dy = Math.max(-maxDelta, Math.min(maxDelta, Math.round(wheelY)));
  wheelX = 0;
  wheelY = 0;
  if (!dx && !dy) return;
  const bytes = frame(5, 10);
  const data = new DataView(bytes.buffer);
  data.setInt32(2, dx, true);
  data.setInt32(6, dy, true);
  sendControl(session, bytes);
}
function queueWheel(dx, dy) {
  if (!active()) return;
  if (Number.isFinite(dx) && dx !== 0) {
    wheelX = Math.max(-maxDelta, Math.min(maxDelta, wheelX + dx));
  }
  if (Number.isFinite(dy) && dy !== 0) {
    wheelY = Math.max(-maxDelta, Math.min(maxDelta, wheelY + dy));
  }
  if ((wheelX !== 0 || wheelY !== 0) && !wheelFrame) {
    wheelFrame = requestAnimationFrame(flushWheel);
  }
}
function scrollMouse(event) {
  if (!active()) return;
  event.preventDefault();
  const mode = event.deltaMode;
  const scale = mode === 1 ? 40 : mode === 2 ? 120 : 1;
  queueWheel(
    Number.isFinite(event.deltaX) ? event.deltaX * scale : 0,
    Number.isFinite(event.deltaY) ? -event.deltaY * scale : 0,
  );
}
for (const surface of [look, screenInput]) {
  surface.addEventListener("contextmenu", (event) => event.preventDefault());
  surface.addEventListener("wheel", scrollMouse, {passive: false});
}

document.addEventListener("keydown", (event) => {
  if (!active() || !keyBytes.has(event.code) || event.isComposing || event.target === textDraft || event.target === imeInput) return;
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
  stopScrollHold();
  surfaceTouches.clear();
  twoFingerScroll = undefined;
  if (session?.ready && (owners.size || lookContact || screenContact || wheelContact || locked || modifierLatch.enabled)) {
    resetInput(session);
  } else if (modifierLatch.enabled) {
    setModifierLatchMode(false);
  }
});
document.addEventListener("fullscreenchange", () => {
  stopScrollHold();
  surfaceTouches.clear();
  twoFingerScroll = undefined;
  if (lookContact || screenContact || wheelContact) {
    releaseLookContact();
    releaseScreenContact();
    releaseWheelContact();
  }
});
window.addEventListener("orientationchange", () => {
  stopScrollHold();
  surfaceTouches.clear();
  twoFingerScroll = undefined;
  if (session?.ready && (owners.size || lookContact || screenContact || wheelContact || modifierLatch.enabled)) resetInput(session);
  else {
    releaseLookContact();
    releaseScreenContact();
    releaseWheelContact();
    if (modifierLatch.enabled) setModifierLatchMode(false);
  }
});
window.addEventListener("contextmenu", (event) => {
  if (look.contains(event.target) || screenInput.contains(event.target)) return;
  if (session?.ready && (owners.size || lookContact || screenContact || wheelContact)) resetInput(session);
});
document.addEventListener("visibilitychange", () => {
  if (!document.hidden && reconnectOnReturn && !session && !reconnectTimer) {
    connect("");
    return;
  }
  const s = session;
  if (document.hidden) {
    stopScrollHold();
    surfaceTouches.clear();
    twoFingerScroll = undefined;
    if (modifierLatch.enabled && !s?.epoch) setModifierLatchMode(false);
  }
  if (!s?.epoch) return;
  if (document.hidden) resetInput(s);
  else heartbeat(s);
});
window.addEventListener("pagehide", () => {
  clearTimeout(reconnectTimer);
  if (session) closeSession(session, "已离开控制页面。");
});
setStatus("idle", "等待配对");
if (linkedApp) {
  $("pair-help").textContent = "使用这台手机已保存的授权";
  pairCode.required = false;
  pairCode.disabled = true;
  pairCode.placeholder = "已保存的设备";
  connect("");
}
const infoReady = linkedApp ? Promise.resolve() : fetch("/api/info", {cache: "no-store"})
  .then((response) => response.ok ? response.json() : {})
  .then((info) => {
    hostInfo = info;
    updateVideoMode(info);
    if (info.rendezvous) $("pair-help").textContent = "输入 Windows 主机显示的一次性配对码。";
    if (info.video === false) showVideoPlaceholder("主机已关闭视频，键鼠仍可用");
    if (session?.ready) readyStatus(session);
  })
  .catch(() => {});

window.addEventListener("beforeinstallprompt", (event) => {
  event.preventDefault();
  const install = $("install-app");
  install.hidden = false;
  install.onclick = async () => {
    install.hidden = true;
    await event.prompt();
  };
});
