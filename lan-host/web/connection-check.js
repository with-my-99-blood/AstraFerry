"use strict";

// Build the shareable line exclusively from fixed categories. Never include exceptions,
// request URLs, SDP, candidate strings, device labels or credentials.
const ConnectionCheck = (() => {
  const steps = {
    browser: ["浏览器能力", "Browser", "请更新浏览器或 Android 系统 WebView。", "Update your browser or Android System WebView."],
    host: ["访问主机", "Reach host", "检查电脑是否在等待连接。确认同一路由器或同一组网，再运行电脑端「连接自检」。", "Check that the host is waiting. Use the same router or VPN and run Check connection on the PC."],
    code: ["配对码", "Pairing code", "从电脑「临时连接」复制当前配对码，勿输入 Windows 密码。", "Use the current code from Temporary connection, never a Windows password."],
    claim: ["自建配对", "Pairing service", "检查自建服务是否在线，使用电脑上的新一次性码。", "Check the pairing service and use a fresh one-time code."],
    gather: ["建立本地连接", "Local WebRTC", "检查网络权限和 VPN 路由，重新连接。", "Check network permissions and VPN routing, then retry."],
    offer: ["请求控制", "Request control", "确认主机仍在运行，检查当前地址和配对授权。", "Check that the host is running and verify the address and pairing."],
    transport: ["直连通道", "WebRTC transport", "检查防火墙和组网路由。访客网络可能隔离设备，可试电脑热点。", "Check firewall and VPN routes. Guest Wi-Fi may isolate devices. Try a PC hotspot."],
    input: ["键鼠就绪确认", "Input handshake", "检查电脑是否锁屏或正在等待 Windows 确认。", "Check for a locked PC or a Windows prompt."],
    live: ["会话中断", "Session lost", "检查网络切换、电脑休眠和主机状态，然后重连。", "Check network changes, PC sleep and host status, then reconnect."],
    video: ["接收画面", "Video", "请在电脑检查采集组件，调低画质或改用兼容编码后重连。", "Check capture components on the PC, lower quality or choose a compatible encoder and reconnect."],
  };
  const fixes = {
    401: ["授权或配对码失效，请重新获取。", "Authorization or code expired. Pair again."],
    403: ["请核对主机地址、网络和配对权限。", "Verify host address, network and pairing permission."],
    409: ["请先断开另一台控制设备。", "Disconnect the other controller first."],
    429: ["尝试次数过多，请稍后再试。", "Too many attempts. Wait before retrying."],
    495: ["请先在电脑核实身份，再用「添加手机」重新扫码。", "Verify the PC locally before scanning again with Add phone."],
    503: ["请检查主机窗口中的错误提示。", "Check errors in the host window."],
    507: ["请解锁手机并重新添加设备。", "Unlock the phone and add it again."],
    504: ["检查组网和防火墙，手机服务使用主端口加 1。", "Check VPN and firewall. The app service uses the host port plus one."],
    521: ["请在电脑运行「连接自检」，检查手机服务端口。", "Run Check connection on the PC and check the phone service port."],
  };
  function describe(s, app, english) {
    const step = typeof s.step === "string" && Object.prototype.hasOwnProperty.call(steps, s.step) ? s.step : "host";
    const status = Number.isInteger(s.offerStatus) && s.offerStatus >= 400 && s.offerStatus <= 599 ? s.offerStatus : 0;
    const index = english ? 1 : 0;
    const fix = (step === "claim" || s.rendezvous && step === "offer") && status !== 429 ? null : fixes[status];
    const mode = app ? "Android" : s.rendezvous ? "Relay" : "Web";
    const attempt = [1, 2, 3].includes(s.attempt) ? s.attempt : 0;
    return {
      title: steps[step][index],
      hint: fix ? fix[index] : steps[step][2 + index],
      report: "AstraFerry / " + mode + " / " + step + " / " + (status || "-") + " / retry " + attempt,
    };
  }
  return {describe};
})();
if (typeof module !== "undefined") module.exports = ConnectionCheck;
