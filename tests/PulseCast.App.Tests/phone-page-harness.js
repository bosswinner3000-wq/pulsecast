// Runs the phone page script against a fake browser. Usage: node harness.js page.html allow|deny
const fs = require('fs');
const vm = require('vm');
const assert = require('assert');

const html = fs.readFileSync(process.argv[2], 'utf8');
const deny = process.argv[3] === 'deny';
let down = false, hang = false, rejectAudio = false;
const script = html.slice(html.lastIndexOf('<script>') + 8, html.lastIndexOf('</script>'));

const els = {};
const el = id => els[id] || (els[id] = {
  id, textContent: '', className: '', hidden: false, disabled: false, value: '720p',
  videoWidth: 64, videoHeight: 48, handlers: {},
  addEventListener(n, f) { this.handlers[n] = f; },
  play() { return Promise.resolve(); }
});
const timers = [];
const posts = [];
const asked = [];
let state = { hidden: false, inUse: true, epoch: 0 };
let node = null, micStopped = 0, camStopped = 0, clock = 1000;

function stream(kind) {
  const track = { stop() { if (kind === 'a') micStopped++; else camStopped++; }, addEventListener() {} };
  return { getTracks: () => [track], getVideoTracks: () => [track], getAudioTracks: () => [track] };
}
class Ctx {
  constructor() { this.state = 'running'; this.sampleRate = 48000; this.audioWorklet = { addModule: async () => {} }; this.destination = {}; }
  resume() { return Promise.resolve(); }
  createMediaStreamSource() { return { connect() {}, disconnect() {} }; }
}
class Worklet {
  constructor() { this.port = {}; node = this; }
  connect() {} disconnect() {}
}
const sandbox = {
  console, Object, Math, String, Promise, Error, Int16Array, URLSearchParams, AbortController,
  Date: { now: () => clock }, performance: { now: () => clock },
  setTimeout: (f, ms) => { timers.push({ f, due: clock + (ms || 0) }); return timers.length; },
  clearTimeout: id => { if (timers[id - 1]) timers[id - 1].f = null; },
  sessionStorage: { getItem: () => 'token', setItem() {}, removeItem() {} },
  location: { hash: '', search: '' }, history: { replaceState() {} },
  AudioContext: Ctx, AudioWorkletNode: Worklet,
  document: {
    getElementById: el, addEventListener() {}, visibilityState: 'visible',
    createElement: () => ({ getContext: () => ({ drawImage() {} }), toBlob: done => done({}) })
  },
  navigator: { mediaDevices: { getUserMedia: async c => {
    asked.push(c);
    if (c.audio) {
      if (deny) { const e = new Error('denied'); e.name = 'NotAllowedError'; throw e; }
      return stream('a');
    }
    return stream('v');
  } } },
  fetch: async (url, o) => {
    if (hang) return new Promise(() => {});
    if (down) throw new Error('unreachable');
    posts.push({ path: url.split('/').pop(), headers: o.headers, body: o.body });
    if (rejectAudio && url.endsWith('/audio')) return { ok: false, status: 400, text: async () => 'no' };
    const data = Object.assign({}, state);
    return { ok: true, status: 200, json: async () => data };
  }
};
sandbox.window = sandbox;
sandbox.isSecureContext = true;
sandbox.addEventListener = () => {};

const settle = async () => { for (let i = 0; i < 20; i++) await new Promise(r => setImmediate(r)); };
async function tick(ms = 70) {
  clock += ms;
  const due = timers.filter(t => t.f && t.due <= clock);
  due.forEach(t => { const f = t.f; t.f = null; if (f) f(); });
  await settle();
}
const count = p => posts.filter(x => x.path === p).length;
async function speak() { clock += 21; node.port.onmessage({ data: new Float32Array(1024).fill(0.5) }); await settle(); }

(async () => {
  vm.runInNewContext(script, sandbox);
  await tick();
  el('start').handlers.click();
  await settle();
  assert.strictEqual(asked[0].audio, false, 'camera is requested on its own');
  assert.ok(asked[1].audio && asked[1].video === false, 'mic is requested on its own');

  if (deny) {
    for (let i = 0; i < 5; i++) await tick();
    assert.ok(count('frame') >= 4, 'video keeps flowing');
    assert.strictEqual(count('audio'), 0);
    assert.strictEqual(camStopped, 0);
    assert.match(el('micStatus').textContent, /blocked.*Video is still on/);
    assert.match(el('status').textContent, /Sending video/);
    assert.strictEqual(el('mic').textContent, 'Turn on mic');
    assert.strictEqual(el('mic').disabled, false);
    return;
  }

  await tick();
  await speak();
  const frame = posts.find(p => p.path === 'frame'), audio = posts.find(p => p.path === 'audio');
  assert.ok(Number(frame.headers['X-PulseCast-Time']) > 0);
  assert.strictEqual(audio.headers['X-PulseCast-Session'], 'token');
  assert.strictEqual(audio.headers['X-PulseCast-Epoch'], '0');
  assert.strictEqual(audio.headers['X-PulseCast-Rate'], '48000');
  assert.strictEqual(new Int16Array(audio.body)[0], 16383);

  el('mic').handlers.click();
  assert.strictEqual(micStopped, 1);
  assert.strictEqual(camStopped, 0);
  el('mic').handlers.click();
  await settle();
  assert.strictEqual(el('mic').textContent, 'Mute mic');

  if (process.argv[3] === 'pc-mute') {
    state.micMuted = true;
    await tick();
    assert.match(el('micStatus').textContent, /Muted on your PC/);
    state.micMuted = false;
    await speak();
    assert.strictEqual(el('micStatus').textContent, 'Your mic is on.');
    rejectAudio = true;
    await speak();
    assert.strictEqual(el('micStatus').textContent, 'Your mic is on.', 'one rejection is ignored');
    for (let i = 0; i < 10; i++) await speak();
    assert.match(el('micStatus').textContent, /not receiving/);
    rejectAudio = false;
    await speak();
    assert.strictEqual(el('micStatus').textContent, 'Your mic is on.');
    return;
  }

  if (process.argv[3] === 'drift') {
    // The audio clock runs 500 ppm slow for two minutes.
    const span = 1024 * 1000 / 48000;
    for (let i = 0; i < 5600; i++) {
      clock += span * 1.0005;
      node.port.onmessage({ data: new Float32Array(1024) });
      await new Promise(r => setImmediate(r));
      if (posts.length > 50) posts.splice(0, 40);
    }
    await settle();
    const end = Number(posts.filter(p => p.path === 'audio').pop().headers['X-PulseCast-Time']) / 1000 + span;
    assert.ok(Math.abs(clock - end) < 5, 'audio stamps follow the video clock: ' + (clock - end));
    return;
  }

  if (process.argv[3] === 'lost') {
    down = true;
    await tick();
    clock += 5000;
    await tick();
    assert.strictEqual(camStopped, 0, 'a short drop keeps the camera');
    down = false;
    const before = posts.length;
    await tick(1000);
    assert.ok(posts.length > before, 'contact resumed');
    hang = true;
    await tick();
    clock += 12000;
    await tick();
    assert.strictEqual(camStopped, 0);
    clock += 4000;
    await tick();
    assert.strictEqual(camStopped, 1);
    assert.strictEqual(micStopped, 2);
    assert.match(el('status').textContent, /Lost contact/);
    return;
  }

  state = { hidden: true, inUse: true, epoch: 1 };
  await speak();
  assert.strictEqual(micStopped, 2, 'hiding turns the mic off');
  if (process.argv[3] === 'lost-after-hide') {
    down = true;
    await tick();
    await tick(12000);
    assert.strictEqual(camStopped, 0);
    await tick(4000);
    assert.strictEqual(camStopped, 1, 'contact loss still stops the camera');
    return;
  }
  await tick();
  assert.strictEqual(camStopped, 1);
})().catch(e => { console.error(e); process.exit(1); });
