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
  const presetSelect = byId("layout-preset");
  const applyPresetButton = byId("layout-apply-preset");
  const opacity = byId("layout-opacity");
  const opacityValue = byId("layout-opacity-value");
  const shape = byId("layout-shape");
  const styleAll = byId("layout-style-all");
  const sizeSlider = byId("layout-key-size");
  const sizeValue = byId("layout-key-size-value");
  const sizeAllButton = byId("layout-size-all");
  const shareCode = byId("profile-code");
  const profiles = byId("profile-select");
  const nameField = byId("profile-name");
  const profileError = byId("profile-error");
  let editing;
  let blocked = false;
  const maxControls = 18;
  const labels = new Map([
    ["w:wasd", uiText("方向轮盘")],
    ["b:0", uiText("左键")],
    ["b:1", uiText("中键")],
    ["b:2", uiText("右键")],
    ["s:up", uiText("上滚 ↑")],
    ["s:down", uiText("下滚 ↓")],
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

  let library;
  try {
    library = RemoteInputGuard.readProfiles(localStorage, labels, uiText("我的布局"));
  } catch {
    blocked = true;
    library = {active: 0, items: [{name: "Default", entries: null}]};
  }
  let saved = library.items[library.active].entries;
  let draft = null;
  let selected = -1;
  let drag = null;
  let gamesWereVisible = false;
  let draftIsDefault = false;
  let renderedEntries;

  function message(text) {
    profileError.textContent = text;
    profileError.hidden = !text;
    if (text) foldTools(false);
    return false;
  }

  function checkpoint() {
    const name = nameField.value.trim();
    if (!name || editing.items.some((p, i) => i !== editing.active && p.name === name)) {
      profiles.value = String(editing.active);
      return message(uiText("请填写唯一的方案名称"));
    }
    editing.items[editing.active] = {name, entries: draftIsDefault ? null : draft};
    return true;
  }

  function switchTo(index) {
    shareCode.value = "";
    byId("profile-share").open = false;
    editing.active = index;
    const item = editing.items[index];
    profiles.replaceChildren(...editing.items.map((p, i) => new Option(p.name, String(i))));
    profiles.value = String(index);
    nameField.value = item.name;
    byId("profile-delete").disabled = editing.items.length === 1;
    byId("profile-import").disabled = byId("profile-new").disabled = byId("profile-copy").disabled = editing.items.length >= 20;
    draftIsDefault = item.entries === null;
    draft = item.entries?.map(entry => ({...entry})) ?? defaultLayout();
    presetSelect.value = "";
    selected = 0;
    message("");
    renderLayout(true);
  }

  profiles.addEventListener("change", () => {
    if (draft && checkpoint()) switchTo(Number(profiles.value));
  });
  function appendProfile(entries) {
    let i = 1;
    while (editing.items.some(p => p.name === uiText("布局 ") + i)) i++;
    editing.items.push({name: uiText("布局 ") + i, entries});
    switchTo(editing.items.length - 1);
    nameField.select();
  }
  byId("profile-export").addEventListener("click", () => {
    if (!draft) return;
    try {
      shareCode.value = RemoteInputGuard.exportLayout(draft, labels);
      message("");
      shareCode.focus();
      shareCode.select();
    } catch {
      message(uiText("无法导出当前布局"));
    }
  });
  byId("profile-import").addEventListener("click", () => {
    if (!draft || editing.items.length >= 20 || !checkpoint()) return;
    let entries;
    try {
      entries = RemoteInputGuard.importLayout(shareCode.value, labels);
    } catch {
      return message(uiText("布局代码无效或版本不支持"));
    }
    appendProfile(entries);
  });
  for (const id of ["profile-copy", "profile-new"]) {
    byId(id).addEventListener("click", () => {
      if (!draft || editing.items.length >= 20 || !checkpoint()) return;
      appendProfile(id === "profile-new" ? null : editing.items[editing.active].entries);
    });
  }
  byId("profile-delete").addEventListener("click", () => {
    if (!draft || editing.items.length <= 1) return;
    editing.items.splice(editing.active, 1);
    switchTo(Math.min(editing.active, editing.items.length - 1));
  });

  const localSettings = document.body.dataset.state === "settings";
  if (localSettings) {
    panel.querySelector(".layout-kicker").textContent = uiText("离线编辑 · 仅保存在此设备");
  }

  function fullscreenConnected() {
    return root.dataset.immersive === "true" && (localSettings || document.body.dataset.state === "connected");
  }

  function clamp(value) {
    return Math.max(0, Math.min(1, value));
  }

  function defaultLayout() {
    const area = layer.getBoundingClientRect();
    const isWheel = root.dataset.moveMode === "wheel";
    const items = [];
    if (isWheel) {
      const wheel = byId("move-wheel");
      if (wheel) {
        const rect = wheel.getBoundingClientRect();
        if (rect.width > 0 && rect.height > 0) {
          items.push({
            value: "w:wasd",
            x: clamp((rect.left + rect.width / 2 - area.left) / Math.max(1, area.width)),
            y: clamp((rect.top + rect.height / 2 - area.top) / Math.max(1, area.height)),
            scale: RemoteInputGuard.DEFAULT_LAYOUT_SCALE,
          });
        }
      }
    }
    const wasdKeys = new Set(["KeyW", "KeyA", "KeyS", "KeyD"]);
    for (const button of root.querySelectorAll(".movement [data-key], .mouse-buttons [data-button], .mouse-buttons [data-scroll]")) {
      if (isWheel && wasdKeys.has(button.dataset.key)) continue;
      const rect = button.getBoundingClientRect();
      const value = button.dataset.key ? "k:" + button.dataset.key :
        button.dataset.button ? "b:" + button.dataset.button : "s:" + button.dataset.scroll;
      items.push({
        value,
        x: clamp((rect.left + rect.width / 2 - area.left) / Math.max(1, area.width)),
        y: clamp((rect.top + rect.height / 2 - area.top) / Math.max(1, area.height)),
        scale: RemoteInputGuard.DEFAULT_LAYOUT_SCALE,
      });
    }
    return items;
  }

  function moveButton(button, entry) {
    const scale = RemoteInputGuard.clampLayoutScale(entry.scale);
    button.style.setProperty("--layout-x", entry.x * 100 + "%");
    button.style.setProperty("--layout-y", entry.y * 100 + "%");
    button.dataset.shape = entry.shape ?? "";
    button.style.setProperty("--key-opacity", String(entry.opacity ?? 1));
    button.style.setProperty("--key-scale", String(scale));
  }

  function applyBinding(button, value) {
    const label = labels.get(value);
    delete button.dataset.key;
    delete button.dataset.button;
    delete button.dataset.wheel;
    delete button.dataset.scroll;
    button.classList.remove("layout-wheel", "move-wheel", "scroll-btn");
    if (value === "w:wasd") {
      button.title = label;
      button.classList.remove("modifier");
      button.classList.add("layout-wheel", "move-wheel");
      button.replaceChildren();
      for (const [code, text, cls] of [
        ["KeyW", "W", "wheel-dir-w"],
        ["KeyA", "A", "wheel-dir-a"],
        ["KeyS", "S", "wheel-dir-s"],
        ["KeyD", "D", "wheel-dir-d"],
      ]) {
        const dir = document.createElement("span");
        dir.className = "wheel-dir " + cls;
        dir.dataset.dir = code;
        dir.setAttribute("aria-hidden", "true");
        dir.textContent = text;
        button.append(dir);
      }
      const knob = document.createElement("span");
      knob.className = "move-wheel-knob";
      knob.setAttribute("aria-hidden", "true");
      button.append(knob);
      if (!draft) button.dataset.wheel = "wasd";
      return;
    }
    button.textContent = label;
    button.title = label;
    button.classList.toggle("modifier", label.length > 2 || value.startsWith("b:") || value.startsWith("s:"));
    button.classList.toggle("scroll-btn", value.startsWith("s:"));
    if (!draft) {
      if (value.startsWith("k:")) button.dataset.key = value.slice(2);
      else if (value.startsWith("b:")) button.dataset.button = value.slice(2);
      else if (value.startsWith("s:")) button.dataset.scroll = value.slice(2);
    }
  }

  const wasdBindings = new Set(["k:KeyW", "k:KeyA", "k:KeyS", "k:KeyD"]);

  function renderLayout(force = false) {
    const entries = draft ?? saved;
    const visible = fullscreenConnected() && root.dataset.gameControls === "true" && entries !== null;
    root.dataset.customLayout = String(visible);
    root.dataset.customWheel = String(visible && entries.some((entry) => entry.value === "w:wasd"));
    root.dataset.customWasd = String(visible && entries.some((entry) => wasdBindings.has(entry.value)));
    layer.hidden = !visible;
    // Status changes can occur while a player is holding a button. Keep its
    // DOM node and pointer capture intact unless the layout itself changes.
    if (!visible || (!force && renderedEntries === entries)) return;
    renderedEntries = entries;
    drag = null;
    delete panel.dataset.dragging;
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

  function syncSizeControls(entry) {
    const scale = entry ? RemoteInputGuard.clampLayoutScale(entry.scale) : RemoteInputGuard.DEFAULT_LAYOUT_SCALE;
    opacity.disabled = styleAll.disabled = !entry;
    shape.disabled = !entry || entry.value === "w:wasd";
    shape.value = entry?.shape ?? "";
    opacity.value = String(Math.round((entry?.opacity ?? 1) * 100));
    opacityValue.textContent = opacity.value + "%";
    sizeSlider.disabled = !entry;
    sizeAllButton.disabled = !draft?.length;
    sizeSlider.value = String(scale);
    sizeValue.textContent = scale.toFixed(2) + "×";
  }

  function select(index) {
    selected = draft[index] ? index : -1;
    const entry = draft[selected];
    binding.disabled = remove.disabled = !entry;
    binding.value = entry?.value ?? "";
    add.disabled = draft.length >= maxControls;
    syncSizeControls(entry);
    for (const button of layer.children) {
      button.dataset.selected = String(Number(button.dataset.layoutIndex) === selected);
    }
  }

  function applySelectedPreset() {
    if (!draft || !presetSelect.value) return;
    const preset = RemoteInputGuard.getLayoutPreset(presetSelect.value, root.dataset.moveMode);
    if (!preset) return;
    draft = preset;
    draftIsDefault = false;
    selected = 0;
    renderLayout(true);
  }

  function foldTools(folded) {
    panel.dataset.folded = String(folded);
    const button = byId("layout-fold");
    button.textContent = folded ? uiText("布局工具") : uiText("收起");
    button.setAttribute("aria-expanded", String(!folded));
    panel.scrollTop = 0;
  }

  function dockTools(bottom) {
    panel.dataset.dock = bottom ? "bottom" : "top";
    byId("layout-dock").textContent = bottom ? uiText("移到顶部") : uiText("移到底部");
  }

  byId("layout-fold").addEventListener("click", () => foldTools(panel.dataset.folded !== "true"));
  byId("layout-dock").addEventListener("click", () => dockTools(panel.dataset.dock !== "bottom"));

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
    editing = {active: library.active, items: library.items.slice()};
    gameToggle.disabled = true;
    delete panel.dataset.dragging;
    foldTools(!localSettings);
    dockTools(false);
    panel.hidden = false;
    toggle.setAttribute("aria-expanded", "true");
    switchTo(editing.active);
    if (blocked) message(uiText("无法读取布局，已停止写入"));
    panel.focus({preventScroll: true});
  }

  function endEdit(commit, restoreFocus = true) {
    if (!draft) return;
    if (commit) {
      if (blocked) return message(uiText("无法读取布局，已停止写入"));
      if (!checkpoint()) return;
      try {
        library = RemoteInputGuard.saveProfiles(localStorage, editing, labels);
        saved = library.items[library.active].entries;
      } catch {
        return message(uiText("保存失败，请检查存储空间"));
      }
    }
    shareCode.value = "";
    editing = null;
    draft = drag = null;
    root.dataset.layoutEditing = "false";
    panel.hidden = true;
    toggle.setAttribute("aria-expanded", "false");
    gameToggle.disabled = false;
    if (!commit && !gamesWereVisible && root.dataset.gameControls === "true") gameToggle.click();
    renderLayout();
    document.dispatchEvent(new CustomEvent("remote-layout-edit", {detail: {editing: false}}));
    if (restoreFocus && !localSettings && fullscreenConnected()) toggle.focus({preventScroll: true});
  }

  toggle.addEventListener("click", () => draft ? endEdit(false) : beginEdit());
  byId("layout-save").addEventListener("click", () => endEdit(true));
  byId("layout-cancel").addEventListener("click", () => endEdit(false));
  byId("layout-reset").addEventListener("click", () => {
    if (!draft) return;
    draft = defaultLayout();
    draftIsDefault = true;
    presetSelect.value = "";
    selected = 0;
    renderLayout(true);
  });
  presetSelect.addEventListener("change", applySelectedPreset);
  applyPresetButton.addEventListener("click", applySelectedPreset);
  document.addEventListener("remote-move-mode-change", () => {
    if (!draft) return;
    if (draftIsDefault) {
      draft = defaultLayout();
      selected = draft.length ? Math.min(Math.max(selected, 0), draft.length - 1) : -1;
      renderLayout(true);
    } else if (presetSelect.value) {
      applySelectedPreset();
    }
  });
  function applyAppearance(all) {
    if (!draft?.[selected]) return;
    draftIsDefault = false;
    opacityValue.textContent = opacity.value + "%";
    draft.forEach((entry, index) => {
      if (!all && index !== selected) return;
      entry.opacity = opacity.valueAsNumber / 100;
      if (!shape.disabled && entry.value !== "w:wasd") entry.shape = shape.value;
      moveButton(layer.children[index], entry);
    });
  }
  opacity.addEventListener("input", () => applyAppearance(false));
  shape.addEventListener("change", () => applyAppearance(false));
  styleAll.addEventListener("click", () => applyAppearance(true));
  sizeSlider.addEventListener("input", () => {
    if (!draft?.[selected]) return;
    const scale = RemoteInputGuard.clampLayoutScale(sizeSlider.valueAsNumber);
    draft[selected].scale = scale;
    draftIsDefault = false;
    sizeValue.textContent = scale.toFixed(2) + "×";
    moveButton(layer.children[selected], draft[selected]);
  });
  sizeAllButton.addEventListener("click", () => {
    if (!draft?.length) return;
    const scale = RemoteInputGuard.clampLayoutScale(sizeSlider.valueAsNumber);
    draft.forEach((entry, index) => {
      entry.scale = scale;
      if (layer.children[index]) moveButton(layer.children[index], entry);
    });
    draftIsDefault = false;
    sizeValue.textContent = scale.toFixed(2) + "×";
  });
  add.addEventListener("click", () => {
    if (!draft || draft.length >= maxControls) return;
    const value = ["k:KeyE", "k:KeyF", "k:KeyR", "k:KeyQ", "k:KeyC", "k:KeyG"]
      .find((option) => !draft.some((entry) => entry.value === option)) ?? "k:KeyE";
    selected = draft.length;
    draft.push({
      value,
      x: 0.46 + selected % 3 * 0.065,
      y: 0.72 + selected % 2 * 0.13,
      scale: RemoteInputGuard.DEFAULT_LAYOUT_SCALE,
    });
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
    syncSizeControls(draft[selected]);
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
    if (!panel.dataset.dragging) {
      panel.dataset.dragging = "true";
      foldTools(true);
    }
    Object.assign(entry, {x, y});
    draftIsDefault = false;
    moveButton(drag.button, entry);
  });
  for (const eventName of ["pointerup", "pointercancel", "lostpointercapture"]) {
    document.addEventListener(eventName, (event) => {
      if (drag?.pointer !== event.pointerId) return;
      if (panel.dataset.dragging) {
        const rect = drag.button.getBoundingClientRect();
        const area = layer.getBoundingClientRect();
        dockTools(rect.top + rect.bottom < area.top + area.bottom);
        delete panel.dataset.dragging;
      }
      drag = null;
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
