using System.Net;
using PulseCast.App.Services;

namespace PulseCast.App.Capture.Phone;

/// <summary>What the remote controls should show. Contains the pairing code, so never log it.</summary>
internal sealed class RemoteHostView(string buttonText, string pairingText, string activity)
{
    public string ButtonText { get; } = buttonText;
    public string PairingText { get; } = pairingText;
    public string Activity { get; } = activity;
}

/// <summary>Starts and stops the opt-in local PulseCast Remote listener for one window.</summary>
internal sealed class RemoteHost
{
    public const string StartLabel = "PulseCast Remote";
    public const string NoNetworkMessage = "Connect this PC to Wi-Fi or your home network, then turn remote on again.";

    private readonly ILocalControlSurface _surface;
    private readonly Func<IUiThreadDispatcher> _createDispatcher;
    private const int MaxRetiredCodes = 8;
    private readonly List<string> _retiredCodes = new();
    private readonly string? _bindAddress;
    private readonly int _port;
    private PhonePairingSession? _pairing;

    // Without an address, the listener binds only the PC's local network address.
    public RemoteHost(
        ILocalControlSurface surface,
        Func<IUiThreadDispatcher> createDispatcher,
        string? bindAddress = null,
        int port = LocalLanHttpServer.DefaultPort)
    {
        _surface = surface;
        _createDispatcher = createDispatcher;
        _bindAddress = bindAddress;
        _port = port;
    }

    internal Func<IPAddress?> FindAddress { get; init; } = PhoneCameraHost.FindLanAddress;
    internal Func<DateTimeOffset>? UtcNow { get; set; }

    /// <summary>True when the last start found no local network to listen on.</summary>
    internal bool NoLocalNetwork { get; private set; }

    public LocalLanControlRouter? Router { get; private set; }
    public LocalLanHttpServer? Server { get; private set; }
    public IUiThreadDispatcher? Dispatcher { get; private set; }
    public PhonePairingSession? Pairing => _pairing;

    public RemoteHostView Toggle()
    {
        if (Server is { IsRunning: true })
        {
            Stop();
            return new RemoteHostView(StartLabel, PulseCastRemote.CombinedHonesty + " Remote is off.", "PulseCast Remote stopped.");
        }

        var address = _bindAddress ?? FindAddress()?.ToString();
        NoLocalNetwork = address is null;
        if (address is null)
        {
            return new RemoteHostView(StartLabel, NoNetworkMessage, "PulseCast Remote did not start.");
        }

        var pairing = _pairing = PhonePairingSession.Start(address, port: _port, utcNow: UtcNow);
        pairing.ExtendWhileUsed(PairingSecrets.DefaultLifetime, PairingSecrets.MaxRemoteLifetime);
        var router = CreateRouter(pairing, address);
        try
        {
            Server ??= new LocalLanHttpServer();
            Server.Start(router, address, _port);
        }
        catch (Exception ex)
        {
            Stop();
            return new RemoteHostView(
                StartLabel,
                "Could not start the local remote listener. " + DiagnosticRedactor.RedactException(ex, pairing.PairingCode),
                "PulseCast Remote did not start.");
        }

        return new RemoteHostView(
            "Stop remote",
            $"Code {pairing.PairingCode} — open {pairing.RemoteUrl}. "
            + "Layouts, mute, privacy, replay, Take, and Go live from the phone. "
            + "Local HTTP on this Wi-Fi. "
            + PulseCastRemote.CombinedHonesty,
            "PulseCast Remote started. Local network only.");
    }

    public void Stop()
    {
        Dispatcher?.Detach();
        Dispatcher = null;
        try { Server?.Stop(); } catch { /* ignore */ }
        if (_pairing is { IsRevoked: false })
        {
            _retiredCodes.Add(_pairing.PairingCode);
            if (_retiredCodes.Count > MaxRetiredCodes) _retiredCodes.RemoveAt(0);
        }

        _pairing?.Revoke();
        Router = null;
    }

    private LocalLanControlRouter CreateRouter(PhonePairingSession pairing, string address)
    {
        var layoutLabels = NamedLayoutCatalog.Entries.Select(e => e.DisplayName).ToArray();
        var hosts = new List<string> { "127.0.0.1", "localhost", address };
        Dispatcher?.Detach();
        var dispatcher = _createDispatcher();
        Dispatcher = dispatcher;
        return Router = new LocalLanControlRouter(
            pairing,
            _surface,
            phonePageHtml: PhoneWebAppPage.MovedHtml,
            remotePageHtml: RemoteControlPage.RenderHtml(new RemoteControlPageModel(
                pairing.PairingCode,
                layoutLabels)),
            allowedHosts: hosts,
            dispatch: work => dispatcher.Invoke(work))
        {
            RetiredCodes = _retiredCodes.ToArray()
        };
    }
}
