using Microsoft.Maui;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace RoomToRentRadar.Pages.Controls.ListingEditor;

/// <summary>
/// ADR-006: keeps the listing editor's parent <see cref="ScrollView"/> from stealing a gesture that starts on
/// the map. The map control and its Map tab instance stay untouched; every other touch still scrolls the step.
/// </summary>
public partial class MapTouchGuard : ContentView
{
    private readonly HashSet<long> _activeTouches = [];
    private VisualElement? _surface;

    public MapTouchGuard()
    {
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object? sender, EventArgs e) => Attach();

    private void OnUnloaded(object? sender, EventArgs e) => Detach();

    private void Attach()
    {
        if (_surface is not null)
        {
            return;
        }

        _surface = FindSurface(this);
        switch (_surface)
        {
            case SKCanvasView canvas:
                canvas.Touch += OnSurfaceTouch;
                break;
            case SKGLView gl:
                gl.Touch += OnSurfaceTouch;
                break;
        }
    }

    private void Detach()
    {
        switch (_surface)
        {
            case SKCanvasView canvas:
                canvas.Touch -= OnSurfaceTouch;
                break;
            case SKGLView gl:
                gl.Touch -= OnSurfaceTouch;
                break;
        }

        _surface = null;
        _activeTouches.Clear();
        SetParentScrollLock(false);
    }

    // The map library owns the gesture; here we only tell the platform scroll container to stand aside
    // while at least one finger stays on the map, so a second finger still pinches instead of scrolling.
    private void OnSurfaceTouch(object? sender, SKTouchEventArgs e)
    {
        switch (e.ActionType)
        {
            case SKTouchAction.Pressed:
                _activeTouches.Add(e.Id);
                SetParentScrollLock(true);
                break;
            case SKTouchAction.Released:
                Release(e.Id);
                break;
            case SKTouchAction.Cancelled:
                _activeTouches.Clear();
                SetParentScrollLock(false);
                break;
            case SKTouchAction.Exited when !e.InContact:
                Release(e.Id);
                break;
        }
    }

    private void Release(long id)
    {
        _activeTouches.Remove(id);
        if (_activeTouches.Count == 0)
        {
            SetParentScrollLock(false);
        }
    }

    private static VisualElement? FindSurface(IVisualTreeElement root)
    {
        foreach (var child in root.GetVisualChildren())
        {
            if (child is not VisualElement element)
            {
                continue;
            }

            if (element is SKCanvasView or SKGLView)
            {
                return element;
            }

            if (FindSurface(element) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    partial void SetParentScrollLock(bool locked);
}
