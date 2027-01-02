using System.Buffers.Binary;

namespace PulseCast.App.Capture.Phone;

/// <summary>
/// Plays phone audio and video on one shared timeline. Both carry capture times from the
/// phone's clock, and both are released at capture time plus the same offset. The offset
/// follows network delay and clock drift slowly, so neither stream wanders from the other.
/// Times are 100 ns ticks. Not thread-safe; <see cref="PhoneCameraFeed"/> serializes calls.
/// </summary>
internal sealed class PhoneAvSync
{
    internal const int MaxChunkBytes = 96 * 1024;
    internal const int MinRate = 8_000;
    internal const int MaxRate = 96_000;
    private const long Ms = 10_000;
    private const int OutRate = AudioFormatConverter.TargetSampleRate;
    private const int QuantumFrames = OutRate / 100;
    private const long Margin = 20 * Ms;
    private const long Window = 3_000 * Ms;
    private const long MaxSpread = 400 * Ms;
    private const long Jump = 120 * Ms;
    private const long Snap = 15 * Ms;
    private const long DeadBand = 2 * Ms;
    private const long Keep = 1_500 * Ms;
    private const int MaxChunks = 200;

    private readonly List<(long At, long Lag)> _audioLag = new();
    private readonly List<(long At, long Lag)> _videoLag = new();
    private readonly List<Chunk> _chunks = new();
    private long _offset;
    private long _target;
    private long _lastAdapt;
    private long _lastAudio;
    private long _anchoredAt;
    private bool _anchored;
    private long _cursor;
    private bool _playing;

    private sealed record Chunk(long Start, int Rate, short[] Samples)
    {
        public long End => Start + Samples.Length * 10_000_000L / Rate;
    }

    internal static bool IsValid(byte[] pcm, int rate) =>
        rate is >= MinRate and <= MaxRate
        && pcm.Length is >= 2 and <= MaxChunkBytes
        && pcm.Length % 2 == 0
        && pcm.Length / 2 <= rate / 2;

    /// <summary>True while audio has arrived recently, which is when video waits for it.</summary>
    public bool IsActive(long now) => _anchored && now - _lastAudio < 1_000 * Ms;

    public void Clear()
    {
        _audioLag.Clear();
        _videoLag.Clear();
        _chunks.Clear();
        _anchored = false;
        _playing = false;
    }

    public void AddAudio(byte[] pcm, int rate, long captured, long now)
    {
        var samples = new short[pcm.Length / 2];
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(i * 2));
        }

        var lag = now - captured;
        if (_anchored && (now - _lastAudio > 2_000 * Ms || Math.Abs(lag - _offset) > 2_000 * Ms))
        {
            // A reloaded page starts a new clock.
            Clear();
        }

        _lastAudio = now;
        Note(_audioLag, lag, now);
        Adapt(now);
        if (_chunks.Count > 0 && captured < _chunks[^1].Start)
        {
            return;
        }

        _chunks.Add(new Chunk(captured, rate, samples));
        while (_chunks.Count > MaxChunks || _chunks[0].End < captured - Keep)
        {
            _chunks.RemoveAt(0);
        }
    }

    /// <summary>When a frame captured at <paramref name="captured"/> should be shown.</summary>
    public long ScheduleVideo(long captured, long now)
    {
        var lag = now - captured;
        if (Math.Abs(lag - _offset) > 2_000 * Ms)
        {
            return now;
        }

        var first = _videoLag.Count == 0;
        Note(_videoLag, lag, now);
        Adapt(now, first);
        return Math.Clamp(captured + _offset, now, now + MaxSpread + Margin);
    }

    /// <summary>Fills 10 ms of s16 stereo for output time <paramref name="at"/>. False when there is nothing.</summary>
    public bool Read(long at, Span<byte> stereo)
    {
        if (!_anchored || _chunks.Count == 0)
        {
            _playing = false;
            return false;
        }

        var wanted = at - _offset;
        var error = wanted - _cursor;
        long step = AudioMixClock.QuantumTicks;
        if (!_playing || Math.Abs(error) > Snap)
        {
            _cursor = wanted;
            _playing = true;
        }
        else if (Math.Abs(error) > DeadBand)
        {
            // Up to 1% faster or slower keeps audio continuous while the offset moves.
            step += Math.Clamp(error / 20, -step / 100, step / 100);
        }

        var any = false;
        var index = 0;
        for (var i = 0; i < QuantumFrames; i++)
        {
            var t = _cursor + step * i / QuantumFrames;
            while (index < _chunks.Count && (_chunks[index].End <= t
                || (index + 1 < _chunks.Count && _chunks[index + 1].Start <= t)))
            {
                index++;
            }

            short value = 0;
            if (index < _chunks.Count && _chunks[index].Start <= t)
            {
                var chunk = _chunks[index];
                var pos = (t - chunk.Start) * (double)chunk.Rate / 10_000_000.0;
                var a = Math.Min((int)pos, chunk.Samples.Length - 1);
                var b = Math.Min(a + 1, chunk.Samples.Length - 1);
                value = (short)(chunk.Samples[a] + (chunk.Samples[b] - chunk.Samples[a]) * (pos - a));
                any = true;
            }

            BinaryPrimitives.WriteInt16LittleEndian(stereo[(i * 4)..], value);
            BinaryPrimitives.WriteInt16LittleEndian(stereo[(i * 4 + 2)..], value);
        }

        _cursor += step;
        while (_chunks.Count > 0 && _chunks[0].End <= _cursor)
        {
            _chunks.RemoveAt(0);
        }

        return any;
    }

    private static void Note(List<(long At, long Lag)> lags, long lag, long now)
    {
        lags.Add((now, lag));
        while (lags.Count > 300 || lags[0].At < now - Window)
        {
            lags.RemoveAt(0);
        }
    }

    private void Adapt(long now, bool force = false)
    {
        var elapsed = now - _lastAdapt;
        if (_anchored && !force && elapsed < 100 * Ms)
        {
            return;
        }

        _lastAdapt = now;
        var floor = long.MaxValue;
        var need = long.MinValue;
        foreach (var lags in new[] { _audioLag, _videoLag })
        {
            lags.RemoveAll(l => l.At < now - Window);
            if (lags.Count == 0)
            {
                continue;
            }

            var sorted = lags.Select(l => l.Lag).Order().ToArray();
            floor = Math.Min(floor, sorted[0]);
            need = Math.Max(need, sorted[(sorted.Length - 1) * 9 / 10]);
        }

        _target = Math.Min(need, floor + MaxSpread) + Margin;
        var diff = _target - _offset;
        if (!_anchored)
        {
            _anchoredAt = now;
        }

        if (!_anchored || force || now - _anchoredAt < 1_000 * Ms || Math.Abs(diff) > Jump)
        {
            _offset = _target;
            _anchored = true;
            return;
        }

        // 5 ms per second is far faster than clock drift and slow enough to stay inaudible.
        var limit = Math.Min(elapsed, 1_000 * Ms) / 200;
        _offset += Math.Clamp(diff, -limit, limit);
    }
}
