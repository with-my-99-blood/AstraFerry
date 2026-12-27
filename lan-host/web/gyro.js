"use strict";

const AstraGyro = (() => {
  // Inputs are angular velocities in degrees/s around the device's natural
  // X/Y axes. Rotate into screen coordinates before applying the user's gain.
  function rotate(x, y, angle) {
    switch ((angle + 360) % 360) {
      case 90: return [-y, x];
      case 180: return [-x, -y];
      case 270: return [y, -x];
      default: return [x, y];
    }
  }

  function create() {
    let previous, orientation, calibration, biasX = 0, biasY = 0;
    function reset() { previous = undefined; calibration = undefined; }
    function calibrate() {
      reset();
      calibration = {n: 0, x: 0, y: 0};
    }
    function sample(t, x, y, angle, gain, invert, aiming) {
      if (![t, x, y, angle, gain].every(Number.isFinite) || Math.max(Math.abs(x), Math.abs(y)) > 2000) {
        reset();
        return;
      }
      if (calibration) {
        const c = calibration;
        if (!c.n) { c.start = t; c.angle = angle; }
        if (Math.hypot(x, y) > 3 || c.angle !== angle || t - c.start > 2000) {
          reset();
          return {state: "retry"};
        }
        c.n++;
        c.x += x;
        c.y += y;
        if (t - c.start >= 700 && c.n >= 8) {
          biasX = c.x / c.n;
          biasY = c.y / c.n;
          reset();
          return {state: "calibrated"};
        }
        return {state: "calibrating"};
      }
      const dt = t - previous;
      previous = aiming ? t : undefined;
      const turned = orientation !== angle;
      orientation = angle;
      if (!aiming || turned || !(dt > 0 && dt <= 80)) return;
      const [pitch, yaw] = rotate(x - biasX, y - biasY, angle);
      const speed = v => Math.abs(v) < 0.35 ? 0 : Math.max(-720, Math.min(720, v)) * gain;
      const vx = speed(-yaw);
      const vy = speed(invert ? pitch : -pitch);
      // 12 relative mouse counts per degree or full stick at 120 degrees/s.
      return {dx: vx * dt * 0.012, dy: vy * dt * 0.012, stick: [vx / 120, vy / 120]};
    }
    return {sample, reset, calibrate};
  }
  return {create, rotate};
})();

if (typeof module !== "undefined") module.exports = AstraGyro;
else (() => {
  const toggle = $("gyro-toggle");
  const gain = $("gyro-gain");
  const gate = $("gyro-ads");
  const invert = $("gyro-invert");
  const output = $("gyro-stick");
  const status = $("gyro-status");
  const model = AstraGyro.create();
  let resultUntil = 0, enabled = false, focused = true, timeout, generation = 0, stick, lastAt;
  function say(text) {
    const label = uiText(text);
    if (status.textContent !== label) status.textContent = label;
  }
  const pressed = button => button.getAttribute("aria-pressed") === "true";
  function reset() {
    model.reset();
    stick = undefined;
  }
  function stop() {
    generation++;
    clearTimeout(timeout);
    if (enabled && linkedApp) location.href = "remoteinput://devices/gyro-off";
    enabled = false;
    window.removeEventListener("devicemotion", motion);
    toggle.setAttribute("aria-pressed", "false");
    $("gyro-options").hidden = true;
    reset();
    say("");
  }
  function unavailable() {
    stop();
    say("未收到陀螺仪数据，请检查传感器、权限或使用配对后的安卓客户端。");
  }
  function receive(t, x, y, angle) {
    if (!enabled || !focused || document.hidden || ![t, x, y, angle].every(Number.isFinite)) return;
    clearTimeout(timeout);
    const usingStick = pressed(output);
    const hasPad = session?.padState === "connected";
    const held = owners.has("b:2") || (hasPad && window.astraPad.leftTrigger() >= 64);
    const aiming = active() && $("session-menu").hidden && (!pressed(gate) || held);
    const result = model.sample(t, x, y, angle, gain.valueAsNumber, pressed(invert), aiming);
    stick = undefined;
    if (result?.state) {
      resultUntil = performance.now() + 1600;
      say(result.state === "calibrating" ? "校准中，请静置手机…" :
        result.state === "retry" ? "手机发生移动，请静置后重试。" : "校准完成");
      return;
    }
    if (performance.now() < resultUntil && !aiming) return;
    if (usingStick && !hasPad) {
      say("右摇杆模式需要先连接手柄。");
      return;
    }
    say(pressed(gate) ? "按住鼠标右键或左扳机时生效" : "收起菜单后持续生效");
    if (!result) return;
    if (usingStick) {
      stick = result.stick;
      lastAt = performance.now();
    } else if (result.dx || result.dy) addMotion(result.dx, result.dy, 1);
  }
  function motion(e) {
    receive(e.timeStamp, e.rotationRate?.beta, e.rotationRate?.gamma,
      screen.orientation?.angle ?? window.orientation ?? 0);
  }
  toggle.addEventListener("click", async () => {
    if (enabled) return stop();
    const token = ++generation;
    if (!linkedApp) {
      if (!window.isSecureContext || !window.DeviceMotionEvent) return unavailable();
      try {
        if (typeof DeviceMotionEvent.requestPermission === "function" &&
            await DeviceMotionEvent.requestPermission() !== "granted") throw new Error();
      } catch {
        if (token === generation) unavailable();
        return;
      }
    }
    if (token !== generation || !session) return;
    enabled = true;
    toggle.setAttribute("aria-pressed", "true");
    $("gyro-options").hidden = false;
    say("正在读取陀螺仪…");
    timeout = setTimeout(unavailable, 3000);
    if (linkedApp) location.href = "remoteinput://devices/gyro-on";
    else window.addEventListener("devicemotion", motion);
  });
  for (const button of [gate, output, invert]) button.addEventListener("click", () => {
    button.setAttribute("aria-pressed", String(!pressed(button)));
    reset();
  });
  gain.addEventListener("input", () => { $("gyro-value").value = gain.valueAsNumber.toFixed(1) + "×"; });
  $("gyro-calibrate").addEventListener("click", () => {
    stick = undefined;
    model.calibrate();
    say("校准中，请静置手机…");
  });
  window.addEventListener("blur", () => { focused = false; reset(); });
  window.addEventListener("focus", () => { focused = true; reset(); });
  document.addEventListener("visibilitychange", reset);
  window.addEventListener("pagehide", stop);
  window.astraGyro = {
    stop, reset, receive, unavailable,
    stick: () => stick && performance.now() - lastAt < 80 ? stick : undefined
  };
})();
