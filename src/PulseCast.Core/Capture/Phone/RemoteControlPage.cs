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
    public static string RenderHtml(RemoteControlPageModel model) => PulseCast.App.Branding.BrandAssets.BrandPage(RenderPage(model));

    private static string RenderPage(RemoteControlPageModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (string.IsNullOrWhiteSpace(model.PairingCode))
        {
            throw new ArgumentException("Pairing code is required.", nameof(model));
        }

        var layouts = model.LayoutLabels is { Count: > 0 }
            ? model.LayoutLabels
            : Array.Empty<string>();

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
                .Append("\" aria-pressed=\"false\">")
                .Append(safe)
                .Append("</button>");
        }

        var code = WebUtility.HtmlEncode(model.PairingCode.Trim());
        var layoutButtons = buttons.ToString();
        var layoutEmptyHidden = layouts.Count == 0 ? string.Empty : " hidden";
        var layoutRowHidden = layouts.Count == 0 ? " hidden" : string.Empty;

        return $$"""
            <!DOCTYPE html>
            <html lang="en">
            <head>
              <meta charset="utf-8" />
              <meta name="viewport" content="width=device-width, initial-scale=1" />
              <meta name="color-scheme" content="dark" />
              <meta name="apple-mobile-web-app-capable" content="yes" />
              <title>PulseCast Remote</title>
              <style>
                :root {
                  color-scheme: dark;
                  --bg:#0b1116;
                  --fg:#ebf2f6;
                  --muted:#c5d2da;
                  --accent:#33d3c0;
                  --accent-text:#082223;
                  --warn:#f0c674;
                  --danger:#ffb4b4;
                  --focus:#f4fbff;
                  --surface:#121a21;
                  --border:#3d5160;
                }
                * { box-sizing: border-box; }
                html, body { margin:0; background:var(--bg); color:var(--fg); }
                body { font-family: "Segoe UI", system-ui, sans-serif; line-height: 1.45; }
                a.skip { position:absolute; left:-999px; top:8px; background:var(--accent); color:var(--accent-text); padding:8px 12px; }
                a.skip:focus { left:8px; z-index:2; }
                main { width: min(100%, 640px); margin: 0 auto; padding: 16px; }
                h1 { font-size: 1.4rem; margin: 0 0 4px; }
                h2 { font-size: 0.95rem; margin: 0 0 8px; color: var(--muted); font-weight: 600; }
                .muted { color: var(--muted); font-size: 0.95rem; }
                .warn { color: var(--warn); }
                section { margin: 18px 0; }
                .row { display: flex; flex-wrap: wrap; gap: 8px; }
                button {
                  font: inherit; min-height: 44px; min-width: 44px; padding: 12px 14px;
                  border-radius: 8px; border: 1px solid var(--border); background: #19232c; color: var(--fg);
                }
                button.primary { background: var(--accent); color: var(--accent-text); border: none; font-weight: 600; }
                button.danger { background: #5a2a2a; border-color: #8a4a4a; }
                button[aria-pressed="true"], button.active { outline: 2px solid var(--accent); }
                button:focus-visible, a:focus-visible { outline: 3px solid var(--focus); outline-offset: 2px; }
                button:disabled { opacity: 0.65; }
                #statusBox { padding: 12px; border-radius: 10px; background: var(--surface); border: 1px solid #2a3944; }
                #statusBox p { margin: 6px 0; }
                #errorBox { color: var(--danger); }
                #liveRegion { position: absolute; width: 1px; height: 1px; overflow: hidden; clip: rect(0 0 0 0); }
                @media (max-width: 360px) {
                  main { padding: 12px; }
                  button { width: 100%; }
                }
                @media (min-width: 720px) {
                  main { padding: 24px 16px 32px; }
                }
                @media (prefers-reduced-motion: reduce) {
                  * { transition: none !important; animation: none !important; }
                }
              </style>
            </head>
            <body>
              <a class="skip" href="#statusBox">Skip to status</a>
              <main>
                <h1>PulseCast Remote</h1>
                <p class="muted">Paired on the same Wi-Fi — code {{code}}. Local network only. This is not a store app.</p>

                <section id="statusBox" aria-live="polite" aria-busy="true">
                  <h2>Status</h2>
                  <p id="streamStatus">Loading status…</p>
                  <p id="loadWarning" class="warn" hidden></p>
                  <p id="syncStatus" class="muted" hidden></p>
                  <p id="muteStatus" class="muted">Mutes: waiting for the PC.</p>
                  <p id="sessionStatus" class="muted">Hidden, replay, studio, and virtual camera status appear here.</p>
                  <p id="commandNotice" role="status" hidden></p>
                  <p id="errorBox" role="alert" hidden></p>
                </section>
                <p id="liveRegion" aria-live="polite"></p>

                <section>
                  <h2 id="layoutHeading">Layout</h2>
                  <p id="layoutEmpty" class="muted"{{layoutEmptyHidden}}>No layouts are available yet. Keep PulseCast open on the PC.</p>
                  <div class="row" id="layouts" role="group" aria-labelledby="layoutHeading"{{layoutRowHidden}}>{{layoutButtons}}</div>
                </section>

                <section>
                  <h2 id="audioHeading">Audio</h2>
                  <div class="row" role="group" aria-labelledby="audioHeading">
                    <button type="button" id="muteMic" aria-pressed="false">Mute mic</button>
                    <button type="button" id="muteDesktop" aria-pressed="false">Mute desktop</button>
                    <button type="button" id="mutePhone" aria-pressed="false" hidden>Mute phone mic</button>
                  </div>
                </section>

                <section>
                  <h2 id="sessionHeading">Session</h2>
                  <div class="row" role="group" aria-labelledby="sessionHeading">
                    <button type="button" class="primary" id="goLive">Go live</button>
                    <button type="button" class="danger" id="stop">Stop</button>
                    <button type="button" id="privacyOff">Hide everything</button>
                    <button type="button" id="saveReplay">Save replay</button>
                    <button type="button" id="take">Show this now</button>
                  </div>
                </section>
              </main>
              <script>
                (function () {
                  const params = new URLSearchParams(location.search);
                  const code = params.get('code') || '{{code}}';
                  const requestTimeoutMs = 8000;
                  let micMuted = false;
                  let desktopMuted = false;
                  let busy = false;
                  let commandGeneration = 0;
                  let commandError = '';
                  let pollError = '';
                  let noticePollsLeft = 0;
                  let noticeStatus = '';
                  let privacyBusy = false;
                  let privacyGeneration = 0;
                  let privacyError = '';
                  let phoneMuted = false;
                  let ended = false;
                  let pollTimer = 0;
                  let waitingFor = {};
                  let overlapped = false;

                  function setError(text) {
                    const box = document.getElementById('errorBox');
                    if (!text) { box.hidden = true; box.textContent = ''; return; }
                    box.hidden = false;
                    box.textContent = text;
                  }

                  function syncErrorBox() {
                    setError(commandError || pollError);
                  }

                  function setBusy(next) {
                    busy = next;
                    document.getElementById('statusBox').setAttribute('aria-busy', next ? 'true' : 'false');
                    // Privacy off stays available while another command is running.
                    document.querySelectorAll('button').forEach(function (btn) {
                      if (btn.id !== 'privacyOff') btn.disabled = next || ended;
                    });
                  }

                  function setNotice(text) {
                    const box = document.getElementById('commandNotice');
                    box.hidden = !text;
                    box.textContent = text || '';
                  }

                  // A refused code will not start working again, so stop asking.
                  function endSession() {
                    ended = true;
                    waitingFor = {};
                    clearInterval(pollTimer);
                    document.getElementById('statusBox').setAttribute('aria-busy', 'false');
                    document.getElementById('streamStatus').textContent = 'Disconnected';
                    setNotice('');
                    commandError = '';
                    pollError = 'Pairing expired or the code is wrong. Start PulseCast Remote on the PC again.';
                    syncErrorBox();
                    document.querySelectorAll('button').forEach(function (btn) { btn.disabled = true; });
                  }

                  async function api(path, options) {
                    if (ended) throw new Error(pollError);
                    const controller = new AbortController();
                    const timeoutId = setTimeout(function () { controller.abort(); }, requestTimeoutMs);
                    try {
                      const url = path + (path.indexOf('?') >= 0 ? '&' : '?') + 'code=' + encodeURIComponent(code);
                      const opts = Object.assign({}, options || {}, { signal: controller.signal });
                      const res = await fetch(url, opts);
                      const bodyText = await res.text();
                      if (res.status === 403) {
                        endSession();
                        throw new Error(pollError);
                      }
                      if (res.status === 429) throw new Error('Too many pairing attempts. Wait and try again.');
                      if (res.status === 503) {
                        if (bodyText && bodyText.indexOf('still working') >= 0) {
                          throw new Error('PulseCast is still working on that. Check the status before trying again.');
                        }
                        if (bodyText && bodyText.toLowerCase().indexOf('busy') >= 0) {
                          throw new Error('PulseCast is busy. Try again.');
                        }
                        throw new Error('PulseCast Remote stopped. Start it again on the PC.');
                      }
                      if (!res.ok) throw new Error('The PC did not accept that request.');
                      if (!bodyText) throw new Error('The PC sent an empty response.');
                      return JSON.parse(bodyText);
                    } catch (e) {
                      if (e && e.name === 'AbortError') throw new Error('Request timed out. Check the PC and try again.');
                      throw e;
                    } finally {
                      clearTimeout(timeoutId);
                    }
                  }

                  async function command(body) {
                    return api('/api/remote/command', {
                      method: 'POST',
                      headers: { 'Content-Type': 'application/json' },
                      body: JSON.stringify(body)
                    });
                  }

                  function paint(status) {
                    if (ended) return;
                    document.getElementById('statusBox').setAttribute('aria-busy', busy ? 'true' : 'false');
                    document.getElementById('streamStatus').textContent = status.streamStatus || (status.streaming ? 'Streaming' : 'Not streaming');
                    const warn = document.getElementById('loadWarning');
                    if (status.loadWarning) {
                      warn.hidden = false;
                      warn.textContent = status.loadWarning;
                    } else {
                      warn.hidden = true;
                      warn.textContent = '';
                    }
                    const sync = document.getElementById('syncStatus');
                    const measured = [['mic', status.micSync], ['desktop', status.desktopSync]]
                      .filter(s => s[1] && s[1] !== 'Not measured yet').map(s => s[0] + ' — ' + s[1]);
                    sync.hidden = measured.length === 0;
                    sync.textContent = measured.length ? 'Sync: ' + measured.join('; ') : '';
                    micMuted = !!status.micMuted;
                    desktopMuted = !!status.desktopMuted;
                    const micBtn = document.getElementById('muteMic');
                    const deskBtn = document.getElementById('muteDesktop');
                    micBtn.setAttribute('aria-pressed', micMuted ? 'true' : 'false');
                    deskBtn.setAttribute('aria-pressed', desktopMuted ? 'true' : 'false');
                    document.getElementById('muteStatus').textContent =
                      'Mutes: mic ' + (micMuted ? 'on' : 'off') + ', desktop ' + (desktopMuted ? 'on' : 'off');
                    const phoneBtn = document.getElementById('mutePhone');
                    phoneBtn.hidden = typeof status.phoneMicMuted !== 'boolean';
                    if (!phoneBtn.hidden) {
                      phoneMuted = status.phoneMicMuted;
                      phoneBtn.setAttribute('aria-pressed', phoneMuted ? 'true' : 'false');
                      document.getElementById('muteStatus').textContent += ', phone mic ' + (phoneMuted ? 'on' : 'off');
                    }
                    document.getElementById('sessionStatus').textContent =
                      (status.privacyOff ? 'Everything is hidden' : 'Nothing is hidden')
                      + '; replay ' + (status.replayEnabled ? 'on' : 'off')
                      + '; studio ' + (status.studioEnabled ? 'on' : 'off')
                      + (status.upNext ? '; up next: ' + status.upNext : '')
                      + '; virtual camera ' + (status.virtualCameraEnabled ? 'on' : 'off')
                      + (status.alsoSendTo ? '; also send to ' + status.alsoSendTo : '');
                    document.querySelectorAll('#layouts .layout').forEach(function (btn) {
                      const active = btn.getAttribute('data-layout') === status.layout;
                      btn.classList.toggle('active', active);
                      btn.setAttribute('aria-pressed', active ? 'true' : 'false');
                    });
                  }

                  function showLateResult(status) {
                    if (!status.lateResults) return;
                    status.lateResults.forEach(function (result) {
                      const name = waitingFor[result.id];
                      if (!name) return;
                      delete waitingFor[result.id];
                      const label = overlapped ? name + ': ' : '';
                      if (result.error) {
                        const text = label + result.error;
                        commandError = overlapped && commandError ? commandError + ' ' + text : text;
                      }
                      if (Object.keys(waitingFor).length > 0) {
                        noticePollsLeft = 0;
                        setNotice('PulseCast is still working on another command.');
                      } else {
                        noticePollsLeft = result.error ? 0 : 3;
                        noticeStatus = status.streamStatus;
                        setNotice(result.error ? '' : label + 'Done.');
                        overlapped = false;
                      }
                    });
                  }

                  async function refresh() {
                    if (ended || busy || privacyBusy) return;
                    const generationAtStart = commandGeneration;
                    const privacyAtStart = privacyGeneration;
                    try {
                      const status = await api('/api/remote/status');
                      if (busy || privacyBusy || generationAtStart !== commandGeneration || privacyAtStart !== privacyGeneration) return;
                      if (ended) return;
                      pollError = '';
                      if (noticePollsLeft > 0 && (--noticePollsLeft === 0 || status.streamStatus !== noticeStatus)) {
                        noticePollsLeft = 0;
                        setNotice('');
                      }
                      showLateResult(status);
                      syncErrorBox();
                      paint(status);
                    } catch (e) {
                      if (ended || busy || privacyBusy || generationAtStart !== commandGeneration || privacyAtStart !== privacyGeneration) return;
                      document.getElementById('statusBox').setAttribute('aria-busy', 'false');
                      document.getElementById('streamStatus').textContent = 'Disconnected — stay on the same Wi-Fi and keep PulseCast Remote started on the PC.';
                      pollError = e && e.message ? e.message : 'Could not reach PulseCast.';
                      syncErrorBox();
                    }
                  }

                  // Runs beside any pending command so that command keeps its result and busy state.
                  async function runPrivacy(body) {
                    if (ended || privacyBusy) return;
                    privacyBusy = true;
                    privacyGeneration++;
                    const generationAtStart = commandGeneration;
                    try {
                      const status = await command(body);
                      if (generationAtStart === commandGeneration) paint(status);
                      if (privacyError && commandError === privacyError) commandError = '';
                      privacyError = '';
                      syncErrorBox();
                    } catch (e) {
                      if (ended) return;
                      privacyError = e && e.message ? e.message : 'Command failed.';
                      commandError = privacyError;
                      syncErrorBox();
                    } finally {
                      privacyBusy = false;
                      privacyGeneration++;
                    }
                  }

                  async function run(body) {
                    if (body.action === 'set-privacy-off') return runPrivacy(body);
                    if (ended || busy) return;
                    const generation = ++commandGeneration;
                    const privacyAtStart = privacyGeneration;
                    privacyError = '';
                    noticePollsLeft = 0;
                    setNotice('');
                    setBusy(true);
                    try {
                      const status = await command(body);
                      if (ended || generation !== commandGeneration) return;
                      const keptError = Object.keys(waitingFor).length > 0 ? commandError : '';
                      commandError = status.commandError || keptError || privacyError;
                      if (status.commandError && Object.keys(waitingFor).length > 0) overlapped = true;
                      if (status.commandPending) {
                        if (status.commandId) {
                          if (Object.keys(waitingFor).length > 0) overlapped = true;
                          waitingFor[status.commandId] = { 'go-live': 'Go live', 'stop': 'Stop', 'save-replay': 'Save replay' }[body.action] || 'Command';
                        }
                        noticePollsLeft = 5;
                        noticeStatus = status.streamStatus;
                        setNotice('PulseCast is still working on that. The status will update shortly.');
                      }
                      pollError = '';
                      syncErrorBox();
                      // A snapshot taken before Privacy off may be stale; the next poll refreshes it.
                      if (privacyAtStart === privacyGeneration) paint(status);
                    } catch (e) {
                      if (ended || generation !== commandGeneration) return;
                      commandError = e && e.message ? e.message : 'Command failed.';
                      syncErrorBox();
                      try {
                        const status = await api('/api/remote/status');
                        if (generation !== commandGeneration) return;
                        paint(status);
                      } catch (_) {
                        // Reconcile status without replaying the failed command.
                      }
                    } finally {
                      if (generation === commandGeneration) {
                        setBusy(false);
                      }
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
                  document.getElementById('mutePhone').addEventListener('click', function () {
                    run({ action: 'set-phone-mic-muted', muted: !phoneMuted });
                  });
                  document.querySelectorAll('#layouts .layout').forEach(function (btn) {
                    btn.addEventListener('click', function () {
                      run({ action: 'apply-layout', layout: btn.getAttribute('data-layout') });
                    });
                  });

                  refresh();
                  pollTimer = setInterval(refresh, 2000);
                })();
              </script>
            </body>
            </html>
            """;
    }
}
