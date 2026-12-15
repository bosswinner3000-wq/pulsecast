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
                :root { color-scheme: dark; --bg:#0b1116; --fg:#ebf2f6; --muted:#9daeb9; --accent:#33d3c0; --warn:#f0c674; }
                body { margin:0; font-family: system-ui, sans-serif; background:var(--bg); color:var(--fg); }
                main { max-width: 520px; margin: 0 auto; padding: 16px; }
                h1 { font-size: 1.35rem; margin: 0 0 4px; }
                .muted { color: var(--muted); font-size: 0.9rem; }
                .warn { color: var(--warn); }
                section { margin: 16px 0; }
                .row { display: flex; flex-wrap: wrap; gap: 8px; }
                button { font: inherit; padding: 12px 14px; border-radius: 8px; border: 1px solid #364753; background: #19232c; color: var(--fg); }
                button.primary { background: var(--accent); color: #082223; border: none; font-weight: 600; }
                button.danger { background: #5a2a2a; border-color: #7a3a3a; }
                button.active { outline: 2px solid var(--accent); }
                #statusBox { padding: 12px; border-radius: 10px; background: #121a21; border: 1px solid #2a3944; }
                #statusBox p { margin: 6px 0; }
              </style>
            </head>
            <body>
              <main>
                <h1>PulseCast Remote</h1>
                <p class="muted">Paired on the same Wi-Fi — code {{code}}. Local network only.</p>

                <section id="statusBox" aria-live="polite">
                  <p id="streamStatus">Checking…</p>
                  <p id="loadWarning" class="warn" hidden></p>
                  <p id="syncStatus" class="muted">Sync: …</p>
                  <p id="muteStatus" class="muted">Mutes: …</p>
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
                  <div class="row">
                    <button type="button" class="primary" id="goLive">Go live</button>
                    <button type="button" class="danger" id="stop">Stop</button>
                  </div>
                </section>
              </main>
              <script>
                (function () {
                  const params = new URLSearchParams(location.search);
                  const code = params.get('code') || '{{code}}';
                  let micMuted = false;
                  let desktopMuted = false;

                  async function api(path, options) {
                    const url = path + (path.indexOf('?') >= 0 ? '&' : '?') + 'code=' + encodeURIComponent(code);
                    const res = await fetch(url, options);
                    if (!res.ok) throw new Error('request failed');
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
                    document.querySelectorAll('#layouts .layout').forEach(function (btn) {
                      btn.classList.toggle('active', btn.getAttribute('data-layout') === status.layout);
                    });
                  }

                  async function refresh() {
                    try {
                      const status = await api('/api/remote/status');
                      paint(status);
                    } catch (e) {
                      document.getElementById('streamStatus').textContent = 'Reconnecting on the same Wi-Fi…';
                    }
                  }

                  document.getElementById('goLive').addEventListener('click', async function () {
                    await command({ action: 'go-live' });
                    refresh();
                  });
                  document.getElementById('stop').addEventListener('click', async function () {
                    await command({ action: 'stop' });
                    refresh();
                  });
                  document.getElementById('muteMic').addEventListener('click', async function () {
                    await command({ action: 'set-mic-muted', muted: !micMuted });
                    refresh();
                  });
                  document.getElementById('muteDesktop').addEventListener('click', async function () {
                    await command({ action: 'set-desktop-muted', muted: !desktopMuted });
                    refresh();
                  });
                  document.querySelectorAll('#layouts .layout').forEach(function (btn) {
                    btn.addEventListener('click', async function () {
                      await command({ action: 'apply-layout', layout: btn.getAttribute('data-layout') });
                      refresh();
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
