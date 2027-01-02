using PulseCast.App.Services;
using PulseCast.Studio.Mvvm;

namespace PulseCast.Studio.ViewModels;

/// <summary>Lasting note under a key box, and the inline question before a key saved elsewhere is deleted.</summary>
public sealed class KeyNoteViewModel : ObservableObject
{
    private readonly Action _delete;
    private string _note = string.Empty;
    private string _question = string.Empty;

    internal KeyNoteViewModel(Action delete)
    {
        _delete = delete;
        ConfirmDelete = new RelayCommand(() =>
        {
            if (!IsAsking) return;
            Cancel();
            _delete();
        });
        Keep = new RelayCommand(Cancel);
    }

    public RelayCommand ConfirmDelete { get; }
    public RelayCommand Keep { get; }
    public string Note => _note;
    public bool HasNote => _note.Length > 0 && !IsAsking;
    public string Question => _question;
    public bool IsAsking => _question.Length > 0;

    internal void Show(string? note)
    {
        if (Set(ref _note, note ?? string.Empty, nameof(Note))) Raise(nameof(HasNote));
    }

    internal void Ask(string question) => SetQuestion(question);
    internal void Cancel() => SetQuestion(string.Empty);

    private void SetQuestion(string question)
    {
        if (!Set(ref _question, question, nameof(Question))) return;
        Raise(nameof(IsAsking));
        Raise(nameof(HasNote));
    }
}

public sealed partial class ShellViewModel
{
    private KeyNoteViewModel? _keyNote;
    private KeyNoteViewModel? _alsoKeyNote;
    private bool _deleteConfirmed;

    public KeyNoteViewModel KeyNote => _keyNote ??= new(() => DeleteConfirmedKey(StreamKeySlot.Primary));
    public KeyNoteViewModel AlsoKeyNote => _alsoKeyNote ??= new(() => DeleteConfirmedKey(StreamKeySlot.Also));

    private KeyNoteViewModel NoteFor(StreamKeySlot slot) => slot == StreamKeySlot.Also ? AlsoKeyNote : KeyNote;

    private void DeleteConfirmedKey(StreamKeySlot slot)
    {
        _deleteConfirmed = true;
        try { ChangeReuse(slot, false); }
        finally { _deleteConfirmed = false; }
    }

    /// <summary>True when the change waits for an answer. The checkbox goes back to checked meanwhile.</summary>
    private bool AskBeforeDeletingKey(StreamKeySlot slot)
    {
        if (_deleteConfirmed || SafeMode.IsActive || !_preferences.SavedKeyIsElsewhere(slot)) return false;
        var also = slot == StreamKeySlot.Also;
        NoteFor(slot).Ask($"Delete the {(also ? "second key" : "key")} saved for {_preferences.SavedKeyPlace(slot)}? You can't undo this.");
        _host.Post(() => Raise(also ? nameof(RememberAlsoKey) : nameof(RememberKey)));
        return true;
    }

    private void RefreshKeyNotes()
    {
        KeyNote.Show(_preferences.KeptKeyNote(StreamKeySlot.Primary, StreamKey));
        AlsoKeyNote.Show(_preferences.KeptKeyNote(StreamKeySlot.Also, AlsoStreamKey));
        if (!IsEditing || !IsSettingsOpen) AlsoKeyNote.Cancel();
        if (!IsEditing) KeyNote.Cancel();
    }
}
