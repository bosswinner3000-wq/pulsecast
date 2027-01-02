namespace PulseCast.App.Capture;

public enum CaptureSelectionOutcome
{
    Selected,
    Canceled,
    Denied,
    Unsupported
}

public sealed record CaptureSourceSelection(
    CaptureSelectionOutcome Outcome,
    string? DisplayName,
    string? SourceKind,
    string? Detail);
