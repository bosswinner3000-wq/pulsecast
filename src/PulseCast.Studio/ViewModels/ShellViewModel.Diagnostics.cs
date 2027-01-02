using PulseCast.App.Services;

namespace PulseCast.Studio.ViewModels;

public sealed partial class ShellViewModel
{
    private string _errorDetail = string.Empty;

    /// <summary>
    /// Redacted detail of the latest unexpected error. Kept in memory only, because saved
    /// reports never hold exception text.
    /// </summary>
    public string ErrorDetail => _errorDetail;
    public bool HasErrorDetail => _errorDetail.Length > 0;

    private void NoteErrorDetail()
    {
        var raw = PlainMessages.ExceptionIn(_statusCore)
                  ?? PlainMessages.ExceptionIn(_service.Lanes.Primary.LastFailure)
                  ?? PlainMessages.ExceptionIn(_service.Lanes.Also?.LastFailure);
        if (raw is null) return;
        var detail = "Details of the last error: " + DiagnosticRedactor.Redact(raw, CurrentSecrets());
        if (detail == _errorDetail) return;
        _errorDetail = detail;
        RaiseAll(nameof(ErrorDetail), nameof(HasErrorDetail));
    }
}
