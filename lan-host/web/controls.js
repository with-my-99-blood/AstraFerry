(() => {
  "use strict";

  const byId = (id) => document.getElementById(id);
  const consoleRoot = byId("console");
  const screenInput = byId("screen-input");
  const fullscreenToggle = byId("fullscreen-toggle");
  const dockToggle = byId("fullscreen-dock-toggle");
  const gameToggle = byId("fullscreen-game-toggle");
  const fullscreenMoveMode = byId("fullscreen-move-mode");
  const moveModeKeys = byId("move-mode-keys");
  const moveModeWheel = byId("move-mode-wheel");
  const fullscreenMoveKeys = byId("fullscreen-move-keys");
  const fullscreenMoveWheel = byId("fullscreen-move-wheel");
  const layoutMoveKeys = byId("layout-move-keys");
  const layoutMoveWheel = byId("layout-move-wheel");
  const keyboard = byId("keyboard-panel");
  const keyboardBody = byId("keyboard-body");
  const keyboardScroll = byId("keyboard-scroll");
  const previousKeys = byId("keyboard-prev");
  const nextKeys = byId("keyboard-next");
  const mobileKeys = byId("mobile-keys");
  const compactKeys = byId("compact-keys");
  const fullKeys = byId("keyboard-keys");
  const keyboardModeButtons = Array.from(document.querySelectorAll("[data-kb-mode]"));
  const keyboardToggles = [byId("keyboard-toggle"), byId("fullscreen-keyboard-toggle")];
  const pointerLock = byId("pointer-lock");
  const immersivePointerLock = byId("fullscreen-pointer-lock");
  const draft = byId("text-draft");
  const imeInput = byId("ime-input");
  const viewport = window.visualViewport;
  const historyKey = "remoteInputImmersive";
  const moveModeKey = "remote-input.move-mode.v1";
  const keyboardModeKey = "remote-input.keyboard-mode.v1";
  let immersive = false;
  let dockExpanded = false;
  let moveMode = readMoveMode();
  let keyboardMode = readKeyboardMode();
  let inPage = false;
  let fallbackHistory = false;
  let entering = false;
  let leaving = false;

  function readKeyboardMode() {
    try {
      const saved = localStorage.getItem(keyboardModeKey);
      if (saved === "mobile" || saved === "compact" || saved === "full") return saved;
    } catch {}
    return "mobile";
  }

  function setKeyboardMode(mode, persist = true) {
    keyboardMode = (mode === "compact" || mode === "full") ? mode : "mobile";
    if (persist) {
      try { localStorage.setItem(keyboardModeKey, keyboardMode); } catch {}
    }
    mobileKeys.hidden = keyboardMode !== "mobile";
    compactKeys.hidden = keyboardMode !== "compact";
    fullKeys.hidden = keyboardMode !== "full";
    for (const button of keyboardModeButtons) {
      button.setAttribute("aria-pressed", String(button.dataset.kbMode === keyboardMode));
    }
    keyboardBody.scrollTop = 0;
    syncPaging();
  }

  function readMoveMode() {
    try {
      return localStorage.getItem(moveModeKey) === "keys" ? "keys" : "wheel";
    } catch {
      return "wheel";
    }
  }

  function setMoveMode(mode, notify = true) {
    moveMode = mode === "wheel" ? "wheel" : "keys";
    consoleRoot.dataset.moveMode = moveMode;
    try { localStorage.setItem(moveModeKey, moveMode); } catch {}
    for (const btn of [moveModeKeys, fullscreenMoveKeys, layoutMoveKeys]) {
      btn?.setAttribute("aria-pressed", String(moveMode === "keys"));
    }
    for (const btn of [moveModeWheel, fullscreenMoveWheel, layoutMoveWheel]) {
      btn?.setAttribute("aria-pressed", String(moveMode === "wheel"));
    }
    fullscreenMoveMode.setAttribute("aria-pressed", String(moveMode === "wheel"));
    fullscreenMoveMode.textContent = moveMode === "wheel" ? uiText("方向控制：虚拟轮盘") : uiText("方向控制：WASD 按键");
    fullscreenMoveMode.title = moveMode === "wheel" ? uiText("当前：方向轮盘（点按切回 WASD 按键）") : uiText("当前：WASD 按键（点按切换方向轮盘）");
    fullscreenMoveMode.setAttribute("aria-label", fullscreenMoveMode.title);
    if (notify) {
      document.dispatchEvent(new CustomEvent("remote-move-mode-change", {detail: {mode: moveMode}}));
    }
  }

  function setDockExpanded(expanded) {
    dockExpanded = Boolean(expanded);
    consoleRoot.dataset.dockExpanded = String(dockExpanded);
    dockToggle.setAttribute("aria-expanded", String(dockExpanded));
    dockToggle.title = dockExpanded ? uiText("收起控制栏") : uiText("展开控制栏");
    dockToggle.setAttribute("aria-label", dockToggle.title);
    const chevron = dockToggle.querySelector(".dock-chevron");
    if (chevron) chevron.textContent = dockExpanded ? "▴" : "▾";
  }

  function syncPaging() {
    const maxScroll = keyboardBody.scrollHeight - keyboardBody.clientHeight;
    keyboardScroll.hidden = !immersive || keyboard.hidden || maxScroll < 2;
    previousKeys.disabled = keyboardBody.scrollTop < 1;
    nextKeys.disabled = keyboardBody.scrollTop >= maxScroll - 1;
  }

  function showKeyboard(open) {
    keyboard.hidden = !open;
    for (const toggle of keyboardToggles) toggle.setAttribute("aria-expanded", String(open));
    if (!open) {
      document.dispatchEvent(new CustomEvent("remote-keyboard-close"));
    } else {
      setKeyboardMode(keyboardMode, false);
    }
    if (open && !immersive) keyboard.scrollIntoView({block: "nearest"});
    syncPaging();
  }

  function syncViewport() {
    if (!immersive) return;
    const height = viewport?.height ?? consoleRoot.clientHeight;
    const top = Math.max(0, viewport?.offsetTop ?? 0);
    const bottom = Math.max(0, consoleRoot.clientHeight - height - top);
    consoleRoot.style.setProperty("--view-height", height + "px");
    consoleRoot.style.setProperty("--view-top", top + "px");
    consoleRoot.style.setProperty("--view-bottom", bottom + "px");
    syncPaging();
  }

  function syncButtons() {
    fullscreenToggle.disabled = !immersive && screenInput.dataset.enabled !== "true";
    immersivePointerLock.disabled = pointerLock.disabled;
    immersivePointerLock.setAttribute("aria-pressed", pointerLock.getAttribute("aria-pressed"));
  }

  const landscape = byId("landscape-toggle");
  const nativeRotation = globalThis.location?.origin === "https://controller.invalid";
  let rotationRequest = 0;
  let landscapeActive = false;
  function releaseLandscape() {
    rotationRequest++;
    if (landscapeActive || landscape.disabled) {
      if (nativeRotation) location.href = "remoteinput://rotation/system";
      else try { window.screen?.orientation?.unlock?.(); } catch {}
    }
    landscape.disabled = landscapeActive = false;
    landscape.setAttribute("aria-pressed", "false");
    landscape.textContent = uiText("锁定横屏");
  }
  landscape.addEventListener("click", async () => {
    if (!immersive || landscape.disabled) return;
    if (landscapeActive) {
      releaseLandscape();
      byId("session-menu-close").click();
      return;
    }
    const request = ++rotationRequest;
    landscape.disabled = true;
    try {
      if (nativeRotation) location.href = "remoteinput://rotation/landscape";
      else await window.screen.orientation.lock("landscape");
      if (request !== rotationRequest) {
        if (!landscapeActive && !landscape.disabled) window.screen.orientation.unlock();
        return;
      }
      landscapeActive = true;
      landscape.setAttribute("aria-pressed", "true");
      landscape.textContent = uiText("跟随系统方向");
      byId("session-menu-close").click();
    } catch {
      if (request === rotationRequest) featureStatus(uiText("当前浏览器无法锁定横屏，请开启系统自动旋转后横握手机。"));
    } finally {
      if (request === rotationRequest) landscape.disabled = false;
    }
  });

  function setImmersive(enabled) {
    const enteringImmersive = enabled && !immersive;
    immersive = enabled;
    consoleRoot.dataset.immersive = String(enabled);
    document.body.classList.toggle("immersive-view", enabled);
    fullscreenToggle.setAttribute("aria-pressed", String(enabled));
    fullscreenToggle.title = enabled ? uiText("退出全屏") : uiText("全屏");
    fullscreenToggle.setAttribute("aria-label", fullscreenToggle.title);
    if (enteringImmersive) {
      setDockExpanded(false);
    }
    if (!enabled) {
      releaseLandscape();
      setDockExpanded(false);
      consoleRoot.dataset.gameControls = "false";
      gameToggle.setAttribute("aria-pressed", "false");
    }
    syncViewport();
    syncButtons();
    if (!enabled) syncPaging();
  }

  function enterInPage() {
    inPage = true;
    setImmersive(true);
    try {
      if (!history.state?.[historyKey]) {
        history.pushState({...history.state, [historyKey]: true}, "");
      }
      fallbackHistory = true;
    } catch {
      // The explicit exit control remains available if history is restricted.
    }
  }

  async function enterFullscreen() {
    if (entering || fullscreenToggle.disabled) return;
    entering = true;
    try {
      if (document.fullscreenEnabled && consoleRoot.requestFullscreen) {
        await consoleRoot.requestFullscreen({navigationUI: "hide"});
        if (document.fullscreenElement === consoleRoot) {
          setImmersive(true);
          return;
        }
      }
      enterInPage();
    } catch {
      enterInPage();
    } finally {
      entering = false;
    }
  }

  async function exitFullscreen() {
    if (document.fullscreenElement === consoleRoot) {
      leaving = true;
      try { await document.exitFullscreen(); } finally { leaving = false; }
      return;
    }
    inPage = false;
    setImmersive(false);
    if (fallbackHistory && history.state?.[historyKey]) history.back();
    fallbackHistory = false;
  }

  for (const toggle of keyboardToggles) toggle.addEventListener("click", () => showKeyboard(keyboard.hidden));
  byId("keyboard-close").addEventListener("click", () => {
    const focusInside = keyboard.contains(document.activeElement);
    showKeyboard(false);
    if (focusInside) keyboardToggles[immersive ? 1 : 0].focus({preventScroll: true});
  });
  for (const button of keyboardModeButtons) {
    button.addEventListener("click", () => setKeyboardMode(button.dataset.kbMode));
  }
  previousKeys.addEventListener("click", () => {
    keyboardBody.scrollTop -= Math.max(44, keyboardBody.clientHeight - 36);
  });
  nextKeys.addEventListener("click", () => {
    keyboardBody.scrollTop += Math.max(44, keyboardBody.clientHeight - 36);
  });
  keyboardBody.addEventListener("scroll", syncPaging);
  gameToggle.addEventListener("click", () => {
    const visible = consoleRoot.dataset.gameControls !== "true";
    consoleRoot.dataset.gameControls = String(visible);
    gameToggle.setAttribute("aria-pressed", String(visible));
    syncPaging();
  });
  // Snap the closed toolbar to a corner so rotation cannot strand it off screen.
  let dockDrag, movedDock = false;
  dockToggle.addEventListener("pointerdown", e => {
    if (e.isPrimary === false) return;
    movedDock = false;
    if (dockExpanded || !immersive) return;
    dockDrag = {id:e.pointerId, x:e.clientX, y:e.clientY};
    dockToggle.setPointerCapture(e.pointerId);
  });
  dockToggle.addEventListener("pointermove", e => {
    if (dockDrag?.id !== e.pointerId) return;
    if (!movedDock && Math.hypot(e.clientX - dockDrag.x, e.clientY - dockDrag.y) < 8) return;
    movedDock = true;
    const rect = consoleRoot.getBoundingClientRect();
    consoleRoot.dataset.dockLeft = String(e.clientX < rect.left + rect.width / 2);
    consoleRoot.dataset.dockBottom = String(e.clientY > rect.top + rect.height / 2);
  });
  for (const type of ["pointerup","pointercancel","lostpointercapture"]) {
    dockToggle.addEventListener(type, e => {
      if (dockDrag?.id === e.pointerId) dockDrag = null;
    });
  }
  dockToggle.addEventListener("click", e => {
    if (!movedDock || e.detail === 0) setDockExpanded(!dockExpanded);
    movedDock = false;
  });
  document.addEventListener("remote-layout-edit", e => {
    if (e.detail?.editing) setDockExpanded(false);
  });
  for (const btn of [moveModeKeys, fullscreenMoveKeys, layoutMoveKeys]) {
    btn?.addEventListener("click", () => setMoveMode("keys"));
  }
  for (const btn of [moveModeWheel, fullscreenMoveWheel, layoutMoveWheel]) {
    btn?.addEventListener("click", () => setMoveMode("wheel"));
  }
  fullscreenMoveMode.addEventListener("click", () => setMoveMode(moveMode === "wheel" ? "keys" : "wheel"));
  immersivePointerLock.addEventListener("click", () => {
    const menuClose = byId("session-menu-close");
    if (menuClose && !byId("session-menu")?.hidden) menuClose.click();
    pointerLock.click();
  });
  fullscreenToggle.addEventListener("click", () => {
    if (immersive) exitFullscreen().catch(() => {});
    else enterFullscreen();
  });
  document.addEventListener("fullscreenchange", () => {
    if (document.fullscreenElement === consoleRoot) {
      setImmersive(true);
    } else if (immersive && !inPage) {
      // Some mobile browsers end native fullscreen when the OS keyboard opens.
      const typing = [draft, imeInput, byId("profile-name"), byId("profile-code")].includes(document.activeElement);
      if (!leaving && typing) enterInPage();
      else setImmersive(false);
    }
  });
  window.addEventListener("popstate", () => {
    if (!inPage || history.state?.[historyKey]) return;
    inPage = false;
    fallbackHistory = false;
    setImmersive(false);
  });
  document.addEventListener("keydown", (event) => {
    if (!inPage || event.key !== "Escape" || document.pointerLockElement) return;
    event.preventDefault();
    event.stopImmediatePropagation();
    exitFullscreen().catch(() => {});
  }, true);
  viewport?.addEventListener("resize", syncViewport);
  viewport?.addEventListener("scroll", syncViewport);
  window.addEventListener("resize", syncViewport);

  if (document.body.dataset.state === "settings") {
    // Use the same controls and storage as the paired controller, without a peer.
    setImmersive(true);
    const preferences = byId("local-preferences");
    preferences.append(byId("menu-sensitivity").closest(".session-sensitivity"),
      fullscreenMoveMode, byId("reticle-toggle"));
    byId("local-settings").hidden = false;
    byId("local-edit").addEventListener("click", () => byId("fullscreen-layout-toggle").click());
    document.addEventListener("remote-layout-edit", event => {
      byId("local-settings").hidden = event.detail.editing;
      if (!event.detail.editing) byId("local-edit").focus();
    });
  }

  const observer = new MutationObserver(() => {
    syncButtons();
    if (immersive && ["idle", "error"].includes(document.body.dataset.state)) {
      exitFullscreen().catch(() => {});
    }
  });
  observer.observe(screenInput, {attributes: true, attributeFilter: ["data-enabled"]});
  observer.observe(pointerLock, {attributes: true, attributeFilter: ["disabled", "aria-pressed"]});
  observer.observe(document.body, {attributes: true, attributeFilter: ["data-state"]});
  setMoveMode(moveMode, false);
  setKeyboardMode(keyboardMode, false);
  setDockExpanded(false);
  syncButtons();
})();
