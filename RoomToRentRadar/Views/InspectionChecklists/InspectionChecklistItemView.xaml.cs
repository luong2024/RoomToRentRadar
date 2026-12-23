namespace RoomToRentRadar.Views.InspectionChecklists;

public partial class InspectionChecklistItemView : ContentView
{
    public InspectionChecklistItemView() => InitializeComponent();

    public event EventHandler<FocusEventArgs>? NoteFocused;

    private void OnNoteFocused(object? sender, FocusEventArgs args)
    {
        VisualStateManager.GoToState(NoteBorder, "Focused");
        NoteFocused?.Invoke(sender, args);
    }

    private void OnNoteUnfocused(object? sender, FocusEventArgs args) =>
        VisualStateManager.GoToState(NoteBorder, "Normal");
}
