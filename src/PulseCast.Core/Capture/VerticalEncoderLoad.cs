using System.Globalization;
using PulseCast.App.Services;

namespace PulseCast.App.Capture;

/// <summary>Numbers only, so no destination or key can reach a report through it.</summary>
public sealed record VerticalEncoderStats(
    long Samples,
    long Frames,
    double? AverageFps,
    double? Speed,
    double? MinSpeed,
    long? DroppedFrames,
    double? BitrateKbps);

/// <summary>Accumulates the vertical encoder's progress across reconnects in one session.</summary>
internal sealed class VerticalEncoderLoad
{
    private readonly object _gate = new();
    private long _samples;
    private long _framesEarlier, _frames;
    private long _dropsEarlier, _drops;
    private bool _dropsSeen;
    private double _weightEarlier, _secondsEarlier, _weight, _seconds;
    private double? _speed, _minSpeed, _bitrate;

    public void EncoderStarted()
    {
        lock (_gate)
        {
            _framesEarlier += _frames;
            _dropsEarlier += _drops;
            _weightEarlier += _weight;
            _secondsEarlier += _seconds;
            _frames = _drops = 0;
            _weight = _seconds = 0;
        }
    }

    public void Observe(FfmpegProgressSnapshot snapshot)
    {
        lock (_gate)
        {
            _samples++;
            if (snapshot.Frame is >= 0 and var frame) _frames = frame;
            if (snapshot.Fps is > 0 and var fps && double.IsFinite(fps))
            {
                // FFmpeg's fps is already an average since that process started.
                _weight = snapshot.Frame is > 0 and var count ? count : fps;
                _seconds = _weight / fps;
            }

            if (snapshot.Raw.TryGetValue("drop_frames", out var raw)
                && long.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var drops))
            {
                _drops = drops;
                _dropsSeen = true;
            }

            if (double.TryParse(snapshot.Speed?.Trim().TrimEnd('x', 'X'), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out var speed) && double.IsFinite(speed) && speed >= 0)
            {
                _speed = speed;
                // Cumulative speed is noisy in the first seconds.
                if (_samples > StreamHealthMonitor.DefaultWarmupSamples)
                {
                    _minSpeed = Math.Min(_minSpeed ?? speed, speed);
                }
            }

            if (snapshot.BitrateKbps is >= 0 and var kbps && double.IsFinite(kbps)) _bitrate = kbps;
        }
    }

    /// <summary>Null until the encoder has reported progress.</summary>
    public VerticalEncoderStats? Snapshot()
    {
        lock (_gate)
        {
            if (_samples == 0) return null;
            var seconds = _secondsEarlier + _seconds;
            return new VerticalEncoderStats(
                _samples,
                _framesEarlier + _frames,
                seconds > 0 ? (_weightEarlier + _weight) / seconds : null,
                _speed,
                _minSpeed,
                _dropsSeen ? _dropsEarlier + _drops : null,
                _bitrate);
        }
    }
}
