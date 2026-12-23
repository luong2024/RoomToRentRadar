using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Core.Localization;
using RoomToRentRadar.Models.InspectionChecklists;

namespace RoomToRentRadar.ViewModels.InspectionChecklists;

public sealed partial class InspectionChecklistItemViewModel : ObservableObject
{
    private readonly SaveInspectionChecklistItem _original;
    private readonly InspectionChecklistItemDefinition? _definition;
    private readonly string _serverLabel;

    public InspectionChecklistItemViewModel(InspectionChecklistItemDto item)
    {
        Code = item.Code;
        _definition = InspectionChecklistItemCatalog.Find(item.Code);
        _serverLabel = item.Label;
        _isCompleted = item.IsCompleted;
        _note = item.Note ?? string.Empty;
        _original = ToUpdate();
    }

    public string Code { get; }
    public string IconSource => _definition?.IconSource ?? "inspection_checklist.png";
    public int NoteLimit => SaveInspectionChecklistItem.MaxNoteLength;
    public string Title => _definition is { } definition ? Text(definition.TitleKey) : _serverLabel;
    public string Hint => Text(_definition?.HintKey ?? "Inspection_Hint_generic");
    public string StatusText => Text(IsCompleted ? "Inspection_Checked" : "Inspection_ToCheck");
    public string NoteCounter => $"{Note.Length}/{NoteLimit}";
    public bool HasChanges => ToUpdate() != _original;
    public bool IsValid => Note.Length <= NoteLimit;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText), nameof(HasChanges))]
    private bool _isCompleted;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NoteCounter), nameof(HasChanges), nameof(IsValid))]
    private string _note = string.Empty;

    [ObservableProperty] private bool _isEditable = true;

    [RelayCommand]
    private void Toggle() { if (IsEditable) IsCompleted = !IsCompleted; }

    public SaveInspectionChecklistItem ToUpdate() => new(Code, IsCompleted,
        string.IsNullOrWhiteSpace(Note) ? null : Note.Trim());

    internal void RefreshLocalization()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Hint));
        OnPropertyChanged(nameof(StatusText));
    }

    private static string Text(string key) => LocalizationResourceManager.Instance[key];
}
