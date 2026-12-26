"use strict";

$("pair-form").addEventListener("submit", async (event) => {
  event.preventDefault();
  if (!await infoReady) {
    infoReady = loadHostInfo();
    if (!await infoReady) return;
  }
  if (session || reconnectTimer) return;
  if (linkedApp) return connect("");
  const rendezvous = hostInfo.rendezvous === true;
  const token = rendezvous ? pairCode.value.toUpperCase().replace(/[\s-]/g, "") : pairCode.value.trim();
  const valid = rendezvous ? /^[A-Z0-9]{12}$/.test(token) : /^[A-Za-z0-9_-]{32}$/.test(token);
  if (!valid) {
    showFailure({step: "code", rendezvous});
    setStatus("error", rendezvous ? uiText("请输入主机上的 12 位一次性配对码。") : uiText("请粘贴主机窗口显示的 32 位配对码。"));
    return;
  }
  connect(token).catch(() => setStatus("error", uiText("无法初始化 WebRTC 连接。")));
});
$("disconnect").addEventListener("click", () => {
  const s = session;
  if (!s) {
    clearTimeout(reconnectTimer);
    reconnectTimer = undefined;
    setStatus("idle", uiText("已断开。"));
    return;
  }
  try {
    if (s.control?.readyState === "open") s.control.send("bye");
  } catch {
    // Closing the peer also tells the host to release held input.
  }
  closeSession(s, uiText("已断开。"));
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
  showVideoPlaceholder(uiText("画面已暂停"), true);
  updateScreen();
});
video.addEventListener("error", () => {
  if (!session || !video.srcObject) return;
  if (screenContact || lookContact?.surface === screenInput) resetInput(session);
  showVideoPlaceholder(uiText("浏览器无法播放主机画面，可尝试重新播放"), true);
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
    toggle.textContent = reticleVisible ? uiText("锁视角中心准星：显示") : uiText("锁视角中心准星：隐藏");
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
  if (session) closeSession(session, uiText("已离开控制页面。"));
});
setStatus("idle", uiText("等待配对"));
if (linkedApp && new URLSearchParams(location.search).get("settings") === "1") {
  document.body.dataset.state = "settings";
} else if (linkedApp) {
  $("pair-help").textContent = uiText("使用这台手机已保存的授权");
  pairCode.required = false;
  pairCode.disabled = true;
  pairCode.placeholder = uiText("已保存的设备");
  connect("");
}
let infoReady = linkedApp ? Promise.resolve(true) : loadHostInfo();
async function loadHostInfo() {
  const abort = new AbortController();
  const timer = setTimeout(() => abort.abort(), 8000);
  // Leave the field enabled for Android temporary-code autofill during discovery.
  setStatus("idle", uiText("正在与 Windows 主机建立连接…"));
  try {
    const response = await fetch("/api/info", {cache: "no-store", signal: abort.signal});
    if (!response.ok) throw new Error();
    const info = await response.json();
    hostInfo = info;
    updateVideoMode(info);
    if (info.rendezvous) $("pair-help").textContent = uiText("输入 Windows 主机显示的一次性配对码。");
    if (info.video === false) showVideoPlaceholder(uiText("主机已关闭视频，键鼠仍可用"));
    setStatus("idle", uiText("等待配对"));
    return true;
  } catch {
    setStatus("error", uiText("无法访问主机，请重试。"));
    showFailure({step: "host"});
    return false;
  } finally {
    clearTimeout(timer);
  }
}

window.addEventListener("beforeinstallprompt", (event) => {
  event.preventDefault();
  const install = $("install-app");
  install.hidden = false;
  install.onclick = async () => {
    install.hidden = true;
    await event.prompt();
  };
});
