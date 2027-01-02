namespace PulseCast.App.Capture.Phone;

/// <summary>Asks for the pairing code. It holds no secret and never echoes what was typed.</summary>
internal static class RemotePairingPage
{
    private static readonly string Ask = Build(string.Empty);
    private static readonly string Wrong = Build("<p class=\"error\" role=\"alert\">That code is not right. Check the code on your PC.</p>");

    public static string Render(bool wrong) => wrong ? Wrong : Ask;

    private static string Build(string error) => PulseCast.App.Branding.BrandAssets.BrandPage("""
        <!DOCTYPE html>
        <html lang="en">
        <head>
          <meta charset="utf-8" />
          <meta name="viewport" content="width=device-width, initial-scale=1" />
          <meta name="color-scheme" content="dark" />
          <title>PulseCast Remote</title>
          <style>
            * { box-sizing: border-box; }
            body { margin:0; background:#0b1116; color:#ebf2f6; font-family: "Segoe UI", system-ui, sans-serif; line-height: 1.45; }
            main { width: min(100%, 640px); margin: 0 auto; padding: 16px; }
            h1 { font-size: 1.4rem; margin: 0 0 8px; }
            form { display: flex; flex-wrap: wrap; gap: 8px; }
            label { width: 100%; }
            input, button { font: inherit; min-height: 44px; padding: 10px 14px; border-radius: 8px; border: 1px solid #6b8496; background: #19232c; color: #ebf2f6; }
            input { width: 10em; text-transform: uppercase; letter-spacing: 0.15em; }
            button { background: #33d3c0; border-color: #33d3c0; color: #082223; font-weight: 600; }
            input:focus-visible, button:focus-visible { outline: 3px solid #f4fbff; outline-offset: 2px; }
            .error { color: #ffb4b4; }
            @media (max-width: 360px) { main { padding: 12px; } input, button { width: 100%; } }
            @media (prefers-reduced-motion: reduce) { * { transition: none !important; animation: none !important; } }
          </style>
        </head>
        <body>
          <main>
            <h1>PulseCast Remote</h1>
        """ + error + """
            <form method="get" action="/remote">
              <label for="code">Code shown on your PC</label>
              <input id="code" name="code" maxlength="12" autocomplete="off" autocapitalize="characters" spellcheck="false" required />
              <button type="submit">Connect</button>
            </form>
          </main>
        </body>
        </html>
        """);
}
