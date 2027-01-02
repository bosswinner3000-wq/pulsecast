namespace PulseCast.App.Capture;

/// <summary>
/// Mixes mic and desktop audio on one clock. Each source has its own buffer, and every
/// elapsed 10 ms yields exactly one mixed quantum, silent when neither source has audio.
/// </summary>
internal sealed class AudioMixPipeline
{
    private readonly object _gate = new();
    private readonly CaptureSession _session;
    private readonly AudioMixClock _clock = new();
    private readonly AudioSourceBuffer _microphone = new();
    private readonly AudioSourceBuffer _desktop = new();
    private int _generation;
    private bool _running;
    private object? _holdOwner;
    private bool _restartPending;
    private HeadphoneMonitorSession? _monitor;
    private Phone.PhoneCameraFeed? _phone;
    private int _phoneTail;
    private object? _outputOwner;
    private const int SettlingBacklog = 10;
    private bool _settling;
    private volatile bool _discarded;

    /// <summary>Audio was discarded while settling and the timelines need realigning.</summary>
    public bool NeedsAlignment => _discarded;
    private long _taken;
    private long _pendingOrigin;
    private bool _hasPendingOrigin;

    public AudioMixPipeline(CaptureSession session)
    {
        _session = session;
        session.Privacy.PrivacyOffRequested += Clear;
    }

    public void Start(int generation, long now)
    {
        lock (_gate)
        {
            ClearLocked();
            _generation = generation;
            _restartPending = false;
            _clock.Restart(now);
            _running = _session.RealAudioDevices || _session.Microphone is not null || _session.Loopback is not null;
            _monitor?.Stop();
            _monitor = null;
            DetachPhone();
            if (_running && _session.PhoneAudio is { } phone)
            {
                _phone = phone;
                phone.AttachAudio(_session.PhoneAudioClock ?? _session.Clock.Timestamp100Ns, _session.Privacy);
            }

            if (_running && _session.MonitorPlaybackEnabled)
            {
                _monitor = new HeadphoneMonitorSession(_session.Mixer, _session.Loopback, _session.Privacy);
                _monitor.Start();
            }
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            _running = false;
            _outputOwner = null;
            _settling = false;
            DetachPhone();
            _monitor?.Stop();
            _monitor = null;
            ClearLocked();
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            ClearLocked();
            _restartPending = true;
        }
    }

    /// <summary>Keeps mixing for the meters but discards output until <paramref name="owner"/> reads.</summary>
    public void HoldOutput(object owner)
    {
        lock (_gate)
        {
            _holdOwner = owner;
            _outputOwner = null;
            _settling = false;
            _discarded = false;
            _hasPendingOrigin = false;
            _session.MixedAudioQueue.Flush();
        }
    }

    /// <summary>Discards audio from before the reader arrived and starts the output timeline now.</summary>
    public void BeginOutput(object owner, long now)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_holdOwner, owner))
            {
                return;
            }

            _holdOwner = null;
            _microphone.Clear();
            _desktop.Clear();
            _session.MicrophoneQueue.Flush();
            _session.LoopbackQueue.Flush();
            _session.MixedAudioQueue.Flush();
            _outputOwner = owner;
            _taken = 0;
            _clock.Restart(_hasPendingOrigin ? _pendingOrigin : now);
            _hasPendingOrigin = false;
        }
    }

    /// <summary>
    /// While the encoder is still opening its output, audio it has not read yet is
    /// discarded without being counted as dropped. <see cref="Align"/> then places it.
    /// </summary>
    public void SetSettling(object owner, bool settling)
    {
        lock (_gate)
        {
            if (ReferenceEquals(_holdOwner, owner) || ReferenceEquals(_outputOwner, owner))
            {
                _settling = settling;
                _discarded = false;
            }
        }
    }

    /// <summary>Takes the next chunk for <paramref name="owner"/> and counts it on the output timeline.</summary>
    public bool TryTake(object owner, out AudioChunkSample? chunk)
    {
        lock (_gate)
        {
            if (!_session.MixedAudioQueue.TryDequeue(out chunk) || chunk is null)
            {
                return false;
            }

            if (ReferenceEquals(_outputOwner, owner))
            {
                _taken++;
            }

            return true;
        }
    }

    /// <summary>
    /// Places audio on the video timeline: media time <paramref name="media"/> falls at
    /// <paramref name="now"/>. Queued audio is discarded and a gap is filled with silence.
    /// Returns how far audio already sent is ahead of <paramref name="media"/>; the
    /// caller then moves video forward by that much.
    /// </summary>
    public long Align(object owner, long now, long media)
    {
        lock (_gate)
        {
            if (ReferenceEquals(_holdOwner, owner))
            {
                _pendingOrigin = now - media;
                _hasPendingOrigin = true;
                return 0;
            }

            if (!ReferenceEquals(_outputOwner, owner) || !_running)
            {
                return 0;
            }

            var output = _session.MixedAudioQueue;
            var sent = _taken * AudioMixClock.QuantumTicks;
            var ahead = Math.Max(0, sent - media);
            var target = media + ahead;
            var gap = (target - sent) / AudioMixClock.QuantumTicks;
            if (gap > output.Capacity)
            {
                return -1; // Too far behind to fill here.
            }

            output.Flush();
            _discarded = false;
            _microphone.Clear();
            _desktop.Clear();
            _session.MicrophoneQueue.Flush();
            _session.LoopbackQueue.Flush();
            _restartPending = false;

            for (var i = 0; i < gap; i++)
            {
                var silence = new byte[AudioSourceBuffer.QuantumBytes];
                output.TryEnqueue(new AudioChunkSample(
                    AudioFormatConverter.TargetSampleRate,
                    AudioFormatConverter.TargetChannels,
                    16,
                    now,
                    _generation,
                    silence,
                    silence.Length));
            }

            // The next quantum covers the 10 ms after the end of what is queued.
            _clock.Restart(now - (target - (sent + gap * AudioMixClock.QuantumTicks)));
            return ahead;
        }
    }

    public void ReleaseHold(object owner)
    {
        lock (_gate)
        {
            if (ReferenceEquals(_holdOwner, owner))
            {
                _holdOwner = null;
            }
        }
    }

    public void Step(int generation, long now)
    {
        lock (_gate)
        {
            if (!_running || generation != _generation)
            {
                return;
            }

            if (!_session.Privacy.TryAdmit())
            {
                ClearLocked();
                _clock.Restart(now);
                return;
            }

            var output = _session.MixedAudioQueue;
            if (_restartPending)
            {
                _restartPending = false;
                _clock.Restart(now);
            }

            _phone?.ReleaseDueFrames(now);
            Drain(_session.MicrophoneQueue, _microphone);
            Drain(_session.LoopbackQueue, _desktop);

            var due = _clock.Claim(now, output.Capacity, out var skipped);
            if (due == 0)
            {
                return;
            }

            if (skipped > 0 && _holdOwner is null && _settling)
            {
                _discarded = true;
            }

            if (skipped > 0 && _holdOwner is null && !_settling)
            {
                _session.Copies.AddDroppedAudio(skipped);
            }

            for (var i = 0; i < due; i++)
            {
                var quantum = MixOne(_clock.Position - (due - i) * AudioMixClock.QuantumTicks);
                if (_holdOwner is not null)
                {
                    continue;
                }

                // Keep the backlog short so little stale audio reaches the encoder once it reads.
                while (_settling && output.Count >= SettlingBacklog && output.TryDequeue(out var stale))
                {
                    stale?.Dispose();
                    _discarded = true;
                }

                var before = output.DroppedCount;
                output.TryEnqueue(new AudioChunkSample(
                    AudioFormatConverter.TargetSampleRate,
                    AudioFormatConverter.TargetChannels,
                    16,
                    now,
                    generation,
                    quantum,
                    quantum.Length));
                if (output.DroppedCount > before && _settling)
                {
                    _discarded = true;
                }
                else if (output.DroppedCount > before)
                {
                    _session.Copies.AddDroppedAudio();
                }
            }

            CountDropped(_microphone.TrimStanding(due));
            CountDropped(_desktop.TrimStanding(due));
        }
    }

    private void DetachPhone()
    {
        _phone?.DetachAudio(_session.Privacy);
        _phone = null;
    }

    private byte[] MixOne(long at)
    {
        byte[]? phone = null;
        if (_phone is not null)
        {
            phone = new byte[AudioSourceBuffer.QuantumBytes];
            if (_phone.ReadAudio(at, phone))
            {
                // Keep feeding silence through a gap so delayed audio still comes out on time.
                _phoneTail = (int)(AudioDelayBuffer.MaxDelayMs / 10) + 1;
            }
            else if (_phoneTail > 0)
            {
                _phoneTail--;
            }
            else
            {
                phone = null;
            }

            if (phone is not null)
            {
                _session.Mixer.ProcessAlignedSolo(AudioMixerChannelId.Phone, phone);
            }
        }

        var mixed = MixLocal(phone);
        return phone is null ? mixed : AudioFormatConverter.MixS16Stereo(mixed, phone);
    }

    private byte[] MixLocal(byte[]? phone)
    {
        var mixer = _session.Mixer;
        var haveMic = _session.Microphone is not null;
        var haveDesktop = _session.Loopback is not null;
        if (haveMic && haveDesktop)
        {
            var mic = _microphone.Read();
            var desktop = _desktop.Read();
            mixer.ProcessAlignedPair(mic, desktop);
            _monitor?.Offer(mic, desktop, phone);
            var mixed = AudioFormatConverter.MixS16Stereo(mic, desktop);
            _session.Copies.AddCpuFormatConversion(mixed.Length);
            return mixed;
        }

        if (!haveMic && !haveDesktop)
        {
            _monitor?.Offer(null, null, phone);
            return new byte[AudioSourceBuffer.QuantumBytes];
        }

        var solo = haveMic ? _microphone.Read() : _desktop.Read();
        mixer.ProcessAlignedSolo(haveMic ? AudioMixerChannelId.Microphone : AudioMixerChannelId.Desktop, solo);
        _monitor?.Offer(haveMic ? solo : null, haveMic ? null : solo, phone);
        return solo;
    }

    private void Drain(BoundedSampleQueue<AudioChunkSample> queue, AudioSourceBuffer buffer)
    {
        while (queue.TryDequeue(out var sample) && sample is not null)
        {
            using (sample)
            {
                CountDropped(buffer.Write(sample.Pcm));
            }
        }
    }

    private void CountDropped(int bytes)
    {
        if (bytes > 0 && _holdOwner is null && !_settling)
        {
            _session.Copies.AddDroppedAudio((bytes + AudioSourceBuffer.QuantumBytes - 1) / AudioSourceBuffer.QuantumBytes);
        }
    }

    private void ClearLocked()
    {
        _microphone.Clear();
        _desktop.Clear();
        _session.MixedAudioQueue.Flush();
        _monitor?.Clear();
        _phone?.ClearAudio();
        _phoneTail = 0;
        _session.Mixer.ResetMeters();
    }
}
