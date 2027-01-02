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
                <p class="muted">Use your phone as a camera. Only video goes to your PC, so use your PC's microphone for sound.</p>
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
                    <label class="muted" for="quality">Quality</label>
                    <select id="quality">{{qualityOptions}}</select>
                  </div>
                </section>
                <p id="status" class="muted" role="status" aria-live="polite">Connecting…</p>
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
                  let epoch = null, startedAt = null;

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

                  async function post(path, body) {
                    const abort = new AbortController();
                    const limit = setTimeout(() => abort.abort(), 5000);
                    try {
                      const headers = session ? { 'X-PulseCast-Session': session } : {};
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
                      $('code').value = '';
                      showCamera();
                    } catch (e) {
                      showPairing('Could not reach your PC. Check that both are on the same Wi-Fi and try again.', 'error');
                    }
                  }

                  function stopCamera() {
                    if (stream) stream.getTracks().forEach(t => t.stop());
                    stream = null;
                    video.srcObject = null;
                    canvas.width = 0;
                    startBtn.textContent = 'Start camera';
                    flipBtn.disabled = true;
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

                  async function tick() {
                    if (!session) return;
                    if (busy) { schedule(frameGap); return; }
                    busy = true;
                    const began = Date.now();
                    let next = 1000;
                    try {
                      const current = stream;
                      const blob = current ? await grab() : null;
                      const sending = blob && stream === current;
                      const r = await post(sending ? 'frame' : 'status', sending ? blob : '');
                      if (r.code === 401) { showPairing('Pairing ended. Enter the code shown on your PC.', 'error'); return; }
                      if (!r.data) { say(r.code === 429 ? r.text : 'Reconnecting', 'reconnecting'); return; }
                      epoch = r.data.epoch;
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
                      say('Reconnecting', 'reconnecting');
                    } finally {
                      busy = false;
                      if (session) schedule(next);
                    }
                  }

                  $('pair').addEventListener('submit', e => { e.preventDefault(); pair($('code').value.trim()); });
                  startBtn.addEventListener('click', () => {
                    if (stream) { wanted = false; stopCamera(); say('Camera stopped.'); tellStopped(); } else startCamera();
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
