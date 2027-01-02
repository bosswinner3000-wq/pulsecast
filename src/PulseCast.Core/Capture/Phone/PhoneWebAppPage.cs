using System.Net;
using System.Text;

namespace PulseCast.App.Capture.Phone;

public sealed record PhoneWebAppPageModel(
    string PairingCode,
    IReadOnlyList<string> QualityOptions);

/// <summary>
/// No-install phone camera page served from the PC on local Wi-Fi.
/// General-purpose camera/mic only — no chat, tipping, or remote control.
/// </summary>
public static class PhoneWebAppPage
{
    public static string RenderHtml(PhoneWebAppPageModel model) => PulseCast.App.Branding.BrandAssets.BrandPage(RenderPage(model));

    private static string RenderPage(PhoneWebAppPageModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (string.IsNullOrWhiteSpace(model.PairingCode))
        {
            throw new ArgumentException("Pairing code is required.", nameof(model));
        }

        var qualities = model.QualityOptions is { Count: > 0 }
            ? model.QualityOptions
            : new[] { "720p", "1080p", "Best the phone reports" };

        var options = new StringBuilder();
        foreach (var q in qualities)
        {
            var safe = WebUtility.HtmlEncode(q);
            options.Append("<option value=\"").Append(safe).Append("\">").Append(safe).Append("</option>");
        }

        var code = WebUtility.HtmlEncode(model.PairingCode.Trim());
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
              <title>PulseCast — Your phone</title>
              <style>
                :root { color-scheme: dark; --bg:#0b1116; --fg:#ebf2f6; --muted:#c5d2da; --accent:#33d3c0; --focus:#f4fbff; --danger:#ffb4b4; }
                * { box-sizing: border-box; }
                body { margin:0; font-family: "Segoe UI", system-ui, sans-serif; background:var(--bg); color:var(--fg); line-height: 1.45; }
                main { width: min(100%, 720px); margin: 0 auto; padding: 16px; }
                h1 { font-size: 1.25rem; margin: 0 0 4px; }
                .muted { color: var(--muted); font-size: 0.95rem; }
                #view { width: 100%; aspect-ratio: 9/16; max-height: 70vh; background: #111; border-radius: 12px; margin: 12px 0; object-fit: cover; }
                .controls { display: flex; flex-wrap: wrap; gap: 8px; align-items: center; }
                button, select { font: inherit; min-height: 44px; padding: 10px 14px; border-radius: 8px; border: 1px solid #3d5160; background: #19232c; color: var(--fg); }
                button.primary { background: var(--accent); color: #082223; border: none; font-weight: 600; }
                button:focus-visible, select:focus-visible { outline: 3px solid var(--focus); outline-offset: 2px; }
                #status { margin-top: 12px; min-height: 1.2em; }
                #status.reconnecting { color: #f0c674; }
                #status.error { color: var(--danger); }
                @media (max-width: 360px) { main { padding: 12px; } button, select { width: 100%; } }
                @media (prefers-reduced-motion: reduce) { * { transition: none !important; animation: none !important; } }
              </style>
            </head>
            <body>
              <main>
                <h1>PulseCast</h1>
                <p class="muted">Your phone as a camera — pairing code {{code}}. Nothing to install.</p>
                <video id="view" playsinline muted autoplay></video>
                <div class="controls">
                  <button type="button" id="flip">Flip camera</button>
                  <button type="button" id="mute" aria-pressed="false">Mute mic</button>
                  <label class="muted" for="quality">Quality</label>
                  <select id="quality">{{qualityOptions}}</select>
                </div>
                <p id="status" class="muted" aria-live="polite">Loading camera… Allow camera and mic once for a local preview on this phone. PulseCast on the PC stays a placeholder until the feed is soaked.</p>
              </main>
              <script>
                (function () {
                  const status = document.getElementById('status');
                  const video = document.getElementById('view');
                  let facing = 'environment';
                  let mutedMic = false;
                  let stream = null;

                  function setStatus(text, reconnecting, error) {
                    status.textContent = text;
                    status.className = error ? 'error' : (reconnecting ? 'reconnecting' : 'muted');
                  }

                  async function start() {
                    try {
                      if (stream) { stream.getTracks().forEach(t => t.stop()); }
                      stream = await navigator.mediaDevices.getUserMedia({
                        video: { facingMode: facing },
                        audio: true
                      });
                      video.srcObject = stream;
                      stream.getAudioTracks().forEach(t => { t.enabled = !mutedMic; });
                      setStatus('Local preview on this phone. PulseCast on the PC stays a placeholder until the feed is soaked.', false, false);
                    } catch (err) {
                      setStatus('Camera or mic blocked — allow access and try again.', false, true);
                    }
                  }

                  document.getElementById('flip').addEventListener('click', function () {
                    facing = facing === 'environment' ? 'user' : 'environment';
                    start();
                  });
                  document.getElementById('mute').addEventListener('click', function () {
                    mutedMic = !mutedMic;
                    if (stream) { stream.getAudioTracks().forEach(t => { t.enabled = !mutedMic; }); }
                    this.setAttribute('aria-pressed', mutedMic ? 'true' : 'false');
                  });

                  window.addEventListener('offline', function () {
                    setStatus('Reconnecting', true, false);
                  });
                  window.addEventListener('online', function () {
                    setStatus('Reconnecting — resume without re-pairing.', true, false);
                    start();
                  });

                  start();
                })();
              </script>
            </body>
            </html>
            """;
    }
}
