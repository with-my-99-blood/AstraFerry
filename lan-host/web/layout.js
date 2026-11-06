(() => {
  "use strict";

  const byId = (id) => document.getElementById(id);
  const root = byId("console");
  const layer = byId("fullscreen-layout-layer");
  const panel = byId("layout-panel");
  const toggle = byId("fullscreen-layout-toggle");
  const gameToggle = byId("fullscreen-game-toggle");
  const binding = byId("layout-binding");
  const remove = byId("layout-remove");
  const add = byId("layout-add");
  const storageKey = "remote-input.fullscreen-layout.v1";
  const maxControls = 18;
  const labels = new Map([
    ["b:0", "左键"],
    ["b:1", "中键"],
    ["b:2", "右键"],
  ]);
  for (const button of byId("keyboard-keys").querySelectorAll("[data-key]")) {
    labels.set("k:" + button.dataset.key, button.textContent.trim());
  }
  for (const [value, label] of labels) {
    const option = document.createElement("option");
    option.value = value;
    option.textContent = label;
    binding.append(option);
  }

  let saved = readLayout();
  let draft = null;
  let selected = -1;
  let drag = null;
  let gamesWereVisible = false;
  let draftIsDefault = false;
  let renderedEntries;

  function readLayout() {
    try {
      const value = JSON.parse(localStorage.getItem(storageKey));
      if (!Array.isArray(value) || value.length > maxControls || !value.every((entry) =>
        entry && labels.has(entry.value) &&
        Number.isFinite(entry.x) && entry.x >= 0 && entry.x <= 1 &&
        Number.isFinite(entry.y) && entry.y >= 0 && entry.y <= 1
      )) return null;
      return value.map(({value, x, y}) => ({value, x, y}));
    } catch {
      return null;
    }
  }

  function fullscreenConnected() {
    return root.dataset.immersive === "true" && document.body.dataset.state === "connected";
  }

  function clamp(value) {
    return Math.max(0, Math.min(1, value));
  }

  function defaultLayout() {
    const area = layer.getBoundingClientRect();
    return Array.from(root.querySelectorAll(".movement [data-key], .mouse-buttons [data-button]"), (button) => {
      const rect = button.getBoundingClientRect();
      const value = button.dataset.key ? "k:" + button.dataset.key : "b:" + button.dataset.button;
      return {
        value,
        x: clamp((rect.left + rect.width / 2 - area.left) / Math.max(1, area.width)),
        y: clamp((rect.top + rect.height / 2 - area.top) / Math.max(1, area.height)),
      };
    });
  }

  function moveButton(button, entry) {
    button.style.setProperty("--layout-x", entry.x * 100 + "%");
    button.style.setProperty("--layout-y", entry.y * 100 + "%");
  }

  function applyBinding(button, value) {
    const label = labels.get(value);
    button.textContent = label;
    button.title = label;
    button.classList.toggle("modifier", label.length > 2 || value.startsWith("b:"));
    if (!draft) {
      if (value.startsWith("k:")) button.dataset.key = value.slice(2);
      else button.dataset.button = value.slice(2);
    }
  }

  function renderLayout(force = false) {
    const entries = draft ?? saved;
    const visible = fullscreenConnected() && root.dataset.gameControls === "true" && entries !== null;
    root.dataset.customLayout = String(visible);
    layer.hidden = !visible;
    // Status changes can occur while a player is holding a button. Keep its
    // DOM node and pointer capture intact unless the layout itself changes.
    if (!visible || (!force && renderedEntries === entries)) return;
    renderedEntries = entries;
    drag = null;
    layer.replaceChildren();
    entries.forEach((entry, index) => {
      const button = document.createElement("button");
      button.className = "key layout-key";
      button.type = "button";
      button.dataset.layoutIndex = String(index);
      applyBinding(button, entry.value);
      moveButton(button, entry);
      layer.append(button);
    });
    if (draft) select(selected);
  }

  function select(index) {
    selected = draft[index] ? index : -1;
    const entry = draft[selected];
    binding.disabled = remove.disabled = !entry;
    binding.value = entry?.value ?? "";
    add.disabled = draft.length >= maxControls;
    for (const button of layer.children) {
      button.dataset.selected = String(Number(button.dataset.layoutIndex) === selected);
    }
  }

  function beginEdit() {
    if (!fullscreenConnected() || draft) return;
    gamesWereVisible = root.dataset.gameControls === "true";
    root.dataset.layoutEditing = "true";
    document.dispatchEvent(new CustomEvent("remote-layout-edit", {detail: {editing: true}}));
    if (document.pointerLockElement) document.exitPointerLock?.();
    if (!byId("keyboard-panel").hidden) byId("keyboard-close").click();
    if (!byId("text-entry").hidden) byId("text-close").click();
    if (!gamesWereVisible) gameToggle.click();
    layer.hidden = false;
    draft = saved ? saved.map((entry) => ({...entry})) : defaultLayout();
    draftIsDefault = saved === null;
    selected = 0;
    gameToggle.disabled = true;
    panel.hidden = false;
    toggle.setAttribute("aria-expanded", "true");
    renderLayout();
    panel.focus({preventScroll: true});
  }

  function endEdit(commit, restoreFocus = true) {
    if (!draft) return;
    if (commit) {
      saved = draftIsDefault ? null : draft.map((entry) => ({...entry}));
      try {
        if (saved) localStorage.setItem(storageKey, JSON.stringify(saved));
        else localStorage.removeItem(storageKey);
      } catch {}
    }
    draft = drag = null;
    root.dataset.layoutEditing = "false";
    panel.hidden = true;
    toggle.setAttribute("aria-expanded", "false");
    gameToggle.disabled = false;
    if (!commit && !gamesWereVisible && root.dataset.gameControls === "true") gameToggle.click();
    renderLayout();
    document.dispatchEvent(new CustomEvent("remote-layout-edit", {detail: {editing: false}}));
    if (restoreFocus && fullscreenConnected()) toggle.focus({preventScroll: true});
  }

  toggle.addEventListener("click", () => draft ? endEdit(false) : beginEdit());
  byId("layout-save").addEventListener("click", () => endEdit(true));
  byId("layout-cancel").addEventListener("click", () => endEdit(false));
  byId("layout-reset").addEventListener("click", () => {
    if (!draft) return;
    draft = defaultLayout();
    draftIsDefault = true;
    selected = 0;
    renderLayout();
  });
  add.addEventListener("click", () => {
    if (!draft || draft.length >= maxControls) return;
    const value = ["k:KeyE", "k:KeyF", "k:KeyR", "k:KeyQ", "k:KeyC", "k:KeyG"]
      .find((option) => !draft.some((entry) => entry.value === option)) ?? "k:KeyE";
    selected = draft.length;
    draft.push({value, x: 0.46 + selected % 3 * 0.065, y: 0.72 + selected % 2 * 0.13});
    draftIsDefault = false;
    renderLayout(true);
    layer.children[selected].focus({preventScroll: true});
  });
  remove.addEventListener("click", () => {
    if (!draft || selected < 0) return;
    draft.splice(selected, 1);
    selected = Math.min(selected, draft.length - 1);
    draftIsDefault = false;
    renderLayout(true);
    binding.disabled ? add.focus() : binding.focus();
  });
  binding.addEventListener("change", () => {
    if (!draft?.[selected] || !labels.has(binding.value)) return;
    draft[selected].value = binding.value;
    draftIsDefault = false;
    applyBinding(layer.children[selected], binding.value);
  });

  layer.addEventListener("pointerdown", (event) => {
    const button = event.target.closest("[data-layout-index]");
    if (!draft || !button || drag || (event.button !== 0 && event.pointerType !== "touch")) return;
    event.preventDefault();
    select(Number(button.dataset.layoutIndex));
    const rect = button.getBoundingClientRect();
    drag = {
      button,
      pointer: event.pointerId,
      offsetX: event.clientX - (rect.left + rect.width / 2),
      offsetY: event.clientY - (rect.top + rect.height / 2),
    };
    try { button.setPointerCapture(event.pointerId); } catch {}
  });
  document.addEventListener("pointermove", (event) => {
    if (drag?.pointer !== event.pointerId) return;
    const area = layer.getBoundingClientRect();
    const entry = draft[Number(drag.button.dataset.layoutIndex)];
    const x = clamp((event.clientX - drag.offsetX - area.left) / Math.max(1, area.width));
    const y = clamp((event.clientY - drag.offsetY - area.top) / Math.max(1, area.height));
    if (Math.abs(entry.x - x) + Math.abs(entry.y - y) < 0.001) return;
    Object.assign(entry, {x, y});
    draftIsDefault = false;
    moveButton(drag.button, entry);
  });
  for (const eventName of ["pointerup", "pointercancel", "lostpointercapture"]) {
    document.addEventListener(eventName, (event) => {
      if (drag?.pointer === event.pointerId) drag = null;
    });
  }
  layer.addEventListener("click", (event) => {
    const button = event.target.closest("[data-layout-index]");
    if (draft && button) select(Number(button.dataset.layoutIndex));
  });
  layer.addEventListener("keydown", (event) => {
    const button = event.target.closest("[data-layout-index]");
    if (!draft || !button) return;
    const directions = {ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, -1], ArrowDown: [0, 1]};
    const direction = directions[event.key];
    if (!direction) return;
    event.preventDefault();
    const index = Number(button.dataset.layoutIndex);
    const entry = draft[index];
    entry.x = clamp(entry.x + direction[0] * 0.025);
    entry.y = clamp(entry.y + direction[1] * 0.025);
    draftIsDefault = false;
    select(index);
    moveButton(button, entry);
  });

  const observer = new MutationObserver(() => {
    if (draft && !fullscreenConnected()) endEdit(false, false);
    else renderLayout();
  });
  observer.observe(root, {attributes: true, attributeFilter: ["data-immersive", "data-game-controls"]});
  observer.observe(document.body, {attributes: true, attributeFilter: ["data-state"]});
})();
