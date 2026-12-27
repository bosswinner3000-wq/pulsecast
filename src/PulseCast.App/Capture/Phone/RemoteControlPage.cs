using System.Net;
using System.Text;

namespace PulseCast.App.Capture.Phone;

public sealed record RemoteControlPageModel(
    string PairingCode,
    IReadOnlyList<string> LayoutLabels);

/// <summary>
/// Local-network PulseCast Remote page — layouts, mute, Go live / Stop, live status.
/// Not a store-native app; pairs with the same Wi-Fi code as the 3.3 camera page.
/// </summary>
public static class RemoteControlPage
{
    public static string RenderHtml(RemoteControlPageModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (string.IsNullOrWhiteSpace(model.PairingCode))
        {
            throw new ArgumentException("Pairing code is required.", nameof(model));
        }

        var layouts = model.LayoutLabels is { Count: > 0 }
            ? model.LayoutLabels
            : new[] { "Screen", "Screen and camera", "Camera" };

        var buttons = new StringBuilder();
        foreach (var label in layouts)
        {
            var safe = WebUtility.HtmlEncode(label);
            var layoutKey = label switch
            {
                "Screen and camera" => "ScreenAndCamera",
                "Camera" => "Camera",
                _ => "Screen"
            };
            buttons.Append("<button type=\"button\" class=\"layout\" data-layout=\"")
                .Append(layoutKey)
                .Append("\">")
                .Append(safe)
                .Append("</button>");
        }

        var code = WebUtility.HtmlEncode(model.PairingCode.Trim());
        var layoutButtons = buttons.ToString();

        return $$"""
            <!DOCTYPE html>
            <html lang="en">
            <head>
              <meta charset="utf-8" />
              <meta name="viewport" content="width=device-width, initial-scale=1" />
              <meta name="apple-mobile-web-app-capable" content="yes" />
              <title>PulseCast Remote</title>
              <style>
                :root { color-scheme: dark; --bg:#0b1116; --fg:#ebf2f6; --muted:#c5d2da; --accent:#33d3c0; --warn:#f0c674; --focus:#f4fbff; }
                * { box-sizing: border-box; }
                body { margin:0; font-family: system-ui, sans-serif; background:var(--bg); color:var(--fg); }
                main { max-width: 520px; margin: 0 auto; padding: 16px; }
                h1 { font-size: 1.35rem; margin: 0 0 4px; }
                .muted { color: var(--muted); font-size: 0.95rem; }
                .warn { color: var(--warn); }
                section { margin: 16px 0; }
                .row { display: flex; flex-wrap: wrap; gap: 8px; }
                button { font: inherit; min-height: 44px; padding: 12px 14px; border-radius: 8px; border: 1px solid #364753; background: #19232c; color: var(--fg); }
                button.primary { background: var(--accent); color: #082223; border: none; font-weight: 600; }
                button.danger { background: #5a2a2a; border-color: #7a3a3a; }
                button.active { outline: 2px solid var(--accent); }
                button:focus-visible { outline: 3px solid var(--focus); outline-offset: 2px; }
                #statusBox { padding: 12px; border-radius: 10px; background: #121a21; border: 1px solid #2a3944; }
                #statusBox p { margin: 6px 0; }
                #errorBox { color: #ffb4b4; }
                @media (max-width: 360px) { main { padding: 12px; } button { width: 100%; } }
                @media (prefers-reduced-motion: reduce) { * { transition: none !important; animation: none !important; } }
              </style>
            </head>
            <body>
              <main>
                <h1>PulseCast Remote</h1>
                <p class="muted">Paired on the same Wi-Fi — code {{code}}. Local network only. This is not a store app.</p>

                <section id="statusBox" aria-live="polite">
                  <p id="streamStatus">Checking…</p>
                  <p id="loadWarning" class="warn" hidden></p>
                  <p id="syncStatus" class="muted">Sync: …</p>
                  <p id="muteStatus" class="muted">Mutes: …</p>
                  <p id="sessionStatus" class="muted">Privacy, replay, studio, and virtual camera status appear here.</p>
                  <p id="errorBox" hidden></p>
                </section>

                <section>
                  <p class="muted">Layout</p>
                  <div class="row" id="layouts">{{layoutButtons}}</div>
                </section>

                <section>
                  <p class="muted">Audio</p>
                  <div class="row">
                    <button type="button" id="muteMic">Mute mic</button>
                    <button type="button" id="muteDesktop">Mute desktop</button>
                  </div>
                </section>

                <section>
                  <p class="muted">Session</p>
                  <div class="row">
                    <button type="button" class="primary" id="goLive">Go live</button>
                    <button type="button" class="danger" id="stop">Stop</button>
                    <button type="button" id="privacyOff">Privacy off</button>
                    <button type="button" id="saveReplay">Save replay</button>
                    <button type="button" id="take">Take</button>
                  </div>
                </section>
              </main>
              <script>
                (function () {
                  const params = new URLSearchParams(location.search);
                  const code = params.get('code') || '{{code}}';
                  let micMuted = false;
                  let desktopMuted = false;

                  function setError(text) {
                    const box = document.getElementById('errorBox');
                    if (!text) { box.hidden = true; box.textContent = ''; return; }
                    box.hidden = false;
                    box.textContent = text;
                  }

                  async function api(path, options) {
                    const url = path + (path.indexOf('?') >= 0 ? '&' : '?') + 'code=' + encodeURIComponent(code);
                    const res = await fetch(url, options);
                    if (res.status === 403) throw new Error('Pairing expired or the code is wrong. Start PulseCast Remote on the PC again.');
                    if (res.status === 429) throw new Error('Too many pairing attempts. Wait and try again.');
                    if (!res.ok) throw new Error('The PC did not accept that request.');
                    return res.json();
                  }

                  async function command(body) {
                    return api('/api/remote/command', {
                      method: 'POST',
                      headers: { 'Content-Type': 'application/json' },
                      body: JSON.stringify(body)
                    });
                  }

                  function paint(status) {
                    setError('');
                    document.getElementById('streamStatus').textContent = status.streamStatus || (status.streaming ? 'Streaming' : 'Not streaming');
                    const warn = document.getElementById('loadWarning');
                    if (status.loadWarning) {
                      warn.hidden = false;
                      warn.textContent = status.loadWarning;
                    } else {
                      warn.hidden = true;
                      warn.textContent = '';
                    }
                    document.getElementById('syncStatus').textContent =
                      'Sync: mic — ' + (status.micSync || 'Not measured yet') + '; desktop — ' + (status.desktopSync || 'Not measured yet');
                    micMuted = !!status.micMuted;
                    desktopMuted = !!status.desktopMuted;
                    document.getElementById('muteMic').textContent = micMuted ? 'Unmute mic' : 'Mute mic';
                    document.getElementById('muteDesktop').textContent = desktopMuted ? 'Unmute desktop' : 'Mute desktop';
                    document.getElementById('muteStatus').textContent =
                      'Mutes: mic ' + (micMuted ? 'on' : 'off') + ', desktop ' + (desktopMuted ? 'on' : 'off');
                    document.getElementById('sessionStatus').textContent =
                      'Privacy ' + (status.privacyOff ? 'off' : 'live')
                      + '; replay ' + (status.replayEnabled ? 'on' : 'off')
                      + '; studio ' + (status.studioEnabled ? 'on' : 'off')
                      + '; virtual camera ' + (status.virtualCameraEnabled ? 'on' : 'off')
                      + (status.alsoSendTo ? '; also send to ' + status.alsoSendTo : '');
                    document.querySelectorAll('#layouts .layout').forEach(function (btn) {
                      btn.classList.toggle('active', btn.getAttribute('data-layout') === status.layout);
                    });
                  }

                  async function refresh() {
                    try {
                      const status = await api('/api/remote/status');
                      paint(status);
                    } catch (e) {
                      document.getElementById('streamStatus').textContent = 'Disconnected — stay on the same Wi-Fi and keep PulseCast Remote started on the PC.';
                      setError(e && e.message ? e.message : 'Could not reach PulseCast.');
                    }
                  }

                  async function run(body) {
                    try {
                      paint(await command(body));
                    } catch (e) {
                      setError(e && e.message ? e.message : 'Command failed.');
                    }
                  }

                  document.getElementById('goLive').addEventListener('click', function () { run({ action: 'go-live' }); });
                  document.getElementById('stop').addEventListener('click', function () { run({ action: 'stop' }); });
                  document.getElementById('privacyOff').addEventListener('click', function () { run({ action: 'set-privacy-off', privacyOff: true }); });
                  document.getElementById('saveReplay').addEventListener('click', function () { run({ action: 'save-replay' }); });
                  document.getElementById('take').addEventListener('click', function () { run({ action: 'take' }); });
                  document.getElementById('muteMic').addEventListener('click', function () {
                    run({ action: 'set-mic-muted', muted: !micMuted });
                  });
                  document.getElementById('muteDesktop').addEventListener('click', function () {
                    run({ action: 'set-desktop-muted', muted: !desktopMuted });
                  });
                  document.querySelectorAll('#layouts .layout').forEach(function (btn) {
                    btn.addEventListener('click', function () {
                      run({ action: 'apply-layout', layout: btn.getAttribute('data-layout') });
                    });
                  });

                  refresh();
                  setInterval(refresh, 2000);
                })();
              </script>
            </body>
            </html>
            """;
    }
}
