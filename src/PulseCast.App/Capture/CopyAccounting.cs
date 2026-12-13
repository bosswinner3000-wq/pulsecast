namespace PulseCast.App.Capture;

/// <summary>
/// Explicit GPU/CPU transfer accounting for the Milestone 1.3 compatibility bridge.
/// This path is intentionally a CPU bridge — it does not claim zero-copy.
/// </summary>
public sealed class CopyAccounting
{
    private long _gpuToCpuBytes;
    private long _cpuFormatConversionBytes;
    private long _pipeWriteBytes;
    private long _droppedVideoFrames;
    private long _droppedAudioChunks;
    private long _videoFramesPublished;
    private long _audioChunksPublished;

    public long GpuToCpuBytes => Interlocked.Read(ref _gpuToCpuBytes);
    public long CpuFormatConversionBytes => Interlocked.Read(ref _cpuFormatConversionBytes);
    public long PipeWriteBytes => Interlocked.Read(ref _pipeWriteBytes);
    public long DroppedVideoFrames => Interlocked.Read(ref _droppedVideoFrames);
    public long DroppedAudioChunks => Interlocked.Read(ref _droppedAudioChunks);
    public long VideoFramesPublished => Interlocked.Read(ref _videoFramesPublished);
    public long AudioChunksPublished => Interlocked.Read(ref _audioChunksPublished);

    public void AddGpuToCpu(long bytes)
    {
        if (bytes > 0)
        {
            Interlocked.Add(ref _gpuToCpuBytes, bytes);
        }
    }

    public void AddCpuFormatConversion(long bytes)
    {
        if (bytes > 0)
        {
            Interlocked.Add(ref _cpuFormatConversionBytes, bytes);
        }
    }

    public void AddPipeWrite(long bytes)
    {
        if (bytes > 0)
        {
            Interlocked.Add(ref _pipeWriteBytes, bytes);
        }
    }

    public void AddDroppedVideo(long count = 1) => Interlocked.Add(ref _droppedVideoFrames, count);

    public void AddDroppedAudio(long count = 1) => Interlocked.Add(ref _droppedAudioChunks, count);

    public void AddPublishedVideo(long count = 1) => Interlocked.Add(ref _videoFramesPublished, count);

    public void AddPublishedAudio(long count = 1) => Interlocked.Add(ref _audioChunksPublished, count);

    public void Reset()
    {
        Interlocked.Exchange(ref _gpuToCpuBytes, 0);
        Interlocked.Exchange(ref _cpuFormatConversionBytes, 0);
        Interlocked.Exchange(ref _pipeWriteBytes, 0);
        Interlocked.Exchange(ref _droppedVideoFrames, 0);
        Interlocked.Exchange(ref _droppedAudioChunks, 0);
        Interlocked.Exchange(ref _videoFramesPublished, 0);
        Interlocked.Exchange(ref _audioChunksPublished, 0);
    }

    public string Summarize() =>
        $"bridge=cpu-copy gpu→cpu={GpuToCpuBytes}B cpu-fmt={CpuFormatConversionBytes}B pipe={PipeWriteBytes}B " +
        $"v_pub={VideoFramesPublished} v_drop={DroppedVideoFrames} a_pub={AudioChunksPublished} a_drop={DroppedAudioChunks}";

    public string SummarizeWith(PipelineTelemetry? telemetry) =>
        telemetry is null ? Summarize() : Summarize() + " | " + telemetry.Summarize();
}
