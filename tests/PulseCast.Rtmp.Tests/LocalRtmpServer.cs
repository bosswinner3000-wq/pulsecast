using System.Buffers.Binary;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace PulseCast.Rtmp.Tests;

/// <summary>
/// Minimal RTMP ingest server on loopback. It accepts any publisher and keeps the
/// media it receives. The bundled FFmpeg has no FLV demuxer, so it cannot be the receiver.
/// </summary>
internal sealed class LocalRtmpServer : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly X509Certificate2? _certificate;
    private readonly List<RtmpConnection> _connections = [];

    public LocalRtmpServer(X509Certificate2? certificate = null)
    {
        _certificate = certificate;
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = Task.Run(AcceptLoopAsync);
    }

    public int Port { get; }
    public string Url => $"{(_certificate is null ? "rtmp" : "rtmps")}://127.0.0.1:{Port}/live";

    public IReadOnlyList<RtmpConnection> Connections { get { lock (_connections) return [.. _connections]; } }

    private async Task AcceptLoopAsync()
    {
        try
        {
            while (true)
            {
                var client = await _listener.AcceptTcpClientAsync();
                if (_certificate is null && !await StartsRtmpAsync(client))
                {
                    client.Close();
                    continue;
                }

                var connection = new RtmpConnection(client, _certificate);
                lock (_connections) _connections.Add(connection);
                _ = Task.Run(connection.RunAsync);
            }
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { }
    }

    /// <summary>Other software on the machine sometimes probes listening ports.</summary>
    private static async Task<bool> StartsRtmpAsync(TcpClient client)
    {
        var first = new byte[1];
        try
        {
            return await client.Client.ReceiveAsync(first, SocketFlags.Peek).WaitAsync(TimeSpan.FromSeconds(2)) == 1
                   && first[0] == 3;
        }
        catch (Exception ex) when (ex is SocketException or TimeoutException or ObjectDisposedException) { return false; }
    }

    public void Dispose()
    {
        _listener.Stop();
        foreach (var c in Connections) c.Drop();
    }
}

internal sealed record MediaPacket(uint Timestamp, byte[] Data);

internal sealed class RtmpConnection(TcpClient client, X509Certificate2? certificate)
{
    private sealed class ChunkStream
    {
        public uint Timestamp;
        public int Length;
        public byte Type;
        public bool Extended;
        public int Filled;
        public byte[] Buffer = [];
    }

    private readonly object _gate = new();
    private readonly List<MediaPacket> _video = [];
    private readonly List<MediaPacket> _audio = [];
    private Stream _stream = null!;
    private volatile bool _closed;
    private volatile bool _tlsEstablished;
    private volatile bool _handshakeReceived;

    public bool Closed => _closed;
    public bool TlsEstablished => _tlsEstablished;
    public bool HandshakeReceived => _handshakeReceived;
    public string? PublishName { get; private set; }
    public byte[]? AvcConfig { get; private set; }
    public byte[]? AacConfig { get; private set; }
    public string? Error { get; private set; }

    public MediaPacket[] Video { get { lock (_gate) return [.. _video]; } }
    public MediaPacket[] Audio { get { lock (_gate) return [.. _audio]; } }
    public int VideoCount { get { lock (_gate) return _video.Count; } }
    public int AudioCount { get { lock (_gate) return _audio.Count; } }

    /// <summary>Resets the TCP connection, as a failing receiver would.</summary>
    public void Drop()
    {
        try { if (client.Client is { } socket) socket.LingerState = new LingerOption(true, 0); } catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { }
        client.Close();
    }

    public async Task RunAsync()
    {
        try
        {
            _stream = client.GetStream();
            if (certificate is not null)
            {
                var tls = new SslStream(_stream, false);
                await tls.AuthenticateAsServerAsync(certificate);
                _tlsEstablished = true;
                _stream = tls;
            }

            var c0c1 = await ReadAsync(1537);
            if (c0c1[0] != 3) throw new InvalidDataException("Not an RTMP handshake.");
            _handshakeReceived = true;
            var reply = new byte[1 + 3072];
            reply[0] = 3;
            c0c1.AsSpan(1).CopyTo(reply.AsSpan(1537));
            await _stream.WriteAsync(reply);
            await ReadAsync(1536);
            await ReadChunksAsync();
        }
        catch (Exception ex)
        {
            Error = ex.GetType().Name + ": " + ex.Message;
        }
        finally
        {
            _closed = true;
            client.Close();
        }
    }

    private async Task<byte[]> ReadAsync(int count)
    {
        var buffer = new byte[count];
        await _stream.ReadExactlyAsync(buffer);
        return buffer;
    }

    private static uint U24(byte[] b, int i) => (uint)(b[i] << 16 | b[i + 1] << 8 | b[i + 2]);

    private async Task ReadChunksAsync()
    {
        var chunkSize = 128;
        var streams = new Dictionary<int, ChunkStream>();
        while (true)
        {
            var first = (await ReadAsync(1))[0];
            var format = first >> 6;
            var id = first & 0x3f;
            if (id == 0) id = 64 + (await ReadAsync(1))[0];
            else if (id == 1) { var x = await ReadAsync(2); id = 64 + x[0] + x[1] * 256; }
            if (!streams.TryGetValue(id, out var s)) streams[id] = s = new ChunkStream();

            if (format < 3)
            {
                var h = await ReadAsync(format switch { 0 => 11, 1 => 7, _ => 3 });
                var time = U24(h, 0);
                s.Extended = time == 0xFFFFFF;
                if (s.Extended) time = BinaryPrimitives.ReadUInt32BigEndian(await ReadAsync(4));
                s.Timestamp = format == 0 ? time : s.Timestamp + time;
                if (format < 2) { s.Length = (int)U24(h, 3); s.Type = h[6]; }
            }
            else if (s.Extended)
            {
                await ReadAsync(4);
            }

            if (s.Filled == 0) s.Buffer = new byte[s.Length];
            var take = Math.Min(chunkSize, s.Length - s.Filled);
            await _stream.ReadExactlyAsync(s.Buffer.AsMemory(s.Filled, take));
            s.Filled += take;
            if (s.Filled < s.Length) continue;
            s.Filled = 0;

            var body = s.Buffer;
            switch (s.Type)
            {
                case 1: chunkSize = (int)(BinaryPrimitives.ReadUInt32BigEndian(body) & 0x7FFFFFFF); break;
                case 20: await CommandAsync(body); break;
                case 9 when body.Length > 5 && (body[0] & 0x0f) == 7:
                    if (body[1] == 0) AvcConfig = body[5..];
                    else if (body[1] == 1) lock (_gate) _video.Add(new(s.Timestamp, body));
                    break;
                case 8 when body.Length > 2 && body[0] >> 4 == 10:
                    if (body[1] == 0) AacConfig = body[2..];
                    else if (body[1] == 1) lock (_gate) _audio.Add(new(s.Timestamp, body));
                    break;
            }
        }
    }

    private async Task CommandAsync(byte[] body)
    {
        var at = 0;
        var name = ReadString(body, ref at);
        var transaction = BinaryPrimitives.ReadDoubleBigEndian(body.AsSpan(at + 1));
        at += 9;
        switch (name)
        {
            case "connect":
                await SendAsync(2, 5, 0, [0, 0x26, 0x25, 0xa0]);
                await SendAsync(2, 6, 0, [0, 0x26, 0x25, 0xa0, 2]);
                await SendAsync(3, 20, 0, new Amf().Str("_result").Num(transaction)
                    .Obj(("fmsVer", "FMS/3,0,1,123"), ("capabilities", 31.0))
                    .Obj(("level", "status"), ("code", "NetConnection.Connect.Success"), ("description", "ok"), ("objectEncoding", 0.0)).Bytes);
                break;
            case "releaseStream" or "FCPublish":
                await SendAsync(3, 20, 0, new Amf().Str("_result").Num(transaction).Null().Bytes);
                break;
            case "createStream":
                await SendAsync(3, 20, 0, new Amf().Str("_result").Num(transaction).Null().Num(1).Bytes);
                break;
            case "publish":
                at++; // null
                PublishName = ReadString(body, ref at);
                await SendAsync(2, 4, 0, [0, 0, 0, 0, 0, 1]);
                await SendAsync(5, 20, 1, new Amf().Str("onStatus").Num(0).Null()
                    .Obj(("level", "status"), ("code", "NetStream.Publish.Start"), ("description", "ok")).Bytes);
                break;
        }
    }

    private static string ReadString(byte[] b, ref int at)
    {
        if (b[at] != 2) throw new InvalidDataException("Expected an AMF string.");
        var length = b[at + 1] << 8 | b[at + 2];
        var text = Encoding.UTF8.GetString(b, at + 3, length);
        at += 3 + length;
        return text;
    }

    private async Task SendAsync(byte chunkId, byte type, byte streamId, byte[] body)
    {
        var output = new MemoryStream();
        output.Write([chunkId, 0, 0, 0, (byte)(body.Length >> 16), (byte)(body.Length >> 8), (byte)body.Length, type, streamId, 0, 0, 0]);
        for (var i = 0; i < body.Length; i += 128)
        {
            if (i > 0) output.WriteByte((byte)(0xc0 | chunkId));
            output.Write(body, i, Math.Min(128, body.Length - i));
        }
        await _stream.WriteAsync(output.ToArray());
    }

    private sealed class Amf
    {
        private readonly MemoryStream _out = new();
        public byte[] Bytes => _out.ToArray();
        private void Raw(string s) { var b = Encoding.UTF8.GetBytes(s); _out.Write([(byte)(b.Length >> 8), (byte)b.Length]); _out.Write(b); }
        public Amf Str(string s) { _out.WriteByte(2); Raw(s); return this; }
        public Amf Null() { _out.WriteByte(5); return this; }
        public Amf Num(double d)
        {
            _out.WriteByte(0);
            var b = new byte[8];
            BinaryPrimitives.WriteDoubleBigEndian(b, d);
            _out.Write(b);
            return this;
        }
        public Amf Obj(params (string Key, object Value)[] fields)
        {
            _out.WriteByte(3);
            foreach (var (key, value) in fields)
            {
                Raw(key);
                if (value is double d) Num(d); else Str((string)value);
            }
            _out.Write([0, 0, 9]);
            return this;
        }
    }
}
