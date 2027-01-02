using System.IO.Pipes;

namespace PulseCast.App.Capture;

public sealed partial class CapturePipeBridge
{
    private Stream? _verticalVideoOut;
    private Stream? _verticalAudioOut;

    // Each wrapper belongs to one pump. A pipe replaced mid-write reads as a missing client.
    private Stream VerticalVideoOut => _verticalVideoOut ??= Watched(() => _verticalVideoPipe, 1, VerticalWriteWatchdog.Video);
    private Stream VerticalAudioOut => _verticalAudioOut ??= Watched(() => _verticalAudioPipe, 1, VerticalWriteWatchdog.Audio);

    /// <summary>
    /// Dual output only: swaps in fresh vertical pipes for a reconnecting second
    /// publisher. The pumps and the landscape pipes keep running.
    /// </summary>
    internal void ReopenVerticalPipes()
    {
        NamedPipeServerStream? oldVideo, oldAudio;
        string? oldVideoLeaf, oldAudioLeaf;
        lock (_landscapeGate)
        {
            if (!_publishVertical || _stopping || _cts is null)
            {
                throw new OperationCanceledException("Capture bridge is stopping.");
            }

            var token = _cts.Token;
            var suffix = Guid.NewGuid().ToString("N");
            var videoLeaf = "pulsecast-vv-" + suffix;
            var audioLeaf = "pulsecast-va-" + suffix;
            var video = new NamedPipeServerStream(
                videoLeaf, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            var audio = new NamedPipeServerStream(
                audioLeaf, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            AcceptInBackground(video, token);
            AcceptInBackground(audio, token);

            (oldVideo, oldAudio, oldVideoLeaf, oldAudioLeaf) =
                (_verticalVideoPipe, _verticalAudioPipe, _pipeLeafVerticalVideo, _pipeLeafVerticalAudio);
            _pipeLeafVerticalVideo = videoLeaf;
            _pipeLeafVerticalAudio = audioLeaf;
            _verticalVideoPipe = video;
            _verticalAudioPipe = audio;
        }

        if (oldVideoLeaf is not null) UnblockAccept(oldVideo, oldVideoLeaf);
        if (oldAudioLeaf is not null) UnblockAccept(oldAudio, oldAudioLeaf);
        DisposePipe(oldVideo);
        DisposePipe(oldAudio);
    }
}
