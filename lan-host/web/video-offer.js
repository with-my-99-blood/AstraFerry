"use strict";

// Advertise a higher H.264 receive level only after the browser confirms that
// this exact WebRTC format and requested workload can be decoded smoothly.
// Keep the original offer available for browsers that reject the new level.
(() => {
  async function create(pc, info, capabilities = globalThis.navigator?.mediaCapabilities) {
    const original = await pc.createOffer();
    if (!capabilities?.decodingInfo || !info?.videoWidth || !info?.videoFPS ||
        info.videoProfile === "compatible") return {offer: original, original};
    const width = Math.min(2560, Math.max(320, info.videoWidth));
    const height = Math.floor(width * 9 / 32) * 2;
    const fps = Math.min(120, Math.max(1, info.videoFPS));
    const bitrateKbps = Math.min(40000, Math.max(100, info.videoBitrateKbps || 5000));
    const blocks = Math.ceil(width / 16) * Math.ceil(height / 16);
    const mbps = blocks * fps;
    const levels = [
      ["1f", 3600, 108000, 14000],
      ["20", 5120, 216000, 20000],
      ["28", 8192, 245760, 20000],
      ["29", 8192, 245760, 50000],
      ["2a", 8704, 522240, 50000],
      ["32", 22080, 589824, 135000],
      ["33", 36864, 983040, 240000],
      ["34", 36864, 2073600, 240000],
    ];
    const picked = levels.find(([, fs, rate, br]) => blocks <= fs && mbps <= rate && bitrateKbps <= br);
    const level = picked ? picked[0] : "34";
    const profile = "42e0" + level;
    let timer;
    try {
      const result = await Promise.race([
        capabilities.decodingInfo({type: "webrtc", video: {
          contentType: "video/H264;level-asymmetry-allowed=1;packetization-mode=1;profile-level-id=" + profile,
          width, height, framerate: fps, bitrate: bitrateKbps * 1000,
        }}),
        new Promise(resolve => { timer = setTimeout(() => resolve(null), 1200); }),
      ]);
      if (!result?.supported || !result.smooth) return {offer: original, original};
      const sections = original.sdp.split(/(?=^m=)/m);
      const sdp = sections.map(section => {
        if (!section.startsWith("m=video ")) return section;
        const payloads = new Set(Array.from(section.matchAll(/^a=rtpmap:(\d+) H264\/90000\r?$/gmi), match => match[1]));
        return section.replace(/^a=fmtp:(\d+) (.+)\r?$/gm, (line, payload, parameters) => {
          if (!payloads.has(payload) || !/(?:^|;)packetization-mode=1(?:;|\r?$)/.test(parameters)) return line;
          const match = parameters.match(/(?:^|;)profile-level-id=(42e0[0-9a-f]{2})(?:;|\r?$)/i);
          // Do not lower an existing higher receive level or change a profile.
          if (!match || parseInt(match[1].slice(4), 16) >= parseInt(level, 16)) return line;
          return line.replace(/profile-level-id=42e0[0-9a-f]{2}/i, "profile-level-id=" + profile);
        });
      }).join("");
      return {offer: sdp === original.sdp ? original : {type: original.type, sdp}, original};
    } catch {
      return {offer: original, original};
    } finally {
      clearTimeout(timer);
    }
  }
  const api = {create};
  globalThis.RemoteVideoOffer = api;
  if (typeof module !== "undefined" && module.exports) module.exports = api;
})();
