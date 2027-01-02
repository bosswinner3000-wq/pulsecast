using PulseCast.App.Services;

namespace PulseCast.Studio.ViewModels;

/// <summary>Vertical preview, second-output details, and the encoder in use.</summary>
public sealed partial class ShellViewModel
{
    private string _primaryLaneStatus = string.Empty;
    private string _encoderNote = string.Empty;

    /// <summary>Shows the vertical picture and edits its layout, as the WinForms Vertical toggle does.</summary>
    public bool IsVerticalPreview
    {
        get => SourcePanel.EditVertical;
        set
        {
            if (value == IsVerticalPreview || _closed) return;
            _service.Vertical.Enabled = value;
            // A frame from an earlier look must not flash up. The cover stays on while hidden.
            if (_service.Preview.IsPrivacyCoverVisible || _service.VerticalPreview.IsPrivacyCoverVisible)
                _service.VerticalPreview.ShowPrivacyCover();
            else _service.VerticalPreview.ClearStoredFrame();
            SourcePanel.EditVertical = value;
            RaiseAll(nameof(IsVerticalPreview), nameof(PreviewHeading));
        }
    }

    public string PreviewHeading => IsVerticalPreview ? "Vertical preview" : "What viewers see";

    public bool NeedsAlsoDetails => VerticalRecording.NeedsPublishDetails(AlsoSendTo);
    public string PrimaryLaneStatus => _primaryLaneStatus;

    public string EncoderNote => _encoderNote;
    public bool HasEncoderNote => _encoderNote.Length > 0;

    private void ConnectParity()
    {
        IsVerticalPreview = HasAlso;
        ConnectRecordingSummary();
    }

    private EncoderSelectionResult? _notedEncoder;

    /// <summary>A graphics encoder can fail after Go live returns, so report that fallback too.</summary>
    private void NoteLateFallback()
    {
        if (_service.LastEncoderSelection is { FellBack: true } chosen && !ReferenceEquals(chosen, _notedEncoder)
            && !_session.StartRequested)
        {
            NoteEncoder();
        }
    }

    private void NoteEncoder()
    {
        var note = _service.LastEncoderSelectionExplanation ?? string.Empty;
        _notedEncoder = _service.LastEncoderSelection;
        // Auto choosing the Windows encoder is normal. Losing a chosen or probed one is worth saying.
        var chosen = _service.LastEncoderSelection;
        var fellBack = chosen is { FellBack: true } && !note.StartsWith("Auto:", StringComparison.Ordinal);
        _encoderNote = DiagnosticRedactor.Redact(PlainMessages.Encoder(chosen, fellBack), StreamKey, AlsoStreamKey);
        RaiseAll(nameof(EncoderNote), nameof(HasEncoderNote));
        if (fellBack)
        {
            _notice = Join(_notice, $"Your graphics encoder isn't available, so PulseCast is using {chosen!.SelectedLabel}.");
        }
    }

    private static bool InTrouble(DestinationLaneState? lane) => lane is { Status: StreamStatus.Failed or StreamStatus.Reconnecting };

    private string WithLanes(string text)
    {
        text = WithLaneStatus(text);
        return _service.ContinuedRecordingPath is { } copy && !_hidden
            ? $"{text} After reconnecting, your copy continues in {copy}"
            : text;
    }

    private string WithLaneStatus(string text)
    {
        if (!HasAlso) return text;
        var lanes = _service.Lanes;
        if (IsRunning)
        {
            if (InTrouble(lanes.Primary) && !_hidden)
            {
                text = lanes.Also is { Status: StreamStatus.Running }
                    ? $"Your main output has a problem. {_primaryLaneStatus}. The vertical output is still running."
                    : _primaryLaneStatus;
            }

            return InTrouble(lanes.Also) ? $"{text} {_laneStatus}" : text;
        }

        return VerticalRecording.IsSelected(AlsoSendTo) && lanes.Also?.RecordingNote is { Length: > 0 } saved
            ? $"{text} Vertical recording: {saved}"
            : text;
    }
}
