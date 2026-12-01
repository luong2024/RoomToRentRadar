using System.Windows.Input;

namespace RoomToRentRadar.Pages.Controls.MapPanels;

public partial class SheetHandle : ContentView
{
    // A screen reader clicks the button and a finger is reported as a tap; should both arrive for one
    // touch, the sheet must still move one step only.
    private const long RepeatGuardMilliseconds = 400;

    public static readonly BindableProperty CommandProperty = BindableProperty.Create(
        nameof(Command), typeof(ICommand), typeof(SheetHandle));

    public static readonly BindableProperty DescriptionProperty = BindableProperty.Create(
        nameof(Description), typeof(string), typeof(SheetHandle),
        propertyChanged: (view, _, value) =>
            SemanticProperties.SetDescription(((SheetHandle)view).Grip, (string?)value));

    private long? _lastRun;

    public SheetHandle()
    {
        InitializeComponent();
        Grip.Clicked += (_, _) => Run();
        // With a drag recognizer on it the button no longer sees a finger's tap, so a tap one is needed.
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => Run();
        Grip.GestureRecognizers.Add(tap);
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

    private void Run()
    {
        var now = Environment.TickCount64;
        if (now - _lastRun < RepeatGuardMilliseconds || Command?.CanExecute(null) != true)
        {
            return;
        }

        _lastRun = now;
        Command.Execute(null);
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
