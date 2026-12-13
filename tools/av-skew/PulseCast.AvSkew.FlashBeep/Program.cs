using System.Globalization;
using System.Media;
using System.Text.Json;

namespace PulseCast.AvSkew.FlashBeep;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        var intervalSec = 5.0;
        var durationSec = 3600.0;
        var flashMs = 100;
        var eventsPath = Path.Combine(Environment.CurrentDirectory, "flash-beep-events.jsonl");
        var width = 960;
        var height = 540;
        var fullscreen = false;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--interval-sec" when i + 1 < args.Length:
                    intervalSec = double.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                case "--duration-sec" when i + 1 < args.Length:
                    durationSec = double.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                case "--flash-ms" when i + 1 < args.Length:
                    flashMs = int.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                case "--events" when i + 1 < args.Length:
                    eventsPath = args[++i];
                    break;
                case "--width" when i + 1 < args.Length:
                    width = int.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                case "--height" when i + 1 < args.Length:
                    height = int.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                case "--fullscreen":
                    fullscreen = true;
                    break;
                case "--help":
                case "-h":
                    PrintUsage();
                    return 0;
                default:
                    Console.Error.WriteLine($"Unknown arg: {args[i]}");
                    PrintUsage();
                    return 2;
            }
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(eventsPath))!);
        Application.Run(new FlashBeepForm(intervalSec, durationSec, flashMs, eventsPath, width, height, fullscreen));
        return 0;
    }

    private static void PrintUsage()
    {
        Console.WriteLine(
            """
            PulseCast.AvSkew.FlashBeep — synchronized white flash + system beep marker source.
            Capture this window with WGC and play speakers into WASAPI loopback for soak measurement.

              --interval-sec N   Seconds between markers (default 5; use 60 for sparse soak)
              --duration-sec N   Total run length (default 3600)
              --flash-ms N       White flash duration (default 100)
              --events PATH      JSONL event log path
              --width/--height   Window client size
              --fullscreen       Borderless primary-monitor fullscreen (stronger full-frame flash)
            """);
    }
}

internal sealed class FlashBeepForm : Form
{
    private readonly double _intervalSec;
    private readonly double _durationSec;
    private readonly int _flashMs;
    private readonly string _eventsPath;
    private readonly System.Windows.Forms.Timer _tick;
    private readonly StopwatchClock _clock = new();
    private readonly StreamWriter _events;
    private bool _flashing;
    private double _nextMarkerSec;
    private double _endSec;

    public FlashBeepForm(
        double intervalSec,
        double durationSec,
        int flashMs,
        string eventsPath,
        int width,
        int height,
        bool fullscreen = false)
    {
        _intervalSec = intervalSec;
        _durationSec = durationSec;
        _flashMs = flashMs;
        _eventsPath = eventsPath;

        Text = "PulseCast AV Skew Flash+Beep";
        BackColor = Color.Black;
        ForeColor = Color.White;
        if (fullscreen)
        {
            FormBorderStyle = FormBorderStyle.None;
            WindowState = FormWindowState.Maximized;
            Bounds = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, width, height);
        }
        else
        {
            ClientSize = new Size(width, height);
            StartPosition = FormStartPosition.CenterScreen;
        }

        TopMost = true;
        DoubleBuffered = true;

        var label = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Segoe UI", 18F, FontStyle.Bold),
            ForeColor = Color.Gainsboro,
            BackColor = Color.Transparent,
            Text = "Flash+Beep marker source\r\nPick this window (or its monitor) in PulseCast WGC"
        };
        Controls.Add(label);

        _events = new StreamWriter(new FileStream(eventsPath, FileMode.Create, FileAccess.Write, FileShare.Read))
        {
            AutoFlush = true
        };
        WriteEvent("start", 0, new { intervalSec, durationSec, flashMs, eventsPath });

        _nextMarkerSec = Math.Min(intervalSec, 1.0); // first marker soon so settling@5s can catch one
        if (_intervalSec >= 5)
        {
            _nextMarkerSec = 5.0; // align first measurable marker with settling bound
        }

        _endSec = _durationSec;
        _tick = new System.Windows.Forms.Timer { Interval = 15 };
        _tick.Tick += OnTick;
        _tick.Start();

        FormClosed += (_, _) =>
        {
            _tick.Stop();
            WriteEvent("stop", _clock.ElapsedSec(), null);
            _events.Dispose();
        };
    }

    private void OnTick(object? sender, EventArgs e)
    {
        var t = _clock.ElapsedSec();
        if (t >= _endSec)
        {
            Close();
            return;
        }

        if (!_flashing && t >= _nextMarkerSec)
        {
            FireMarker(t);
            _nextMarkerSec += _intervalSec;
        }
    }

    private void FireMarker(double tSec)
    {
        _flashing = true;
        BackColor = Color.White;
        Invalidate(true);
        Update();

        // SystemSounds + Console.Beep both route through the default render device → loopback.
        try
        {
            Console.Beep(1000, Math.Clamp(_flashMs, 40, 200));
        }
        catch
        {
            SystemSounds.Beep.Play();
        }

        WriteEvent("marker", tSec, new { flashMs = _flashMs, hz = 1000 });

        var hold = _flashMs;
        Task.Run(async () =>
        {
            await Task.Delay(hold).ConfigureAwait(false);
            try
            {
                BeginInvoke(() =>
                {
                    BackColor = Color.Black;
                    _flashing = false;
                    Invalidate(true);
                });
            }
            catch
            {
                // form closing
            }
        });
    }

    private void WriteEvent(string type, double tSec, object? detail)
    {
        var payload = new Dictionary<string, object?>
        {
            ["type"] = type,
            ["tSec"] = tSec,
            ["utc"] = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture)
        };
        if (detail is not null)
        {
            payload["detail"] = detail;
        }

        _events.WriteLine(JsonSerializer.Serialize(payload));
    }
}

internal sealed class StopwatchClock
{
    private readonly long _start = System.Diagnostics.Stopwatch.GetTimestamp();
    private readonly double _freq = System.Diagnostics.Stopwatch.Frequency;

    public double ElapsedSec()
        => (System.Diagnostics.Stopwatch.GetTimestamp() - _start) / _freq;
}
