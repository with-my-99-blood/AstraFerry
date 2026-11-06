(() => {
  "use strict";

  const byId = (id) => document.getElementById(id);
  const consoleRoot = byId("console");
  const screenInput = byId("screen-input");
  const fullscreenToggle = byId("fullscreen-toggle");
  const gameToggle = byId("fullscreen-game-toggle");
  const keyboard = byId("keyboard-panel");
  const keyboardBody = byId("keyboard-body");
  const keyboardScroll = byId("keyboard-scroll");
  const previousKeys = byId("keyboard-prev");
  const nextKeys = byId("keyboard-next");
  const compactKeys = byId("compact-keys");
  const fullKeys = byId("keyboard-keys");
  const expand = byId("keyboard-expand");
  const keyboardToggles = [byId("keyboard-toggle"), byId("fullscreen-keyboard-toggle")];
  const pointerLock = byId("pointer-lock");
  const immersivePointerLock = byId("fullscreen-pointer-lock");
  const draft = byId("text-draft");
  const viewport = window.visualViewport;
  const historyKey = "remoteInputImmersive";
  let immersive = false;
  let inPage = false;
  let fallbackHistory = false;
  let entering = false;
  let leaving = false;

  function syncPaging() {
    const maxScroll = keyboardBody.scrollHeight - keyboardBody.clientHeight;
    keyboardScroll.hidden = !immersive || keyboard.hidden || maxScroll < 2;
    previousKeys.disabled = keyboardBody.scrollTop < 1;
    nextKeys.disabled = keyboardBody.scrollTop >= maxScroll - 1;
  }

  function showAllKeys(expanded) {
    compactKeys.hidden = expanded;
    fullKeys.hidden = !expanded;
    expand.setAttribute("aria-expanded", String(expanded));
    expand.textContent = expanded ? "常用" : "全部";
    keyboardBody.scrollTop = 0;
    syncPaging();
  }

  function showKeyboard(open) {
    keyboard.hidden = !open;
    for (const toggle of keyboardToggles) toggle.setAttribute("aria-expanded", String(open));
    if (!open) showAllKeys(false);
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

  function setImmersive(enabled) {
    immersive = enabled;
    consoleRoot.dataset.immersive = String(enabled);
    document.body.classList.toggle("immersive-view", enabled);
    fullscreenToggle.setAttribute("aria-pressed", String(enabled));
    fullscreenToggle.title = enabled ? "退出全屏" : "全屏";
    fullscreenToggle.setAttribute("aria-label", fullscreenToggle.title);
    if (!enabled) {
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
  expand.addEventListener("click", () => showAllKeys(fullKeys.hidden));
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
  immersivePointerLock.addEventListener("click", () => pointerLock.click());
  fullscreenToggle.addEventListener("click", () => {
    if (immersive) exitFullscreen().catch(() => {});
    else enterFullscreen();
  });
  document.addEventListener("fullscreenchange", () => {
    if (document.fullscreenElement === consoleRoot) {
      setImmersive(true);
    } else if (immersive && !inPage) {
      // Some mobile browsers end native fullscreen when the OS keyboard opens.
      if (!leaving && document.activeElement === draft) enterInPage();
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

  const observer = new MutationObserver(() => {
    syncButtons();
    if (immersive && ["idle", "error"].includes(document.body.dataset.state)) {
      exitFullscreen().catch(() => {});
    }
  });
  observer.observe(screenInput, {attributes: true, attributeFilter: ["data-enabled"]});
  observer.observe(pointerLock, {attributes: true, attributeFilter: ["disabled", "aria-pressed"]});
  observer.observe(document.body, {attributes: true, attributeFilter: ["data-state"]});
  syncButtons();
})();
