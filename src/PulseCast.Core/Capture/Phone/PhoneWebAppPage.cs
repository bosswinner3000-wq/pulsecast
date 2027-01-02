using System.Net;
using System.Text;

namespace PulseCast.App.Capture.Phone;

public sealed record PhoneWebAppPageModel(
    string PairingCode,
    IReadOnlyList<string> QualityOptions);

/// <summary>
/// No-install phone camera page served from the PC on local Wi-Fi. It sends JPEG frames
/// with ordinary HTTPS requests, which work in iOS Safari and Android Chrome.
/// </summary>
public static class PhoneWebAppPage
{
    /// <summary>Shown on the Remote listener, which does not accept camera frames.</summary>
    internal static readonly string MovedHtml = PulseCast.App.Branding.BrandAssets.BrandPage(
        "<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\" />"
        + "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\" /><title>PulseCast</title></head>"
        + "<body style=\"background:#0b1116;color:#ebf2f6;font-family:system-ui,sans-serif;padding:16px\">"
        + "<h1>PulseCast</h1><p>To use your phone as a camera, click Use my phone in PulseCast on your PC and scan the QR code.</p>"
        + "</body></html>");

    internal const string AudioWorkletPath = "/phone-audio.js";

    /// <summary>Hands microphone samples to the page in blocks of about 20 ms.</summary>
    internal const string AudioWorklet = """
        registerProcessor('pulsecast-mic', class extends AudioWorkletProcessor {
          constructor() { super(); this.block = new Float32Array(1024); this.filled = 0; }
          process(inputs) {
            const input = inputs[0] && inputs[0][0];
            if (!input) return true;
            for (let i = 0; i < input.length; i++) {
              this.block[this.filled++] = input[i];
              if (this.filled === this.block.length) {
                this.port.postMessage(this.block);
                this.block = new Float32Array(1024);
                this.filled = 0;
              }
            }
            return true;
          }
        });
        """;

    public static string RenderHtml(PhoneWebAppPageModel model) => PulseCast.App.Branding.BrandAssets.BrandPage(RenderPage(model));

    private static string RenderPage(PhoneWebAppPageModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var qualities = model.QualityOptions is { Count: > 0 }
            ? model.QualityOptions
            : new[] { "720p", "1080p" };

        var options = new StringBuilder();
        foreach (var q in qualities)
        {
            var safe = WebUtility.HtmlEncode(q);
            options.Append("<option value=\"").Append(safe).Append("\">").Append(safe).Append("</option>");
        }

        var code = WebUtility.HtmlEncode(model.PairingCode?.Trim() ?? string.Empty);
        var qualityOptions = options.ToString();

        // $$""" : single braces are literal CSS/JS; {{name}} is interpolation.
        return $$"""
            <!DOCTYPE html>
            <html lang="en">
            <head>
              <meta charset="utf-8" />
              <meta name="viewport" content="width=device-width, initial-scale=1" />
              <meta name="color-scheme" content="dark" />
              <meta name="apple-mobile-web-app-capable" content="yes" />
              <link rel="icon" href="data:," />
              <title>PulseCast — Your phone</title>
              <style>
                :root { color-scheme: dark; --bg:#0b1116; --fg:#ebf2f6; --muted:#c5d2da; --accent:#33d3c0; --focus:#f4fbff; --danger:#ffb4b4; }
                * { box-sizing: border-box; }
                [hidden] { display: none !important; }
                body { margin:0; font-family: "Segoe UI", system-ui, sans-serif; background:var(--bg); color:var(--fg); line-height: 1.45; }
                main { width: min(100%, 720px); margin: 0 auto; padding: 16px; }
                h1 { font-size: 1.25rem; margin: 0 0 4px; }
                .muted { color: var(--muted); font-size: 0.95rem; }
                #view { display:block; width: 100%; height: 50vh; background: #000; border-radius: 12px; margin: 12px 0; object-fit: contain; }
                .controls { display: flex; flex-wrap: wrap; gap: 8px; align-items: center; margin-top: 8px; }
                button, select, input { font: inherit; min-height: 44px; padding: 10px 14px; border-radius: 8px; border: 1px solid #6b8496; background: #19232c; color: var(--fg); }
                input { width: 10em; text-transform: uppercase; letter-spacing: 0.15em; }
                button.primary { background: var(--accent); color: #082223; border-color: var(--accent); font-weight: 600; }
                button:disabled { opacity: 0.6; }
                button:focus-visible, select:focus-visible, input:focus-visible { outline: 3px solid var(--focus); outline-offset: 2px; }
                #status { margin-top: 12px; min-height: 1.2em; }
                #status.reconnecting { color: #f0c674; }
                #status.error { color: var(--danger); }
                @media (max-width: 360px) { main { padding: 12px; } button, select, input { width: 100%; } }
                @media (prefers-reduced-motion: reduce) { * { transition: none !important; animation: none !important; } }
              </style>
            </head>
            <body>
              <main>
                <h1>PulseCast</h1>
                <p class="muted">Use your phone as a camera and microphone. Video and sound go only to your PC.</p>
                <form id="pair" class="controls" hidden>
                  <label for="code">Code shown on your PC</label>
                  <input id="code" value="{{code}}" maxlength="12" autocomplete="off" autocapitalize="characters" spellcheck="false" required />
                  <button type="submit" class="primary">Connect</button>
                </form>
                <section id="camera" hidden>
                  <video id="view" playsinline muted autoplay aria-label="Your camera view"></video>
                  <div class="controls">
                    <button type="button" id="start" class="primary">Start camera</button>
                    <button type="button" id="flip" disabled>Flip camera</button>
                    <button type="button" id="mic" disabled>Mute mic</button>
                    <label class="muted" for="quality">Quality</label>
                    <select id="quality">{{qualityOptions}}</select>
                  </div>
                </section>
                <p id="status" class="muted" role="status" aria-live="polite">Connecting…</p>
                <p id="micStatus" class="muted" role="status" aria-live="polite"></p>
              </main>
              <script>
                (function () {
                  const $ = id => document.getElementById(id);
                  const status = $('status'), video = $('view'), startBtn = $('start'), flipBtn = $('flip'), quality = $('quality');
                  const canvas = document.createElement('canvas');
                  const ctx = canvas.getContext('2d');
                  const frameGap = 1000 / {{PhoneCameraFeed.MaxFramesPerSecond}};
                  let session = null, stream = null, facing = 'environment', hidden = false;
                  let opening = false, wanted = false, lock = null, timer = null, busy = false;
                  let epoch = null, startedAt = null, lastContact = 0, cutOff = false, watchdog = null;
                  const lostLimit = 15000;
                  const micBtn = $('mic'), micStatus = $('micStatus');
                  let audioCtx = null, mic = null, micRun = 0, micMuted = false, micOpening = false, pcMuted = false;

                  try { session = sessionStorage.getItem('pcSession'); } catch (e) {}
                  function keep(value) {
                    session = value;
                    try { if (value) sessionStorage.setItem('pcSession', value); else sessionStorage.removeItem('pcSession'); } catch (e) {}
                  }

                  function say(text, kind) {
                    const cls = kind || 'muted';
                    if (status.textContent !== text) status.textContent = text;
                    if (status.className !== cls) status.className = cls;
                  }

                  async function post(path, body, extra) {
                    const abort = new AbortController();
                    const limit = setTimeout(() => abort.abort(), 5000);
                    try {
                      const headers = Object.assign(session ? { 'X-PulseCast-Session': session } : {}, extra);
                      if (path === 'frame') headers['X-PulseCast-Epoch'] = String(startedAt);
                      const res = await fetch('/api/phone/' + path, { method: 'POST', headers, body: body || '', signal: abort.signal, cache: 'no-store' });
                      return res.ok ? { data: await res.json() } : { code: res.status, text: await res.text() };
                    } finally { clearTimeout(limit); }
                  }

                  function showPairing(text, kind) {
                    wanted = false;
                    stopCamera();
                    keep(null);
                    $('camera').hidden = true;
                    $('pair').hidden = false;
                    say(text, kind);
                  }

                  function showCamera() {
                    $('pair').hidden = true;
                    $('camera').hidden = false;
                    say('Tap Start camera to send video to your PC.');
                    schedule(0);
                  }

                  async function pair(code) {
                    say('Connecting…');
                    try {
                      const r = await post('pair', code);
                      if (!r.data) { showPairing(r.text, 'error'); return; }
                      keep(r.data.session);
                      epoch = r.data.epoch;
                      pcMuted = !!r.data.micMuted;
                      liveMic();
                      $('code').value = '';
                      showCamera();
                    } catch (e) {
                      showPairing('Could not reach your PC. Check that both are on the same Wi-Fi and try again.', 'error');
                    }
                  }

                  const micros = ms => String(Math.max(0, Math.round(ms * 1000)));

                  // Created during the tap, because iPhone browsers keep audio off otherwise.
                  function unlockAudio() {
                    const Ctx = window.AudioContext || window.webkitAudioContext;
                    if (!Ctx) return;
                    try {
                      if (!audioCtx) audioCtx = new Ctx();
                      if (audioCtx.state !== 'running') audioCtx.resume().catch(() => {});
                    } catch (e) { audioCtx = null; }
                  }

                  function showMic(text) {
                    micBtn.disabled = !stream || micOpening;
                    micBtn.textContent = mic ? 'Mute mic' : 'Turn on mic';
                    if (text !== undefined) micStatus.textContent = text;
                  }

                  function liveMic() {
                    if (!mic) return;
                    const text = pcMuted ? 'Muted on your PC. Unmute the phone mic there to be heard.'
                      : mic.rejected >= 5 ? 'Your PC is not receiving your sound. Tap Mute mic, then Turn on mic.'
                      : 'Your mic is on.';
                    if (micStatus.textContent !== text) showMic(text);
                  }

                  function stopMic(text) {
                    micRun++;
                    micOpening = false;
                    if (mic) {
                      mic.stream.getTracks().forEach(t => t.stop());
                      mic.pending = [];
                      try { mic.node.port.onmessage = null; mic.source.disconnect(); mic.node.disconnect(); } catch (e) {}
                      mic = null;
                    }
                    showMic(text === undefined ? '' : text);
                  }

                  // Asked for separately from the camera, so refusing the mic leaves video running.
                  async function startMic() {
                    if (mic || micOpening || !stream) return;
                    if (micMuted) { showMic('Your mic is muted.'); return; }
                    const run = ++micRun, started = startedAt;
                    let next = null;
                    micOpening = true;
                    showMic('Allow microphone access if your phone asks.');
                    try {
                      unlockAudio();
                      if (!audioCtx || !audioCtx.audioWorklet) throw new Error('unsupported');
                      if (!audioCtx.pulsecastReady) {
                        await audioCtx.audioWorklet.addModule('{{AudioWorkletPath}}');
                        audioCtx.pulsecastReady = true;
                        if (run !== micRun) return;
                      }
                      next = await navigator.mediaDevices.getUserMedia({ video: false, audio: { channelCount: 1, echoCancellation: false } });
                      if (run !== micRun) { next.getTracks().forEach(t => t.stop()); return; }
                      audioCtx.resume().catch(() => {});
                      const m = { stream: next, epoch: started, rate: Math.round(audioCtx.sampleRate), pending: [], count: 0, base: null, total: 0, first: 0, sending: false, rejected: 0 };
                      m.source = audioCtx.createMediaStreamSource(next);
                      m.node = new AudioWorkletNode(audioCtx, 'pulsecast-mic', { numberOfInputs: 1, numberOfOutputs: 1, channelCount: 1, channelCountMode: 'explicit' });
                      m.node.port.onmessage = e => { if (mic === m) hear(m, e.data); };
                      m.source.connect(m.node);
                      m.node.connect(audioCtx.destination);
                      next.getAudioTracks()[0].addEventListener('ended', () => {
                        if (mic === m) stopMic('The mic stopped. Video is still on. Tap Turn on mic to try again.');
                      });
                      mic = m;
                      micOpening = false;
                      liveMic();
                    } catch (e) {
                      if (next) next.getTracks().forEach(t => t.stop());
                      if (run !== micRun) return;
                      micOpening = false;
                      micMuted = true;
                      showMic(e && e.name === 'NotAllowedError'
                        ? 'Mic access was blocked. Video is still on. To add sound, allow the microphone in your browser settings and tap Turn on mic.'
                        : 'The mic could not start. Video is still on.');
                    }
                  }

                  function hear(m, block) {
                    // Count samples for an even timeline, anchored to the clock that stamps video.
                    const seen = performance.now() - (m.total + block.length) * 1000 / m.rate;
                    if (m.base === null || seen < m.base || seen - m.base > 200) {
                      if (m.base !== null && seen - m.base > 200) { m.pending = []; m.count = 0; }
                      m.base = seen;
                    } else m.base += Math.min(seen - m.base, block.length * 1000 / m.rate * 0.002);
                    if (!m.count) m.first = m.total;
                    m.total += block.length;
                    const pcm = new Int16Array(block.length);
                    for (let i = 0; i < block.length; i++) pcm[i] = Math.max(-1, Math.min(1, block[i])) * 32767;
                    m.pending.push(pcm);
                    m.count += pcm.length;
                    while (m.count > m.rate / 4) { const old = m.pending.shift(); m.count -= old.length; m.first += old.length; }
                    sendAudio(m);
                  }

                  async function sendAudio(m) {
                    if (m.sending || !m.count || mic !== m) return;
                    const body = new Int16Array(m.count);
                    let at = 0;
                    for (const part of m.pending) { body.set(part, at); at += part.length; }
                    const time = m.base + m.first * 1000 / m.rate;
                    m.pending = []; m.count = 0; m.sending = true;
                    try {
                      const r = await post('audio', body.buffer, { 'X-PulseCast-Epoch': String(m.epoch), 'X-PulseCast-Time': micros(time), 'X-PulseCast-Rate': String(m.rate) });
                      if (mic === m && (r.code === 401 || (r.data && (r.data.hidden || r.data.epoch !== m.epoch)))) {
                        stopMic();
                        // The watchdog keeps running until the video loop stops the camera.
                        schedule(0);
                      } else if (mic === m) {
                        m.rejected = r.data ? 0 : m.rejected + 1;
                        if (r.data) pcMuted = !!r.data.micMuted;
                        liveMic();
                      }
                    } catch (e) {
                      // The video loop reports the lost connection.
                    } finally {
                      m.sending = false;
                      if (mic === m) sendAudio(m);
                    }
                  }

                  function stopCamera() {
                    stopMic();
                    clearTimeout(watchdog);
                    if (stream) stream.getTracks().forEach(t => t.stop());
                    stream = null;
                    video.srcObject = null;
                    canvas.width = 0;
                    startBtn.textContent = 'Start camera';
                    flipBtn.disabled = true;
                    showMic();
                    if (lock) { lock.release().catch(() => {}); lock = null; }
                  }

                  function longEdge() { return quality.value === '1080p' ? 1920 : 1280; }

                  async function startCamera() {
                    if (opening || hidden) return;
                    if (!window.isSecureContext || !navigator.mediaDevices || !navigator.mediaDevices.getUserMedia) {
                      wanted = false;
                      say('This browser will not share the camera on this connection. Open this address in Safari on iPhone or Chrome on Android.', 'error');
                      return;
                    }
                    opening = true;
                    wanted = true;
                    lastContact = Date.now(); cutOff = false;
                    startedAt = epoch;
                    stopCamera();
                    say('Loading camera… Allow camera access if your phone asks.');
                    const edge = longEdge();
                    try {
                      if (startedAt === null) {
                        const s = await post('status');
                        if (!s.data) throw new Error('status');
                        epoch = startedAt = s.data.epoch;
                        if (s.data.hidden) { wanted = false; return; }
                      }
                      let next;
                      try {
                        next = await navigator.mediaDevices.getUserMedia({ audio: false, video: { facingMode: facing, width: { ideal: edge }, height: { ideal: Math.round(edge * 9 / 16) } } });
                      } catch (e) {
                        if (e.name !== 'OverconstrainedError') throw e;
                        next = await navigator.mediaDevices.getUserMedia({ audio: false, video: true });
                      }
                      if (!wanted || hidden || !session) { next.getTracks().forEach(t => t.stop()); return; }
                      stream = next;
                      video.srcObject = stream;
                      next.getVideoTracks()[0].addEventListener('ended', () => {
                        if (stream !== next) return;
                        stopCamera();
                        say('The camera stopped. Tap Start camera to continue.', 'reconnecting');
                      });
                      video.play().catch(() => {});
                      startBtn.textContent = 'Stop camera';
                      flipBtn.disabled = false;
                      if (navigator.wakeLock) navigator.wakeLock.request('screen').then(l => { if (stream) lock = l; else l.release(); }).catch(() => {});
                      say('Sending video to your PC…');
                      schedule(0);
                      lastContact = Date.now();
                      watch();
                      startMic();
                    } catch (e) {
                      wanted = false;
                      say(e.name === 'NotAllowedError' ? 'Camera access was blocked. Allow the camera for this page in your browser settings, then tap Start camera.'
                        : e.name === 'NotFoundError' ? 'No camera was found on this device.'
                        : 'The camera could not start. Close other apps using it and try again.', 'error');
                    } finally { opening = false; }
                  }

                  function grab() {
                    const w = video.videoWidth, h = video.videoHeight;
                    if (!w || !h) return Promise.resolve(null);
                    const scale = Math.min(1, longEdge() / Math.max(w, h));
                    const cw = Math.max(2, Math.round(w * scale / 2) * 2), ch = Math.max(2, Math.round(h * scale / 2) * 2);
                    if (canvas.width !== cw) canvas.width = cw;
                    if (canvas.height !== ch) canvas.height = ch;
                    ctx.drawImage(video, 0, 0, cw, ch);
                    return new Promise(done => canvas.toBlob(done, 'image/jpeg', 0.7));
                  }

                  function tellStopped() {
                    if (stream || wanted || !session) return;
                    if (busy) { setTimeout(tellStopped, 50); return; }
                    post('stop').catch(() => {});
                  }

                  function schedule(ms) { clearTimeout(timer); timer = setTimeout(tick, ms); }

                  // A stopped PC looks like lost Wi-Fi, so give short drops time and then turn capture off.
                  function watch() {
                    clearTimeout(watchdog);
                    if (!stream) return;
                    const left = lostLimit - (Date.now() - lastContact);
                    if (left > 0) { watchdog = setTimeout(watch, left); return; }
                    wanted = false;
                    cutOff = true;
                    stopCamera();
                    lost('');
                  }

                  function lost(text) {
                    say(cutOff ? 'Lost contact with your PC, so your camera and mic are off. Check that Use my phone is on in PulseCast, then tap Start camera.' : text, 'reconnecting');
                  }

                  async function tick() {
                    if (!session) return;
                    if (busy) { schedule(frameGap); return; }
                    busy = true;
                    const began = Date.now();
                    let next = 1000;
                    try {
                      const current = stream;
                      const taken = performance.now();
                      const blob = current ? await grab() : null;
                      const sending = blob && stream === current;
                      const r = await post(sending ? 'frame' : 'status', sending ? blob : '', sending ? { 'X-PulseCast-Time': micros(taken) } : undefined);
                      if (r.code === 401) { cutOff = false; showPairing('Pairing ended. Enter the code shown on your PC.', 'error'); return; }
                      if (!r.data) { lost(r.code === 429 ? r.text : 'Reconnecting'); return; }
                      if (cutOff) { cutOff = false; say('Connected again. Tap Start camera to send video.'); }
                      lastContact = Date.now();
                      epoch = r.data.epoch;
                      pcMuted = !!r.data.micMuted;
                      liveMic();
                      if (!r.data.hidden && wanted && startedAt !== null && startedAt !== epoch) {
                        wanted = false;
                        stopCamera();
                        say('Your camera was hidden on your PC. Tap Start camera to send video again.');
                        return;
                      }
                      if (r.data.hidden) {
                        hidden = true; wanted = false;
                        if (stream) stopCamera();
                        startBtn.disabled = true;
                        say('Hidden on your PC. Your camera is off.');
                        return;
                      }
                      if (hidden) {
                        hidden = false;
                        startBtn.disabled = false;
                        say('Tap Start camera to send video again.');
                      }
                      if (sending && stream === current) {
                        say(r.data.inUse ? 'Sending video to PulseCast. Keep this page open.' : 'Connected. Your video shows in PulseCast once a screen is chosen on the PC.');
                      }
                      if (stream) next = Math.max(0, frameGap - (Date.now() - began));
                    } catch (e) {
                      lost('Reconnecting');
                    } finally {
                      busy = false;
                      if (session) schedule(next);
                    }
                  }

                  $('pair').addEventListener('submit', e => { e.preventDefault(); pair($('code').value.trim()); });
                  startBtn.addEventListener('click', () => {
                    if (stream) { wanted = false; stopCamera(); say('Camera stopped.'); tellStopped(); } else { if (!micMuted) unlockAudio(); startCamera(); }
                  });
                  micBtn.addEventListener('click', () => {
                    if (mic) { micMuted = true; stopMic('Your mic is muted.'); }
                    else { micMuted = false; unlockAudio(); startMic(); }
                  });
                  flipBtn.addEventListener('click', () => { facing = facing === 'environment' ? 'user' : 'environment'; startCamera(); });
                  quality.addEventListener('change', () => { if (stream) startCamera(); });
                  window.addEventListener('offline', () => { if (session) say('Reconnecting', 'reconnecting'); });
                  window.addEventListener('online', () => schedule(0));
                  document.addEventListener('visibilitychange', () => {
                    if (document.visibilityState !== 'visible' || !session) return;
                    if (wanted && !stream) startCamera();
                    schedule(0);
                  });

                  const linked = new URLSearchParams(location.hash.slice(1)).get('code') || new URLSearchParams(location.search).get('code');
                  if (linked) {
                    history.replaceState(null, '', '/');
                    keep(null);
                    pair(linked);
                  }
                  else if (session) showCamera();
                  else showPairing('Enter the code shown on your PC.');
                })();
              </script>
            </body>
            </html>
            """;
    }
}
