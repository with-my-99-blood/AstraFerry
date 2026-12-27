"use strict";

function showFailure(s) {
  const result = ConnectionCheck.describe(s, linkedApp, document.documentElement.lang === "en");
  $("failure-step").textContent = result.title;
  $("failure-hint").textContent = result.hint;
  $("failure-report").value = result.report;
  $("failure-copy").textContent = uiText("复制脱敏结果");
  $("failure-check").hidden = false;
}

$("failure-copy").addEventListener("click", async () => {
  const field = $("failure-report");
  const text = field.value;
  try {
    await navigator.clipboard.writeText(text);
    if (field.value === text) $("failure-copy").textContent = uiText("已复制诊断");
  } catch {
    if ($("failure-check").hidden || field.value !== text) return;
    field.focus();
    field.select();
    $("failure-copy").textContent = uiText("请长按复制");
  }
});

function closeSession(s, message, state = "idle") {
  if (session !== s) return;
  session = undefined;
  window.astraPad?.stop();
  window.astraGyro?.stop();
  performanceHud.hidden = true;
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
  showVideoPlaceholder(hostInfo.video === false ? uiText("主机已关闭视频，键鼠仍可用") : uiText("等待主机画面"));
  updateVideoMode(hostInfo);
  setStatus(state, message);
}

function loseConnection(s, message, retryable = true) {
  if (session !== s) return;
  reconnectOnReturn = linkedApp && document.hidden && retryable && s.everReady;
  const retry = !s.rendezvous && retryable && (linkedApp || s.everReady || s.attempt > 0) && s.attempt < 3 && !document.hidden;
  if (s.rendezvous && s.everReady) message = uiText("连接已断开，请用主机上的新配对码连接。");
  closeSession(s, message, "error");
  if (!retry) return showFailure(s);
  const attempt = s.attempt + 1;
  setStatus("connecting", uiText("连接中断 · 正在重连 ") + attempt + "/3");
  reconnectTimer = setTimeout(() => {
    reconnectTimer = undefined;
    connect(s.token, attempt).catch(() => setStatus("error", uiText("无法重新建立连接。")));
  }, attempt * 1500);
}

function showVideoPlaceholder(message, canPlay = false) {
  if (session?.desktopState === "protected") {
    message = session.windowsLocked ? uiText("电脑已锁定，请在电脑上解锁。此处无法输入 Windows PIN。") :
      uiText("Windows 正在保护登录或确认界面。返回普通桌面后自动恢复。");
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
    showVideoPlaceholder(uiText("主机已关闭视频"));
    return;
  }
  cancelDesktopFrame(s);
  s.awaitingDesktopFrame = true;
  s.desktopResumeTime = video.currentTime;
  showVideoPlaceholder(uiText("正在恢复桌面画面…"), Boolean(video.srcObject && video.paused));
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
    setStatus("connected", uiText("正在恢复控制…"));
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
  $("video-mode-status").textContent = info.video === false ? uiText("无画面") :
    info.testPattern ? uiText("彩色测试图") : info.video ? uiText("实时桌面") : uiText("等待画面");
  if (info?.version) {
    const buildEl = $("client-build");
    if (buildEl) buildEl.textContent = info.version;
  }
}

function playVideo(s) {
  if (session !== s || !video.srcObject) return;
  video.muted = true;
  video.play().catch(() => {
    if (session !== s) return;
    if (s.hostInfo.video !== false) {
      showVideoPlaceholder(uiText("浏览器暂停了自动播放"), true);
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
    featureStatus(uiText("点「开启手机声音」播放声音，画面可继续操作。"));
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
  if (info?.version) {
    const buildEl = $("client-build");
    if (buildEl) buildEl.textContent = info.version;
  }
  const target = $("video-target");
  target.hidden = !info?.videoWidth || !info?.video;
  if (!target.hidden) {
    const height = Math.floor(info.videoWidth * 9 / 32) * 2;
    const encoding = s.videoEncoder === "native_mf_hw" ? uiText("零拷贝显卡编码") :
      s.videoEncoder === "h264_nvenc" || s.videoEncoder === "h264_mf_hw" ? uiText("显卡编码") :
      s.videoEncoder === "native_mf_sw" ? uiText("原生软件编码") :
      s.videoEncoder === "libx264" || s.videoEncoder === "h264_mf_sw" ? uiText("软件编码") :
      s.videoEncoder === "libvpx" ? uiText("VP8 兼容") : uiText("准备编码");
    target.textContent = uiText("目标 ") + height + "p / " + info.videoFPS + uiText("帧 · ") + encoding;
  }
  const audio = $("audio-toggle");
  audio.hidden = !info?.audio;
  audio.disabled = !s?.audioTrack || s.audioUnavailable === true;
  audio.textContent = s?.audioEnabled ? uiText("关闭手机声音") : uiText("开启手机声音");
  audio.setAttribute("aria-pressed", String(Boolean(s?.audioEnabled)));
  const speakers = $("speaker-mute-toggle");
  speakers.hidden = !info?.speakerMute;
  speakers.disabled = Boolean(s?.speakerMutePending) || s?.control?.readyState !== "open";
  speakers.textContent = s?.speakerMutePending ? uiText("正在切换电脑声音…") :
    s?.speakerMuted ? uiText("恢复电脑原来声音") : uiText("静音电脑扬声器");
  speakers.setAttribute("aria-pressed", String(Boolean(s?.speakerMuted)));
  const privacy = $("privacy-toggle");
  privacy.hidden = !info?.privacy;
  privacy.disabled = Boolean(s?.privacyPending) || (!s?.privacyOn && (!active() || !videoAvailable()));
  privacy.textContent = s?.privacyPending ? uiText("正在切换隐私屏…") :
    s?.privacyOn ? uiText("关闭电脑隐私屏") :
    s?.confirming === "privacy" ? uiText("确认开启") : info?.virtualScreen ? uiText("仅使用虚拟显示器") : uiText("开启电脑黑屏");
  privacy.setAttribute("aria-pressed", String(Boolean(s?.privacyOn)));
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
      "powerEfficientDecoder", "freezeCount"];
    const incoming = rows.filter(item => item.type === "inbound-rtp").map(item => {
      const result = Object.fromEntries(fields.filter(key => item[key] !== undefined).map(key => [key, item[key]]));
      result.codec = report.get(item.codecId)?.mimeType;
      return result;
    });
    const transport = rows.find(item => item.type === "transport" && item.selectedCandidatePairId);
    const pair = report.get(transport?.selectedCandidatePairId);
    const version = document.querySelector(".client-build")?.textContent.trim() || "unknown";
    const diagnostic = JSON.stringify({version, client: linkedApp ? "Android" : "Web",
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
      if (session === s) featureStatus(uiText("诊断已复制，可直接粘贴分享。"));
    } catch {
      if (session !== s) return;
      draft.hidden = false;
      draft.focus();
      draft.select();
      featureStatus(uiText("请长按下方诊断信息复制。"));
    }
  } catch {
    if (session === s) featureStatus(uiText("连接诊断暂不可用，请稍后重试。"));
  }
});
$("audio-toggle").addEventListener("click", () => {
  const s = session;
  if (!s?.audioTrack || s.audioUnavailable) return;
  s.audioEnabled = !s.audioEnabled;
  remoteAudio.muted = !s.audioEnabled;
  featureStatus(s.audioEnabled ? uiText("正在播放主机声音。") : uiText("手机声音已关闭。"));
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
    featureStatus(s.hostInfo.virtualScreen
      ? uiText("停用实体屏，可能影响多屏窗口布局或独占全屏游戏。锁屏时可在手机点「恢复实体屏」，断线后自动恢复。")
      : s.hostInfo.systemDesktop
        ? uiText("覆盖全部电脑屏幕并隐藏本地鼠标，不改变分辨率与多屏布局，锁屏与 UAC 期间保持黑屏。电脑按 Esc 可退出。")
        : uiText("覆盖全部电脑屏幕并隐藏本地鼠标，不改变分辨率与多屏布局。电脑按 Esc 可退出。"));
    updateSessionTools();
    return;
  }
  s.confirming = undefined;
  if (sendControl(s, s.privacyOn ? "privacy-off" : "privacy-on")) {
    s.privacyPending = true;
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
    const timer = setTimeout(() => finish(new Error(uiText("收集连接地址超时。"))), timeout);
    const check = () => {
      if (pc.iceGatheringState === "complete") finish();
    };
    const abort = () => finish(new Error(uiText("连接已取消。")));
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
  s.offerStatus = response.status;
  if (response.status === 429) throw new Error(uiText("配对尝试过于频繁，请稍后再试。"));
  if ([400, 401, 404, 409, 410].includes(response.status)) {
    throw new Error(uiText("配对码无效、已使用或过期，请查看主机上的新码。"));
  }
  if (!response.ok) throw new Error(uiText("配对服务暂不可用。"));
  return response.json();
}

async function connect(token, attempt = 0) {
  if (session) return;
  reconnectOnReturn = false;
  if (!window.RTCPeerConnection) {
    showFailure({step: "browser"});
    setStatus("error", uiText("当前浏览器不支持 WebRTC。"));
    return;
  }
  const rendezvous = hostInfo.rendezvous === true;
  const s = {
    token, attempt, rendezvous, step: rendezvous ? "claim" : "host", abort: new AbortController(), epoch: 0, seq: 0,
    ready: false, everReady: false, transportInterrupted: false,
    desktopState: "available", awaitingDesktopFrame: false,
    pongAt: performance.now(), tickAt: 0, resetAt: 0, resetSentAt: 0,
  };
  session = s;
  setStatus("connecting", attempt ? uiText("正在重连 ") + attempt + "/3" : uiText("正在与 Windows 主机建立连接…"));
  s.connectTimer = setTimeout(() => loseConnection(s, rendezvous ?
    uiText("连接超时，请检查主机和配对服务。") : uiText("连接超时，请确认两台设备在同一网络。")), rendezvous ? 48000 : linkedApp ? 24000 : 15000);

  try {
    if (linkedApp) {
      const probe = await fetch("/api/info?retry=" + Number(attempt > 0), {cache: "no-store", signal: s.abort.signal});
      s.offerStatus = probe.status;
      if (session !== s) return;
      if (probe.status === 401) throw new Error(uiText("配对邀请已失效，请在电脑上重新添加手机。"));
      if (!probe.ok) {
        const reasons = {
          403: uiText("电脑拒绝了当前网络的访问，请确认手机和电脑已加入同一局域网或组网。"),
          495: uiText("电脑身份或安全连接验证失败，请确认电脑正确，再用「添加手机」重新扫码。"),
          504: uiText("手机连接电脑超时。请检查两端组网状态和 Windows 防火墙，手机服务使用主机端口加 1。"),
          521: uiText("无法连到手机配对服务，请确认电脑显示「等待连接」，并检查主机端口加 1 是否可达。"),
          507: uiText("手机未能保存授权。请解锁手机并在电脑端重新添加手机。"),
        };
        throw new Error(reasons[probe.status] || uiText("手机与电脑通信失败，请检查网络，配对时保持二维码窗口打开。"));
      }
      const verified = await probe.json();
      if (session !== s) return;
      hostInfo = verified;
      s.route = hostInfo.route;
    }
    const claim = rendezvous ? await claimInvite(s) : null;
    if (session !== s) return;
    s.step = "gather";
    s.hostInfo = claim || hostInfo;
    s.audioEnabled = s.hostInfo.audio === true;
    if (claim) {
      pairCode.value = "";
      s.token = "";
    }
    updateVideoMode(s.hostInfo);
    if (s.hostInfo.video === false) showVideoPlaceholder(uiText("主机已关闭视频，键鼠仍可用"));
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
    s.step = "offer";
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
      throw new Error(uiText("这次配对已失效，请使用主机上的新码。"));
    }
    if (linkedApp && response.status === 401) throw new Error(uiText("这台手机的授权已失效，请重新扫码添加。"));
    if (response.status === 401 || response.status === 403) throw new Error(uiText("配对被拒绝。请检查主机地址和配对码。"));
    if (response.status === 409) throw new Error(uiText("主机正被另一个会话控制。"));
    if (response.status === 503) throw new Error(uiText("主机暂不可用，请查看主机窗口。"));
    if (!response.ok) throw new Error(uiText("主机未能建立会话（") + response.status + uiText("）。"));
    s.step = "transport";
    await pc.setRemoteDescription(await response.json());
    for (const receiver of pc.getReceivers()) preferLowLatency(receiver);
  } catch (error) {
    loseConnection(s, error.message || uiText("连接失败。"), ![401, 403, 495, 503, 507].includes(s.offerStatus));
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

const performanceHud = $("performance-hud");
const performanceToggle = $("performance-toggle");
performanceToggle.addEventListener("click", () => {
  const enabled = performanceToggle.getAttribute("aria-pressed") !== "true";
  performanceToggle.setAttribute("aria-pressed", String(enabled));
  performanceHud.hidden = true;
  showSessionMenu(false);
  if (enabled && session) updateStreamQuality(session);
});

function resetVideoStats(s) {
  // A sample requested before suspension can finish after the tab is visible again.
  s.statsGeneration = (s.statsGeneration ?? 0) + 1;
  s.videoStats = undefined;
  s.badSamples = s.goodSamples = 0;
  s.lastDecodedAt = performance.now();
  performanceHud.hidden = $("stream-quality").hidden = true;
}

document.addEventListener("visibilitychange", () => {
  if (session) resetVideoStats(session);
});

async function updateStreamQuality(s) {
  if (session !== s || !s.pc || s.statsPending || document.hidden) return;
  s.statsPending = true;
  const generation = s.statsGeneration;
  try {
    const report = await s.pc.getStats();
    if (session !== s || s.statsGeneration !== generation || document.hidden) return;
    const streams = Array.from(report.values());
    const incoming = streams.find(item => item.type === "inbound-rtp" && item.kind === "video");
    const display = $("stream-quality");
    if (!incoming || !incoming.framesDecoded) {
      display.hidden = performanceHud.hidden = true;
      return;
    }
    const previous = s.videoStats; // never compare counters across inbound streams
    if (linkedApp && s.ready && s.desktopState === "available" && !s.videoUnavailable && !document.hidden) {
      if (!previous || previous.framesDecoded !== incoming.framesDecoded) {
        s.lastDecodedAt = performance.now();
        s.attempt = 0;
      } else if (performance.now() - s.lastDecodedAt > 10000) {
        s.step = "video";
        loseConnection(s, uiText("画面中断，重新检测线路。"));
        return;
      }
    } else s.lastDecodedAt = performance.now();
    const sameStream = previous && previous.id === incoming.id &&
      previous.ssrc === incoming.ssrc && incoming.timestamp >= previous.timestamp &&
      incoming.framesDecoded >= previous.framesDecoded;
    const interval = sameStream ? incoming.timestamp - previous.timestamp : 0;
    const elapsed = interval < 3000 ? interval : 0;
    if (!sameStream || interval >= 750) s.videoStats = incoming;
    if (!sameStream || interval >= 3000) {
      performanceHud.hidden = true;
      s.badSamples = s.goodSamples = 0;
    }
    const parts = [];
    if (incoming.frameWidth && incoming.frameHeight) parts.push(incoming.frameWidth + "×" + incoming.frameHeight);
    // A first packet burst makes some browsers report hundreds of FPS.
    // Measure over a real interval instead of displaying that startup estimate.
    const fps = elapsed >= 750 ? 1000 * (incoming.framesDecoded - previous.framesDecoded) / elapsed : undefined;
    if (Number.isFinite(fps) && fps >= 0) parts.push(uiText("画面 ") + Math.round(fps) + uiText(" 帧/秒"));
    if (elapsed >= 750) {
      const rate = (incoming.bytesReceived - previous.bytesReceived) * 8 / elapsed / 1000;
      if (Number.isFinite(rate) && rate >= 0) parts.push(rate.toFixed(1) + " Mb/s");
    }
    const transport = streams.find(item => item.type === "transport" && item.selectedCandidatePairId);
    const pair = report.get(transport?.selectedCandidatePairId) ||
      streams.find(item => item.type === "candidate-pair" && item.nominated && item.state === "succeeded");
    if (Number.isFinite(pair?.currentRoundTripTime)) parts.push(uiText("网络往返 ") + Math.round(pair.currentRoundTripTime * 1000) + uiText(" 毫秒"));
    // Snapshot only public metrics before diagnostics append addresses or route details.
    const hudMetrics = parts.slice();
    if (elapsed >= 750 && incoming.framesDecoded > previous.framesDecoded) {
      const decodeMs = 1000 * (incoming.totalDecodeTime - previous.totalDecodeTime) /
        (incoming.framesDecoded - previous.framesDecoded);
      if (Number.isFinite(decodeMs) && decodeMs >= 0) {
        const metric = uiText("解码 ") + decodeMs.toFixed(1) + " ms";
        hudMetrics.push(metric);
        parts.push(metric);
      }
    }
    const candidate = report.get(pair?.remoteCandidateId);
    if (s.hostInfo.route && candidate?.address) {
      parts.push(uiText("主机 ") + candidate.address);
    }
    const codec = report.get(incoming.codecId)?.mimeType?.split("/")[1];
    if (codec) parts.push(codec);
    if (candidate?.candidateType === "relay") parts.push(uiText("TURN 中继"));
    else if (s.route) parts.push(s.route + uiText(" 连接"));
    if (s.targetKbps) parts.push(uiText("目标 ") + (s.targetKbps / 1000).toFixed(1) + " Mb/s");
    if (elapsed >= 750) {
      const lost = Math.max(0, incoming.packetsLost - previous.packetsLost);
      const received = incoming.packetsReceived - previous.packetsReceived;
      const loss = received >= 0 ? lost / (received + lost) : NaN;
      if (Number.isFinite(loss) && loss >= 0 && loss <= 1) {
        const metric = uiText("丢包 ") + (loss * 100).toFixed(1) + "%";
        parts.push(metric);
        hudMetrics.push(metric);
      }
      if (s.hostInfo.adaptive && s.ready && !document.hidden && !s.transportInterrupted) {
        const direction = RemoteInputGuard.sampleNetwork(s, loss, received + lost, elapsed, pair?.currentRoundTripTime);
        if (direction) sendControl(s, "quality-" + direction);
      }
    }
    const emitted = incoming.jitterBufferEmittedCount - (previous?.id === incoming.id ? previous.jitterBufferEmittedCount : 0);
    const delay = incoming.jitterBufferDelay - (previous?.id === incoming.id ? previous.jitterBufferDelay : 0);
    if (emitted > 0 && Number.isFinite(delay) && delay >= 0) parts.push(uiText("接收缓冲 ") + Math.round(delay * 1000 / emitted) + uiText(" 毫秒"));
    if (performanceToggle.getAttribute("aria-pressed") === "true" && elapsed >= 750 && elapsed < 3000) {
      performanceHud.textContent = hudMetrics.join(" · ");
      performanceHud.hidden = hudMetrics.length === 0;
    }
    display.textContent = parts.join(" · ");
    display.title = uiText("接收缓冲仅是手机端等待时间，不包含电脑采集、编码和屏幕显示时间。");
    display.hidden = parts.length === 0;
  } catch {
    if (session === s) performanceHud.hidden = true;
  }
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
        featureStatus(uiText("主机声音已结束。"));
        updateSessionTools();
      });
      return;
    }
    s.videoTrack = track;
    s.videoMedia = new MediaStream([track]);
    video.srcObject = s.videoMedia;
    showVideoPlaceholder(uiText("正在接收主机画面…"), true);
    playVideo(s);
    track.addEventListener("ended", () => {
      if (session !== s) return;
      if (screenContact || lookContact?.surface === screenInput || document.pointerLockElement === screenInput) resetInput(s);
      s.videoMedia.removeTrack(track);
      s.videoTrack = null;
      showVideoPlaceholder(uiText("主机画面已结束"));
      updateScreen();
    });
  });
  pc.addEventListener("connectionstatechange", () => {
    if (session !== s) return;
    if (["failed", "closed"].includes(pc.connectionState)) {
      loseConnection(s, uiText("与主机的连接已断开。"));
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
    s.step = "input";
    resetInput(s);
    if (session !== s) return;
    s.pongAt = s.tickAt = performance.now();
    s.heartbeat = setInterval(() => heartbeat(s), 1000);
    sendControl(s, "ping");
  };
  for (const channel of [s.control, s.motion]) {
    channel.addEventListener("open", opened);
    channel.addEventListener("close", () => loseConnection(s, uiText("输入通道已关闭。")));
    channel.addEventListener("error", () => loseConnection(s, uiText("输入通道出错，请重新配对。")));
  }
  s.control.addEventListener("message", ({data}) => {
    if (session !== s || typeof data !== "string" || data.length > 128) return;
    if (data === "pong") {
      s.pongAt = performance.now();
      return;
    }
    let response;
    try { response = JSON.parse(data); } catch { return; }
    if (response?.type === "gamepad" && response.epoch === s.epoch) {
      s.padState = response.state;
      return;
    }
    if (response?.type === "video-config") {
      s.targetKbps = response.kbps;
      if (["native_mf_hw", "native_mf_sw", "h264_nvenc", "h264_mf_hw", "libx264", "h264_mf_sw", "libvpx"].includes(response.encoder)) s.videoEncoder = response.encoder;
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
        showVideoPlaceholder(uiText("主机画面暂不可用，请检查电脑上的主机"));
        updateScreen();
      } else if (response.state === "available") {
        s.videoUnavailable = false;
        if (s.desktopState !== "protected") waitForDesktopFrame(s);
      }
      return;
    }
    if (response?.type === "audio") {
      s.audioUnavailable = response.state === "unavailable";
      featureStatus(s.audioUnavailable ? uiText("主机声音暂不可用。") : uiText("主机声音正在恢复。"));
      updateSessionTools();
      return;
    }
    if (response?.type === "privacy") {
      s.privacyPending = false;
      s.privacyOn = response.state === "on";
      featureStatus(s.privacyOn ? uiText("电脑隐私屏已开启。在电脑按 Esc 也可退出。") :
        response.state === "unavailable" ? (s.hostInfo.virtualScreen ?
          uiText("虚拟屏未能切换到兼容模式或恢复显示，请检查电脑显示设置。") : uiText("此电脑暂无法开启隐私屏。")) : uiText("电脑隐私屏已关闭。"));
      updateSessionTools();
      return;
    }
    if (response?.type === "speaker-mute") {
      s.speakerMutePending = false;
      s.speakerMuted = response.muted === true;
      featureStatus(response.reason === "audio-not-ready" ? uiText("声音同传尚未就绪，电脑保持原状。请稍后重试。") : response.state === "unavailable" ?
        (s.speakerMuted ? uiText("恢复电脑声音失败，请在电脑检查播放设备。") : uiText("无法静音，请在电脑检查播放设备。")) :
        s.speakerMuted ? uiText("电脑扬声器已静音，手机声音独立控制。断线后恢复原状。") : uiText("电脑声音已恢复原状。"));
      updateSessionTools();
      return;
    }
    if (response?.type === "ready" && s.desktopState === "available" &&
        response.epoch === s.epoch && s.epoch !== 0) {
      if (s.ready) return;
      s.gamepad = response.gamepad === true;
      s.ready = true;
      s.everReady = true;
      s.step = "live";
      if (!linkedApp || s.hostInfo.video === false) s.attempt = 0;
      clearTimeout(s.connectTimer);
      pairCode.value = "";
      readyStatus(s);
      if (s.hostInfo.video !== false && !s.awaitingDesktopFrame && !videoAvailable()) {
        clearTimeout(s.videoTimer);
        s.videoTimer = setTimeout(() => {
          if (session === s && !videoAvailable()) {
            if (linkedApp && s.attempt < 3 && !s.videoUnavailable && s.desktopState === "available") {
              s.step = "video";
              loseConnection(s, uiText("未收到视频，正在切换线路。"));
              return;
            }
            showVideoPlaceholder(uiText("未收到画面。请检查电脑采集组件，尝试兼容编码后重连。"), Boolean(video.srcObject));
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
    resetVideoStats(s);
    if (!s.ready) s.resetAt = now;
    if (s.ready && (s.padState || owners.size || lookContact || screenContact || wheelContact || locked)) {
      resetInput(s);
      if (session !== s) return;
    }
  }
  reapStaleInputs(s);
  if (session !== s) return;
  const resetPending = !s.ready && s.desktopState === "available" && s.epoch !== 0;
  if (now - s.pongAt > 9000 || (resetPending && now - s.resetAt > 8000)) {
    loseConnection(s, uiText("主机未响应，请重新配对。"));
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
  else if (s.transportInterrupted) setStatus("connected", uiText("网络波动 · 等待恢复控制"));
  else if (!s.ready) setStatus("connected", uiText("正在恢复控制…"));
  else if (s.awaitingDesktopFrame) setStatus("connected", uiText("键鼠已恢复 · 等待画面"));
  else setStatus("connected", s.hostInfo.dryRun ? uiText("已连接 · 演练模式") : uiText("已连接 · 键鼠可用"));
}
