using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using PulseCast.App.Capture.Camera;
using QRCoder;

namespace PulseCast.App.Capture.Phone;

/// <summary>Starts and stops the browser phone camera listener. Off until the user asks for it.</summary>
internal sealed class PhoneCameraHost : IDisposable
{
    internal const int DefaultPort = 8788;
    internal const string StopLabel = "Stop phone camera";

    private readonly PhoneCameraFeed _feed;
    private readonly CameraDeviceHub _hub;
    private readonly LocalHttpsCertificate _certificates;
    private readonly Func<IPAddress?> _findAddress;
    private readonly int _port;
    private PhoneCameraServer? _server;
    private PhonePairingSession? _pairing;
    private string _address = string.Empty;

    public PhoneCameraHost(
        PhoneCameraFeed feed,
        CameraDeviceHub hub,
        LocalHttpsCertificate? certificates = null,
        Func<IPAddress?>? findAddress = null,
        int port = DefaultPort)
    {
        _feed = feed;
        _hub = hub;
        _certificates = certificates ?? new LocalHttpsCertificate();
        _findAddress = findAddress ?? FindLanAddress;
        _port = port;
    }

    /// <summary>Raised on a background thread when the phone connects, drops, or expires.</summary>
    public event Action? Changed;

    public PhoneCameraFeed Feed => _feed;
    public bool IsRunning => _server is not null;
    internal PhonePairingSession? Pairing => _pairing;
    internal PhoneCameraRouter? Router => _server?.Router;

    /// <summary>True when the code ran out before any phone used it.</summary>
    public bool NeedsNewCode => _pairing is { IsActive: false } && _server?.Router.HasSession == false;

    /// <summary>Returns null on success, or a plain message.</summary>
    public string? Start()
    {
        if (Services.SafeMode.IsActive) return "The phone camera is off in Safe Mode.";

        Stop();
        var address = _findAddress();
        if (address is null)
        {
            return "Connect this PC to Wi-Fi or your home network, then click Use my phone again.";
        }

        System.Security.Cryptography.X509Certificates.X509Certificate2? certificate = null;
        try
        {
            certificate = _certificates.LoadOrCreate(address);
            PhoneCameraRouter Create(int port)
            {
                _pairing = PhonePairingSession.Start(address.ToString(), port, useHttps: true);
                _address = $"https://{address}:{port}";
                return new PhoneCameraRouter(_pairing, _feed, _hub, $"{address}:{port}");
            }

            try
            {
                _server = new PhoneCameraServer(address, _port, certificate, Create);
            }
            catch (SocketException ex) when (ex.SocketErrorCode is SocketError.AddressAlreadyInUse or SocketError.AccessDenied)
            {
                _server = new PhoneCameraServer(address, 0, certificate, Create);
            }

            _server.Router.Changed += () => Changed?.Invoke();
            return null;
        }
        catch (Exception ex) when (ex is SocketException or System.Security.Cryptography.CryptographicException
                                       or ArgumentException)
        {
            certificate?.Dispose();
            _pairing = null;
            return "PulseCast could not start the phone camera connection. Try again.";
        }
    }

    internal void SetHidden(bool hidden)
    {
        if (hidden)
        {
            _feed.Hide();
        }
        else
        {
            _feed.Resume();
        }

        if (IsRunning)
        {
            Changed?.Invoke();
        }
    }

    public void Stop()
    {
        var server = _server;
        _server = null;
        _pairing = null;
        server?.Dispose();
    }

    public void Dispose() => Stop();

    /// <summary>Text for the pairing label. It can contain the pairing code, so never log it.</summary>
    public string Describe()
    {
        if (_server is null || _pairing is null)
        {
            return string.Empty;
        }

        if (NeedsNewCode)
        {
            return "The pairing code expired. Click Use my phone for a new one.";
        }

        var state = _server.Router.State;
        if (state == PhonePairingState.ShowingQr)
        {
            return $"Scan the QR code with your phone's camera while it is on the same Wi-Fi. "
                + $"Or open {_address} and enter code {_pairing.PairingCode}. "
                + "The first time, your phone warns that the connection is not private. That is expected: "
                + "on iPhone tap Show Details, then visit this website; on Android tap Advanced, then Proceed.";
        }

        if (_feed.IsHidden)
        {
            return "Phone camera is hidden. It can come back after the next Go live.";
        }

        return state == PhonePairingState.Reconnecting
            ? "Reconnecting to your phone. Keep the PulseCast page open on it with the camera on."
            : "Your phone is connected over Wi-Fi. Its picture shows in the preview once you choose a screen, and while you are live. Sound comes through while you are live when the phone's microphone is on.";
    }

    /// <summary>Link that pairs in one scan. The code rides in the fragment, which browsers do not send.</summary>
    internal string? QrPayload =>
        _server is not null && _pairing is { IsActive: true } && _server.Router.State == PhonePairingState.ShowingQr
            ? $"{_address}/#code={Uri.EscapeDataString(_pairing.PairingCode)}"
            : null;

    /// <summary>PNG of the pairing QR code, or null when there is nothing to pair.</summary>
    public byte[]? CreateQrPng()
    {
        if (QrPayload is not { } payload)
        {
            return null;
        }

        return RenderQr(payload);
    }

    internal static byte[] RenderQr(string payload) => PngByteQRCodeHelper.GetQRCode(payload, QRCodeGenerator.ECCLevel.M, 8);

    internal static IPAddress? FindLanAddress()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up
                    && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                // Virtual adapters rarely have a gateway.
                .OrderByDescending(n => n.GetIPProperties().GatewayAddresses.Count > 0)
                .ThenByDescending(n => n.NetworkInterfaceType is NetworkInterfaceType.Wireless80211
                    or NetworkInterfaceType.Ethernet)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses.Select(a => a.Address))
                .FirstOrDefault(a => PhoneCameraServer.IsLocal(a)
                    && !IPAddress.IsLoopback(a)
                    && a.GetAddressBytes()[0] != 169);
        }
        catch (NetworkInformationException)
        {
            return null;
        }
    }
}
