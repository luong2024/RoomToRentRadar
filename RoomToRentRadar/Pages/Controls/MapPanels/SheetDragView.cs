using System.Windows.Input;
using RoomToRentRadar.Services.Maps.Core;

namespace RoomToRentRadar.Pages.Controls.MapPanels;

/// <summary>
/// The part of a card or sheet that can be dragged up or down, or tapped. The target follows the finger a
/// little and springs back; the commands decide what changes.
/// </summary>
public sealed class SheetDragView : ContentView
{
    // How far the target moves with the finger; the drag itself decides, not the distance moved.
    private const double MaximumFollow = 120;

    public static readonly BindableProperty TargetProperty = BindableProperty.Create(
        nameof(Target), typeof(VisualElement), typeof(SheetDragView));

    public static readonly BindableProperty UpCommandProperty = BindableProperty.Create(
        nameof(UpCommand), typeof(ICommand), typeof(SheetDragView));

    public static readonly BindableProperty DownCommandProperty = BindableProperty.Create(
        nameof(DownCommand), typeof(ICommand), typeof(SheetDragView));

    public static readonly BindableProperty TapCommandProperty = BindableProperty.Create(
        nameof(TapCommand), typeof(ICommand), typeof(SheetDragView));

    private double _totalY;

    public SheetDragView()
    {
        var pan = new PanGestureRecognizer();
        pan.PanUpdated += (_, e) => Drag(e);
        GestureRecognizers.Add(pan);
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => Run(TapCommand);
        GestureRecognizers.Add(tap);
    }

    public VisualElement? Target
    {
        get => (VisualElement?)GetValue(TargetProperty);
        set => SetValue(TargetProperty, value);
    }

    public ICommand? UpCommand
    {
        get => (ICommand?)GetValue(UpCommandProperty);
        set => SetValue(UpCommandProperty, value);
    }

    public ICommand? DownCommand
    {
        get => (ICommand?)GetValue(DownCommandProperty);
        set => SetValue(DownCommandProperty, value);
    }

    public ICommand? TapCommand
    {
        get => (ICommand?)GetValue(TapCommandProperty);
        set => SetValue(TapCommandProperty, value);
    }

    /// <summary>Follows a drag, also one that a child such as the grip reports.</summary>
    internal void Drag(PanUpdatedEventArgs e)
    {
        var moving = Target ?? this;
        switch (e.StatusType)
        {
            case GestureStatus.Started:
                _totalY = 0;
                break;
            case GestureStatus.Running:
                // Measured from where the finger went down.
                _totalY = e.TotalY;
                moving.TranslationY = Math.Clamp(_totalY, -MaximumFollow, MaximumFollow);
                break;
            case GestureStatus.Completed:
                var result = SheetDrag.Decide(_totalY);
                _ = moving.TranslateToAsync(0, 0, 120, Easing.CubicOut);
                Run(result switch
                {
                    SheetDragResult.Up => UpCommand,
                    SheetDragResult.Down => DownCommand,
                    _ => null
                });
                break;
            default:
                moving.TranslationY = 0;
                break;
        }
    }

    private static void Run(ICommand? command)
    {
        if (command?.CanExecute(null) == true)
        {
            command.Execute(null);
        }
    }
}
