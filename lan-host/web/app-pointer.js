"use strict";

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
  const up = event?.type === "pointerup";
  const still = up && contact.pointerType === "touch" && !contact.dragging &&
    Math.hypot(event.clientX - contact.x, event.clientY - contact.y) <= 6;
  const point = up && !still ? screenPoint(event, true) ?? contact.point : contact.point;
  lastDesktopTap = still && !contact.second && performance.now() - contact.started <= 280
    ? {at: performance.now(), x: contact.x, y: contact.y, point} : undefined;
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
  const aim = event.pointerType === "touch" && !locked &&
    !!button.closest(".layout-key, .mouse-buttons, .movement") &&
    !["k:KeyW", "k:KeyA", "k:KeyS", "k:KeyD"].includes(identity);
  contactButtons.set(event.pointerId, {identity, element: button, pointerType: event.pointerType,
    aim, x: event.clientX, y: event.clientY, moving: false});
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
  const held = contactButtons.get(event.pointerId);
  if (held?.aim && active() && !locked) {
    const dx = event.clientX - held.x, dy = event.clientY - held.y;
    if (!held.moving && Math.hypot(dx, dy) < 5) return;
    held.moving = true;
    held.x = event.clientX;
    held.y = event.clientY;
    const delta = RemoteInputGuard.filterRelativeDelta(dx, dy);
    if (delta) addMotion(delta.dx, delta.dy);
    return;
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
  let point = screenPoint(event);
  if (!point) return;
  // Keep the second click inside the desktop's double-click rectangle.
  const started = performance.now();
  const second = event.pointerType === "touch" && !!lastDesktopTap &&
    started - lastDesktopTap.at <= 320 &&
    Math.hypot(event.clientX - lastDesktopTap.x, event.clientY - lastDesktopTap.y) <= 16;
  if (second) point = lastDesktopTap.point;
  lastDesktopTap = undefined;
  const button = event.pointerType === "touch" ? 0 : event.button;
  if (button < 0 || button > 4) return;
  event.preventDefault();
  const identity = "b:" + button;
  if (!hold(identity, event.pointerId, point)) return;
  capturePointer(screenInput, event.pointerId);
  screenContact = {
    id: event.pointerId, identity, point, started, second, x: event.clientX, y: event.clientY,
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
  if (screenContact.pointerType === "touch" && !screenContact.dragging &&
      Math.hypot(event.clientX - screenContact.x, event.clientY - screenContact.y) <= 6) return;
  screenContact.dragging = true;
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
    $("look-indicator").textContent = uiText("浏览器不支持锁定，可拖动此区域");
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
      $("look-indicator").textContent = uiText("锁定失败，可拖动此区域");
    }
  }
});
document.addEventListener("pointerlockerror", () => {
  if (!locked) $("look-indicator").textContent = uiText("锁定失败，可拖动此区域");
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
  $("pointer-lock").textContent = locked ? uiText("解除锁定") : uiText("锁定鼠标");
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
  if (event.target.closest?.("[data-key], [data-button], [data-wheel], [data-scroll], .layout-key") ||
      [...contactButtons.values()].some(entry => entry.pointerType === "touch")) {
    event.preventDefault();
    return;
  }
  if (look.contains(event.target) || screenInput.contains(event.target)) return;
  if (session?.ready && (owners.size || lookContact || screenContact || wheelContact)) resetInput(session);
});
