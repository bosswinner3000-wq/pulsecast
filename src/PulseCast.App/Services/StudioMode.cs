namespace PulseCast.App.Services;

/// <summary>
/// Milestone 5.3 optional studio mode: a second look before it goes out, plus cut/fade.
/// Not the default window — off until the user turns it on.
/// </summary>
public sealed class StudioMode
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
        "Studio mode is optional and off by default — it is not the default window. Turn it on in Advanced for a second look before out, with Cut or Fade.";

    public bool IsEnabled { get; private set; }
    public StudioTransition Transition { get; set; } = StudioTransition.Cut;
    public StudioTransition? LastAppliedTransition { get; private set; }
    public string? PreviewLook { get; private set; }
    public string? ProgramLook { get; private set; }
    public bool HasPendingPreview => !string.IsNullOrEmpty(PreviewLook);

    public void Enable() => IsEnabled = true;

    public void Disable()
    {
        IsEnabled = false;
        PreviewLook = null;
    }

    public void StagePreview(string look)
    {
        if (!IsEnabled)
        {
            return;
        }

        PreviewLook = look ?? string.Empty;
    }

    public bool Take(out string? applied)
    {
        applied = null;
        if (!IsEnabled || string.IsNullOrEmpty(PreviewLook))
        {
            return false;
        }

        applied = PreviewLook;
        ProgramLook = PreviewLook;
        LastAppliedTransition = Transition;
        PreviewLook = null;
        return true;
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
}

public enum StudioTransition
{
    Cut,
    Fade
}
