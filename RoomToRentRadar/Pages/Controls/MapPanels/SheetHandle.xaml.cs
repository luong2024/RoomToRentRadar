using System.Windows.Input;

namespace RoomToRentRadar.Pages.Controls.MapPanels;

public partial class SheetHandle : ContentView
{
    public static readonly BindableProperty CommandProperty = BindableProperty.Create(
        nameof(Command), typeof(ICommand), typeof(SheetHandle),
        propertyChanged: (view, _, value) => ((SheetHandle)view).Grip.Command = (ICommand?)value);

    public static readonly BindableProperty DescriptionProperty = BindableProperty.Create(
        nameof(Description), typeof(string), typeof(SheetHandle),
        propertyChanged: (view, _, value) =>
            SemanticProperties.SetDescription(((SheetHandle)view).Grip, (string?)value));

    public SheetHandle()
    {
        InitializeComponent();
        // A drag that starts on the grip moves the sheet too; the button would otherwise keep it.
        var pan = new PanGestureRecognizer();
        pan.PanUpdated += (_, e) => FindDragView()?.Drag(e);
        Grip.GestureRecognizers.Add(pan);
    }

    /// <summary>What a tap on the grip does.</summary>
    public ICommand? Command
    {
        get => (ICommand?)GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }

    /// <summary>The name a screen reader gives the grip.</summary>
    public string? Description
    {
        get => (string?)GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    private SheetDragView? FindDragView()
    {
        for (var parent = Parent; parent is not null; parent = parent.Parent)
        {
            if (parent is SheetDragView drag)
            {
                return drag;
            }
        }

        return null;
    }
}
