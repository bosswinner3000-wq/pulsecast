// Runs the remote page script against a fake browser. Usage: node harness.js page.html scenario
const fs = require('fs');
const vm = require('vm');
const assert = require('assert');

const html = fs.readFileSync(process.argv[2], 'utf8');
const script = html.slice(html.lastIndexOf('<script>') + 8, html.lastIndexOf('</script>'));

const els = {};
function make(id, tag) {
  return els[id] = {
    id, textContent: tag ? tag[2] : '', hidden: !!tag && / hidden/.test(tag[1]), disabled: false, attrs: {}, handlers: {},
    classList: { toggle() {} },
    addEventListener(n, f) { this.handlers[n] = f; },
    setAttribute(k, v) { this.attrs[k] = v; },
    getAttribute(k) { return this.attrs[k]; },
    focus() {}
  };
}
for (const m of html.matchAll(/<(\w+)([^>]*)>([^<]*)/g)) {
  const id = / id="([^"]+)"/.exec(m[2]);
  if (id) { const e = make(id[1], [m[0], m[2], m[3]]); e.button = m[1] === 'button'; }
}
const layout = make('layout0');
layout.button = true; layout.textContent = 'Camera'; layout.attrs['data-layout'] = 'Camera';
const el = id => { assert.ok(els[id], 'missing element ' + id); return els[id]; };

let state = { streaming: false, streamStatus: 'Not streaming', layout: 'Screen', micMuted: false, desktopMuted: false,
  privacyOff: false, replayEnabled: false, studioEnabled: false, virtualCameraEnabled: false, alsoSendTo: null };
let reply = {};
let down = false;
const sent = [];
let poll;
const sandbox = {
  console, Object, Math, String, Promise, Error, TypeError, JSON, URLSearchParams, AbortController, encodeURIComponent,
  setTimeout: () => 1, clearTimeout() {}, setInterval: f => { poll = f; return 1; }, clearInterval() {},
  location: { search: '?code=ABC234' },
  document: {
    getElementById: el,
    querySelectorAll: q => q === 'button' ? Object.values(els).filter(e => e.button) : [layout]
  },
  fetch: async (url, o) => {
    if (down) throw new TypeError('Failed to fetch');
    let data = state;
    if (o && o.body) { sent.push(JSON.parse(o.body)); data = Object.assign({}, state, reply); }
    return { ok: true, status: 200, text: async () => JSON.stringify(data) };
  }
};
const settle = async () => { for (let i = 0; i < 20; i++) await new Promise(r => setImmediate(r)); };
const click = async id => { el(id).handlers.click(); await settle(); };
const refresh = async next => { Object.assign(state, next); poll(); await settle(); };
const live = { streaming: true, streamStatus: 'Streaming' };
const idle = { streaming: false, streamStatus: 'Not streaming' };
const text = id => el(id).textContent;

const scenarios = {
  async confirm() {
    await refresh({ service: 'Twitch' });
    assert.strictEqual(el('goLive').hidden, false);
    assert.strictEqual(el('stop').hidden, true);
    await click('goLive');
    assert.strictEqual(sent.length, 0, 'one tap must not go live');
    assert.strictEqual(el('confirmBox').hidden, false);
    assert.match(text('confirmText'), /Go live on Twitch\?/);
    await click('confirmNo');
    assert.strictEqual(sent.length, 0);
    assert.strictEqual(el('confirmBox').hidden, true);
    await click('goLive');
    await click('confirmYes');
    assert.strictEqual(sent[0].action, 'go-live');

    await refresh(live);
    assert.strictEqual(el('goLive').hidden, true);
    assert.strictEqual(el('stop').hidden, false);
    await click('stop');
    assert.strictEqual(sent.length, 1);
    assert.match(text('confirmText'), /End the stream\?/);
    await refresh(idle);
    assert.strictEqual(el('confirmBox').hidden, true, 'a stale question closes');
    await refresh({ privacyOff: true });
    await click('goLive');
    assert.match(text('confirmText'), /hidden/);
  },
  async hide() {
    assert.strictEqual(text('privacyOff'), 'Hide everything');
    await refresh(live);
    assert.strictEqual(text('privacyOff'), 'Hide and end stream');
    await click('privacyOff');
    assert.deepStrictEqual(sent, [{ action: 'set-privacy-off', privacyOff: true }]);
    await refresh(Object.assign({ recordOnly: true }, live));
    assert.strictEqual(text('privacyOff'), 'Hide and end recording');
  },
  async mute() {
    await refresh({ micMuted: true, phoneMicMuted: false });
    assert.match(text('muteStatus'), /Mic muted/);
    assert.match(text('muteStatus'), /Computer sound on/);
    assert.match(text('muteStatus'), /Phone mic on/);
    assert.strictEqual(text('muteMic'), 'Mic muted');
    assert.strictEqual(text('muteDesktop'), 'Mute computer sound');
    await refresh({ micMuted: false, desktopMuted: true });
    assert.match(text('muteStatus'), /Mic on/);
    assert.strictEqual(text('muteMic'), 'Mute mic');
    assert.strictEqual(text('muteDesktop'), 'Computer sound muted');
  },
  async outputs() {
    assert.doesNotMatch(text('sessionStatus'), /virtual camera/);
    await refresh(Object.assign({ outputs: [{ name: 'main', state: 'Running' }, { name: 'second', state: 'Failed' }] }, live));
    assert.strictEqual(el('outputWarning').hidden, false);
    assert.match(text('outputWarning'), /Your second output stopped/);
    await refresh({ outputs: [{ name: 'main', state: 'Reconnecting' }, { name: 'second', state: 'Running' }] });
    assert.match(text('outputWarning'), /Your main output is reconnecting/);
    await refresh({ outputs: undefined, recordOnly: true, streaming: false, streamStatus: 'Not recording' });
    assert.strictEqual(el('outputWarning').hidden, true);
    assert.strictEqual(text('goLive'), 'Start recording');
    await click('goLive');
    assert.match(text('confirmText'), /Start recording\?/);
  },
  async feedback() {
    assert.strictEqual(el('saveReplay').hidden, true);
    assert.strictEqual(el('take').hidden, true);
    await refresh({ replayEnabled: true, studioEnabled: true });
    assert.strictEqual(el('saveReplay').hidden, false);
    assert.strictEqual(el('take').hidden, false);
    await click('saveReplay');
    assert.match(text('commandNotice'), /Replay saved/);
    reply = { commandError: 'Choose a layout first.' };
    await click('take');
    assert.strictEqual(text('errorBox'), 'Choose a layout first.');
    assert.strictEqual(text('commandNotice'), '');
    reply = {};
    await click('layout0');
    assert.match(text('commandNotice'), /Camera/);
    await click('muteMic');
    assert.match(text('commandNotice'), /Mic muted/);
  },
  async offline() {
    down = true;
    await refresh({});
    assert.doesNotMatch(text('errorBox'), /Failed to fetch/);
    assert.match(text('errorBox'), /new address/);
    assert.strictEqual(el('goLive').disabled, true);
    assert.strictEqual(el('muteMic').disabled, true);
    assert.strictEqual(el('privacyOff').disabled, false);
    down = false;
    await refresh({});
    assert.strictEqual(el('goLive').disabled, false);
    down = true;
    await click('muteMic');
    assert.strictEqual(el('muteMic').disabled, true);
  }
};

(async () => {
  vm.runInNewContext(script, sandbox);
  await settle();
  await scenarios[process.argv[3]]();
})().catch(e => { console.error(e); process.exit(1); });
