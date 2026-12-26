"use strict";

function createKeyButton(code) {
  const button = document.createElement("button");
  button.type = "button";
  button.className = "key";
  button.dataset.key = code;
  button.textContent = keyNames[code] ?? code.replace(/^(Key|Digit)/, "").replace(/^Numpad/, uiText("小键 "));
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
        {code: "Backspace", label: "⌫", cls: "mkey-fn", flex: 1.45, noHint: true, aria: uiText("退格")},
      ]},
      {cls: "mobile-row", keys: [
        {layer: "sym", label: uiText("符"), cls: "mkey-fn", flex: 1.25, aria: uiText("切换到符号键盘")},
        {layer: "num", label: "123", cls: "mkey-fn", flex: 1.35, aria: uiText("切换到数字与功能键")},
        {code: "Comma", label: ",", flex: 1, aria: uiText("逗号，长按感叹号")},
        {code: "Space", label: uiText("空格"), cls: "mkey-space", flex: 2.7, noHint: true, aria: uiText("空格")},
        {code: "Period", label: ".", flex: 1, aria: uiText("句号，长按问号")},
        {action: "ime", cls: "mkey-fn mkey-ime", flex: 1.35, aria: uiText("中英切换（Shift）")},
        {code: "Enter", label: "↵", cls: "mkey-fn mkey-enter", flex: 1.45, noHint: true, aria: uiText("回车")},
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
        {code: "ArrowUp", label: "↑", cls: "mkey-fn", noHint: true, aria: uiText("方向上")},
        {code: "CapsLock", label: "Caps", cls: "mkey-small mkey-fn", noHint: true},
        {code: "Backspace", label: "⌫", cls: "mkey-fn", flex: 1.35, noHint: true, aria: uiText("退格")},
      ]},
      {cls: "mobile-row", keys: [
        {layer: "sym", label: uiText("符"), cls: "mkey-fn", flex: 1.25, aria: uiText("切换到符号键盘")},
        {layer: "abc", label: "ABC", cls: "mkey-fn", flex: 1.35, aria: uiText("返回字母键盘")},
        {code: "ArrowLeft", label: "←", cls: "mkey-fn", flex: 1, noHint: true, aria: uiText("方向左")},
        {code: "ArrowDown", label: "↓", cls: "mkey-fn", flex: 1, noHint: true, aria: uiText("方向下")},
        {code: "ArrowRight", label: "→", cls: "mkey-fn", flex: 1, noHint: true, aria: uiText("方向右")},
        {code: "Space", label: uiText("空格"), cls: "mkey-space", flex: 2.05, noHint: true, aria: uiText("空格")},
        {code: "Enter", label: "↵", cls: "mkey-fn mkey-enter", flex: 1.45, noHint: true, aria: uiText("回车")},
      ]},
    ];
  } else {
    const symKey = (ch) => ({label: ch, tapCodes: mobileSymMap[ch], aria: uiText("符号 ") + ch});
    rows = [
      {cls: "mobile-row", keys: ["!", "@", "#", "$", "%", "^", "&", "*", "(", ")"].map(symKey)},
      {cls: "mobile-row", keys: ["-", "_", "=", "+", "[", "]", "{", "}", "\\", "|"].map(symKey)},
      {cls: "mobile-row", keys: [
        ...["~", "`", ";", ":", "'", "\"", "<", ">"].map(symKey),
        {code: "Backspace", label: "⌫", cls: "mkey-fn", flex: 1.45, noHint: true, aria: uiText("退格")},
      ]},
      {cls: "mobile-row", keys: [
        {layer: "abc", label: "ABC", cls: "mkey-fn", flex: 1.35, aria: uiText("返回字母键盘")},
        {layer: "num", label: "123", cls: "mkey-fn", flex: 1.25, aria: uiText("切换到数字键盘")},
        symKey(","),
        {code: "Space", label: uiText("空格"), cls: "mkey-space", flex: 2.2, noHint: true, aria: uiText("空格")},
        symKey("."),
        symKey("/"),
        symKey("?"),
        {code: "Enter", label: "↵", cls: "mkey-fn mkey-enter", flex: 1.45, noHint: true, aria: uiText("回车")},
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
  if (imeStatus) imeStatus.textContent = uiText("中文选词后自动发送，退格与回车实时同步。");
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
    imeStatus.textContent = uiText("已发送：") + preview;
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
  if (value.length > 160) throw new Error(uiText("内容较长，请分段发送。"));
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
        throw new Error(uiText("文字中有无法发送的控制字符。"));
      }
      const bytes = encoder.encode(character);
      if (text.length + bytes.length > 16) flush();
      text.push(...bytes);
    }
  }
  flush();
  if (packets.length > 32) throw new Error(uiText("内容较长，请分段发送。"));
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
    textStatus.textContent = uiText("请先选定输入法里的文字。");
    return;
  }
  if (owners.size) {
    resetInput(session);
    textStatus.textContent = uiText("已请求释放按键，请再点一次发送。");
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
  textStatus.textContent = uiText("已发送");
});
