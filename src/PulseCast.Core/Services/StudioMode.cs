using PulseCast.App.Capture;

namespace PulseCast.App.Services;

/// <summary>
/// Milestone 5.3 optional studio mode: a second look before it goes out, plus cut/fade.
/// Not the default window — off until the user turns it on.
/// Preview/program frames are copied and disposed so transitions do not leak buffers.
/// Privacy cover hides live program frames.
/// </summary>
public sealed class StudioMode : IDisposable
{
    public const bool IsEnabledByDefault = false;
    public const bool IsDefaultWindow = false;

    public static readonly StudioTransition[] Transitions =
    {
        StudioTransition.Cut,
        StudioTransition.Fade
    };

    /// <summary>
    /// Studio mode stays optional behind Advanced — it must not become the default main window.
    /// </summary>
    public const string DefaultWindowHonesty =
        "Studio mode is optional and off by default — it is not the default window. Turn it on in Advanced for a second look before out.";

    public const string FadeHonesty =
        "Fade blends from the last picture into the new layout over half a second. Hiding everything is always immediate.";

    private readonly object _gate = new();
    private byte[]? _previewFrame;
    private byte[]? _programFrame;
    private int _previewWidth;
    private int _previewHeight;
    private int _programWidth;
    private int _programHeight;
    private bool _privacyCover;
    private bool _disposed;

    /// <summary>Shared with the layer graph, so every video pump sees the same requests.</summary>
    internal TimedFade Fade { get; set; } = new();

    public bool IsEnabled { get; private set; }
    public StudioTransition Transition { get; set; } = StudioTransition.Cut;
    public StudioTransition? LastAppliedTransition { get; private set; }
    public string? PreviewLook { get; private set; }
    public string? ProgramLook { get; private set; }
    public bool HasPendingPreview => !string.IsNullOrEmpty(PreviewLook) || _previewFrame is not null;
    public bool IsPrivacyCoverVisible => _privacyCover;
    public bool HasPreviewFrame
    {
        get { lock (_gate) return _previewFrame is not null; }
    }

    public bool HasProgramFrame
    {
        get { lock (_gate) return _programFrame is not null && !_privacyCover; }
    }

    public void Enable()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        IsEnabled = true;
    }

    public void Disable()
    {
        IsEnabled = false;
        lock (_gate)
        {
            Fade.Cancel();
            PreviewLook = null;
            ClearPreviewUnlocked();
        }
    }

    public void StagePreview(string look)
    {
        if (!IsEnabled || _disposed)
        {
            return;
        }

        PreviewLook = look ?? string.Empty;
    }

    public void StagePreviewFrame(ReadOnlySpan<byte> bgra, int width, int height)
    {
        if (!IsEnabled || _disposed || _privacyCover)
        {
            return;
        }

        if (width <= 0 || height <= 0)
        {
            return;
        }

        var expected = checked(width * height * 4);
        if (bgra.Length < expected)
        {
            return;
        }

        lock (_gate)
        {
            if (!IsEnabled || _disposed || _privacyCover)
            {
                return;
            }

            // Take moves this buffer to _programFrame and clears the field, so reuse never touches program.
            if (_previewFrame is null || _previewFrame.Length != expected)
            {
                _previewFrame = new byte[expected];
            }

            bgra.Slice(0, expected).CopyTo(_previewFrame);
            _previewWidth = width;
            _previewHeight = height;
            PreviewLook ??= $"frame:{width}x{height}";
        }
    }

    public bool Take(out string? applied)
    {
        applied = null;
        if (!IsEnabled || _disposed || !HasPendingPreview)
        {
            return false;
        }

        lock (_gate)
        {
            if (!IsEnabled || _disposed)
            {
                return false;
            }

            applied = PreviewLook;
            ProgramLook = PreviewLook;
            LastAppliedTransition = Transition;
            if (LastAppliedTransition != StudioTransition.Fade)
            {
                Fade.Cancel();
            }

            PreviewLook = null;

            _programFrame = _previewFrame;
            _programWidth = _previewWidth;
            _programHeight = _previewHeight;
            _previewFrame = null;
            _previewWidth = 0;
            _previewHeight = 0;
            return applied is not null || _programFrame is not null;
        }
    }

    /// <summary>Applies a layout change with the transition chosen by the last Take.</summary>
    internal void ApplyTaken(Action applyLayout)
    {
        TimedFade.Request? fade = null;
        if (LastAppliedTransition == StudioTransition.Fade)
        {
            // Wait out a frame being painted before taking _gate, so privacy off never waits here.
            lock (Fade.ComposeGate)
            {
                lock (_gate)
                {
                    if (IsEnabled && !_disposed && !_privacyCover && LastAppliedTransition == StudioTransition.Fade)
                    {
                        fade = Fade.Begin();
                    }
                }
            }
        }

        try
        {
            applyLayout();
        }
        finally
        {
            if (fade is not null)
            {
                Fade.Release(fade);
            }
        }
    }

    public bool TryCopyProgramFrame(Span<byte> destination, out int width, out int height)
    {
        lock (_gate)
        {
            if (_privacyCover || _programFrame is null)
            {
                width = 0;
                height = 0;
                return false;
            }

            width = _programWidth;
            height = _programHeight;
            if (destination.Length < _programFrame.Length)
            {
                return false;
            }

            _programFrame.CopyTo(destination);
            return true;
        }
    }

    public void SetPrivacyCover(bool covered)
    {
        lock (_gate)
        {
            _privacyCover = covered;
            if (covered)
            {
                Fade.Cancel();
                ClearPreviewUnlocked();
                _programFrame = null;
                _programWidth = 0;
                _programHeight = 0;
                PreviewLook = null;
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            Fade.Cancel();
            IsEnabled = false;
            PreviewLook = null;
            ProgramLook = null;
            ClearPreviewUnlocked();
            _programFrame = null;
            _programWidth = 0;
            _programHeight = 0;
        }
    }

    public static string DisplayName(StudioTransition transition) => transition switch
    {
        StudioTransition.Fade => "Fade",
        _ => "Cut"
    };

    public static StudioTransition ParseTransition(string? text)
    {
        if (string.Equals(text, "Fade", StringComparison.OrdinalIgnoreCase))
        {
            return StudioTransition.Fade;
        }

        return StudioTransition.Cut;
    }

    private void ClearPreviewUnlocked()
    {
        _previewFrame = null;
        _previewWidth = 0;
        _previewHeight = 0;
    }
}

public enum StudioTransition
{
    Cut,
    Fade
}
