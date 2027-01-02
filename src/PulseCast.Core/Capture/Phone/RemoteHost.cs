using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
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

    private readonly ILocalControlSurface _surface;
    private readonly Func<IUiThreadDispatcher> _createDispatcher;
    private readonly string _bindAddress;
    private readonly int _port;
    private PhonePairingSession? _pairing;

    // Bind all interfaces so a phone on the same Wi-Fi can reach the LAN URL.
    // Host-header checks still reject unexpected names.
    public RemoteHost(
        ILocalControlSurface surface,
        Func<IUiThreadDispatcher> createDispatcher,
        string bindAddress = "0.0.0.0",
        int port = LocalLanHttpServer.DefaultPort)
    {
        _surface = surface;
        _createDispatcher = createDispatcher;
        _bindAddress = bindAddress;
        _port = port;
    }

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

        var pairing = _pairing = PhonePairingSession.Start(TryGetLanIPv4() ?? "127.0.0.1", port: _port);
        var router = CreateRouter(pairing);
        try
        {
            Server ??= new LocalLanHttpServer();
            Server.Start(router, _bindAddress, _port);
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
            + "Local HTTP on this Wi-Fi; trusted HTTPS soak is deferred. "
            + PulseCastRemote.CombinedHonesty,
            "PulseCast Remote started — same Wi-Fi pairing as Use my phone. Local network only.");
    }

    public void Stop()
    {
        Dispatcher?.Detach();
        Dispatcher = null;
        try { Server?.Stop(); } catch { /* ignore */ }
        _pairing?.Revoke();
        Router = null;
    }

    private LocalLanControlRouter CreateRouter(PhonePairingSession pairing)
    {
        var layoutLabels = NamedLayoutCatalog.Entries.Select(e => e.DisplayName).ToArray();
        var hosts = new List<string> { "127.0.0.1", "localhost", PairingHost(pairing) };
        Dispatcher?.Detach();
        var dispatcher = _createDispatcher();
        Dispatcher = dispatcher;
        return Router = new LocalLanControlRouter(
            pairing,
            _surface,
            phonePageHtml: PhoneWebAppPage.RenderHtml(new PhoneWebAppPageModel(
                pairing.PairingCode,
                new[] { "720p", "1080p", "Best the phone reports" })),
            remotePageHtml: RemoteControlPage.RenderHtml(new RemoteControlPageModel(
                pairing.PairingCode,
                layoutLabels)),
            allowedHosts: hosts,
            dispatch: work => dispatcher.Invoke(work));
    }

    private static string PairingHost(PhonePairingSession session)
    {
        try
        {
            return new Uri(session.RemoteUrl).Host;
        }
        catch (UriFormatException)
        {
            return "127.0.0.1";
        }
    }

    private static string? TryGetLanIPv4()
    {
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up
                    || nic.NetworkInterfaceType is NetworkInterfaceType.Loopback)
                {
                    continue;
                }

                foreach (var addr in nic.GetIPProperties().UnicastAddresses)
                {
                    if (addr.Address.AddressFamily == AddressFamily.InterNetwork
                        && !IPAddress.IsLoopback(addr.Address))
                    {
                        return addr.Address.ToString();
                    }
                }
            }
        }
        catch
        {
            // Honesty: fall back to loopback for pairing URL in constrained environments.
        }

        return null;
    }
}
