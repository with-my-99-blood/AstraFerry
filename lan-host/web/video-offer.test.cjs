const test = require('node:test');
const assert = require('node:assert/strict');
const {create} = require('./video-offer.js');

const sdp = [
  'v=0', 'm=video 9 UDP/TLS/RTP/SAVPF 96 108 114',
  'a=rtpmap:96 VP8/90000', 'a=rtpmap:108 H264/90000',
  'a=fmtp:108 level-asymmetry-allowed=1;packetization-mode=1;profile-level-id=42e01f',
  'a=rtpmap:114 H264/90000', 'a=fmtp:114 packetization-mode=0;profile-level-id=42e01f',
  'm=audio 9 UDP/TLS/RTP/SAVPF 111', 'a=rtpmap:111 opus/48000/2',
  'a=fmtp:111 profile-level-id=42e01f', '',
].join('\r\n');
const original = {type: 'offer', sdp};
const pc = {createOffer: async () => original};
const quality = {videoWidth: 1920, videoFPS: 60, videoBitrateKbps: 12000, videoProfile: 'quality'};

test('only advertise verified H264 packetization mode one, preserve other media', async () => {
  let queried;
  const {offer, original: fallback} = await create(pc, quality, {decodingInfo: async config => {
    queried = config; return {supported: true, smooth: true};
  }});
  assert.equal(fallback, original);
  assert.equal(queried.video.width, 1920);
  assert.equal(queried.video.framerate, 60);
  assert.equal(queried.video.bitrate, 12000000);
  assert.match(queried.video.contentType, /42e02a$/);
  assert.match(offer.sdp, /a=fmtp:108 .*profile-level-id=42e02a\r\n/);
  assert.match(offer.sdp, /a=fmtp:114 packetization-mode=0;profile-level-id=42e01f/);
  assert.match(offer.sdp, /a=fmtp:111 profile-level-id=42e01f/);
  assert.equal(original.sdp, sdp);
});

test('720p60 uses level 3.2 and higher existing levels are preserved', async () => {
  const {offer} = await create(pc, {...quality, videoWidth: 1280}, {decodingInfo: async () => ({supported: true, smooth: true})});
  assert.match(offer.sdp, /profile-level-id=42e020/);
  const higher = {...original, sdp: sdp.replace('profile-level-id=42e01f', 'profile-level-id=42e02a')};
  assert.equal((await create({createOffer: async () => higher}, quality,
    {decodingInfo: async () => ({supported: true, smooth: true})})).offer, higher);
});

test('1440p60, 1080p120 and 1440p120 advertise verified levels 5.1 and 5.2', async () => {
  for (const [info, wantHex] of [
    [{videoWidth: 2560, videoFPS: 60, videoBitrateKbps: 20000, videoProfile: 'ultra'}, '42e033'],
    [{videoWidth: 1920, videoFPS: 120, videoBitrateKbps: 25000, videoProfile: 'custom'}, '42e033'],
    [{videoWidth: 2560, videoFPS: 120, videoBitrateKbps: 30000, videoProfile: 'custom'}, '42e034'],
  ]) {
    let queried;
    const {offer} = await create(pc, info, {decodingInfo: async config => {
      queried = config; return {supported: true, smooth: true};
    }});
    assert.equal(queried.video.width, info.videoWidth);
    assert.equal(queried.video.framerate, info.videoFPS);
    assert.match(queried.video.contentType, new RegExp(wantHex + '$'));
    assert.match(offer.sdp, new RegExp('a=fmtp:108 .*profile-level-id=' + wantHex + '\\r\\n'));
  }
});

test('missing, unsupported, unsmooth and failed capabilities keep original offer', async () => {
  for (const capabilities of [null, {decodingInfo: async () => ({supported: false, smooth: true})},
    {decodingInfo: async () => ({supported: true, smooth: false})}, {decodingInfo: async () => {throw Error('unsupported API');}}]) {
    assert.equal((await create(pc, quality, capabilities)).offer, original);
  }
  assert.equal((await create(pc, {...quality, videoProfile: 'compatible'},
    {decodingInfo: async () => {throw Error('must not query');}})).offer, original);
});

test('hung capability query does not prevent pairing', async () => {
  const started = Date.now();
  assert.equal((await create(pc, quality, {decodingInfo: () => new Promise(() => {})})).offer, original);
  assert.ok(Date.now() - started < 2500);
});
