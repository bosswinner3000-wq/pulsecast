namespace PulseCast.App.Services;

/// <summary>
/// Plain-words load / dropped-frame warning slot for Milestone 1.6-style status.
/// Filled by a health monitor when present; remote and other surfaces read <see cref="PlainText"/>.
/// </summary>
public sealed class LoadWarningHolder
{
    private string? _plainText;

    public string? PlainText
    {
        get => _plainText;
        set => _plainText = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    public void Clear() => _plainText = null;
}
