"use strict";

function syncControllerSensors() {
  if (!linkedApp) return;
  const pad = $("pad-toggle").getAttribute("aria-pressed") === "true";
  const gyro = $("gyro-toggle").getAttribute("aria-pressed") === "true";
  location.href = "remoteinput://devices/" + (Number(pad) + 2 * Number(gyro));
}

const AstraPad = (() => {
  // W3C Standard Gamepad order, with analog triggers in separate bytes.
  const bits = [4096, 8192, 16384, 32768, 256, 512, 0, 0, 32, 16, 64, 128, 1, 2, 4, 8];
  const clamp = v => Number.isFinite(v) ? Math.max(-1, Math.min(1, v)) : 0;

  function stick(x, y, dead) {
    x = clamp(x);
    y = clamp(y);
    const length = Math.hypot(x, y);
    if (length <= dead) return [0, 0];
    const scale = (Math.min(1, length) - dead) / ((1 - dead) * length);
    const signed = v => Math.round(v * scale * (v < 0 ? 32768 : 32767)) || 0;
    return [signed(x), signed(-y)];
  }

  function packet(epoch, pad, dead = 0.12, gyro) {
    const bytes = new Uint8Array(pad ? 18 : 6);
    const view = new DataView(bytes.buffer);
    bytes.set([1, pad ? 9 : 10]);
    view.setUint32(2, epoch, true);
    if (!pad) return bytes;
    const value = i => pad.buttons[i]?.value ?? pad.buttons[i];
    let buttons = 0;
    bits.forEach((mask, i) => {
      if (pad.buttons[i]?.pressed || clamp(value(i)) >= 0.5) buttons |= mask;
    });
    view.setUint16(6, buttons, true);
    for (let i = 0; i < 2; i++) {
      bytes[8 + i] = Math.round(255 * Math.max(0, clamp(value(6 + i))));
      let [x, y] = stick(pad.axes[i * 2], pad.axes[i * 2 + 1], dead);
      if (i === 1 && gyro) {
        const mix = (base, v) => Math.max(-32768, Math.min(32767, base + Math.round(clamp(v) * 32767)));
        x = mix(x, gyro[0]);
        y = mix(y, -gyro[1]);
      }
      view.setInt16(10 + i * 4, x, true);
      view.setInt16(12 + i * 4, y, true);
    }
    return bytes;
  }

  function select(list, index) {
    return Array.from(list).find(pad => pad?.connected && pad.mapping === "standard" &&
      (index === undefined || pad.index === index));
  }

  // The first snapshot must be at rest, including after a desktop pause.
  function atRest(bytes) {
    return !bytes[6] && !bytes[7] && bytes[8] < 12 && bytes[9] < 12 &&
      bytes.subarray(10).every(value => !value);
  }

  return {stick, packet, select, atRest};
})();

if (typeof module !== "undefined") module.exports = AstraPad;
else (() => {
  const toggle = $("pad-toggle");
  const status = $("pad-status");
  const dead = $("pad-dead");
  let enabled = false, index, epoch, last, nativePad, raf;
  let sentAt = 0, statusAt = 0, focused = true;
  const say = text => {
    if (status.textContent !== text) status.textContent = text;
  };
  function detach() {
    const s = session;
    const attached = last && s?.ready && s.epoch === epoch;
    index = last = epoch = undefined;
    if (s) s.padState = "";
    if (attached) sendControl(s, AstraPad.packet(s.epoch));
  }

  function stop() {
    if (!enabled) return;
    enabled = false;
    cancelAnimationFrame(raf);
    toggle.setAttribute("aria-pressed", "false");
    $("pad-options").hidden = true;
    nativePad = undefined;
    syncControllerSensors();
    detach();
    say("");
  }

  function update(t) {
    if (!enabled) return;
    raf = requestAnimationFrame(update);
    const s = session;
    if (!active() || !focused || document.hidden || !s.gamepad) {
      detach();
      say(uiText("手柄已暂停"));
      return;
    }
    if (epoch !== s.epoch || (last && t - sentAt > 450)) detach();
    let pads;
    try {
      pads = linkedApp ? [nativePad] : navigator.getGamepads();
    } catch {
      detach();
      say(uiText("浏览器无法读取手柄，请用配对后的安卓客户端或安全连接。"));
      return;
    }
    const pad = AstraPad.select(pads, index);
    if (!pad) {
      detach();
      say(uiText("请连接标准手柄，按一下按键后松开。"));
      return;
    }
    index = pad.index;
    epoch = s.epoch;
    const bytes = AstraPad.packet(epoch, pad, dead.valueAsNumber / 100, last && window.astraGyro?.stick());
    if ((!last || s.padState === "center") && !AstraPad.atRest(bytes)) {
      last = undefined;
      say(uiText("请松开按键和扳机，让摇杆回中。"));
      return;
    }
    const changed = !last || bytes.some((v, i) => last[i] !== v);
    if (!last || t - sentAt >= (changed ? 15 : 100)) {
      if (s.control.bufferedAmount > 2048) {
        detach();
        return;
      }
      if (!sendControl(s, bytes)) return;
      last = bytes;
      sentAt = t;
    }
    if (t - statusAt < 100) return;
    statusAt = t;
    if (s.padState === "unavailable") {
      say(uiText("电脑无法创建手柄，请检查 ViGEmBus 和空闲手柄槽位。"));
    } else {
      const label = s.padState === "connected" ? uiText("手柄已连接") : uiText("正在连接手柄…");
      say(label + " · LT " + Math.round(bytes[8] / 2.55) + "% · RT " + Math.round(bytes[9] / 2.55) + "%");
    }
  }

  toggle.addEventListener("click", () => {
    if (enabled) return stop();
    if (!session?.gamepad) {
      say(uiText("请在电脑普通模式勾选允许手柄转发，再启动连接。"));
      return;
    }
    enabled = true;
    toggle.setAttribute("aria-pressed", "true");
    $("pad-options").hidden = false;
    syncControllerSensors();
    raf = requestAnimationFrame(update);
  });
  dead.addEventListener("input", () => { $("pad-value").value = dead.value + "%"; });
  window.addEventListener("gamepaddisconnected", e => {
    if (!linkedApp && index === e.gamepad.index) detach();
  });
  window.addEventListener("blur", () => { focused = false; detach(); });
  window.addEventListener("focus", () => { focused = true; });
  document.addEventListener("visibilitychange", () => { if (document.hidden) detach(); });
  window.addEventListener("pagehide", stop);

  window.astraPad = {
    stop,
    leftTrigger: () => last?.[8] ?? 0,
    receive(id, axes, buttons) {
      if (!enabled || !linkedApp) return;
      nativePad = axes ? {index: id, connected: true, mapping: "standard", axes, buttons} : undefined;
      if (!nativePad) detach();
    }
  };
})();
