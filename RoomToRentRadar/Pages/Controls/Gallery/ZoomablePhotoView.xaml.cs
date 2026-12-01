namespace RoomToRentRadar.Pages.Controls.Gallery;

/// <summary>
/// SCR-ROOM-02 photo surface: shows the cached thumbnail first and the medium rendition on top
/// (BR-MED-04), supports pinch/double-tap zoom over 1x-4x and panning only while zoomed so the
/// horizontal swipe of the gallery keeps working.
/// </summary>
public partial class ZoomablePhotoView : ContentView
{
    private const double MinScale = 1d;
    private const double MaxScale = 4d;
    private const double DoubleTapScale = 2.5d;
    private const double ZoomThreshold = 1.01d;
    private const int ImageCacheDays = 7;

    private readonly PanGestureRecognizer _panGesture = new();

    private double _pinchStartScale = MinScale;
    private double _panStartX;
    private double _panStartY;

    public ZoomablePhotoView()
    {
        InitializeComponent();
        _panGesture.PanUpdated += OnPanUpdated;
    }

    /// <summary>Raised only while the photo is not zoomed, so panning never changes the gallery item.</summary>
    public event EventHandler? SwipedLeft;

    public event EventHandler? SwipedRight;

    public static readonly BindableProperty ThumbSourceProperty = BindableProperty.Create(
        nameof(ThumbSource), typeof(string), typeof(ZoomablePhotoView), string.Empty,
        propertyChanged: (bindable, _, newValue) => ((ZoomablePhotoView)bindable).ApplyThumbSource((string?)newValue));

    public static readonly BindableProperty ImageSourceProperty = BindableProperty.Create(
        nameof(ImageSource), typeof(string), typeof(ZoomablePhotoView), string.Empty,
        propertyChanged: (bindable, _, newValue) => ((ZoomablePhotoView)bindable).ApplyImageSource((string?)newValue));

    public static readonly BindablePropertyKey IsZoomedPropertyKey = BindableProperty.CreateReadOnly(
        nameof(IsZoomed), typeof(bool), typeof(ZoomablePhotoView), false);

    public static readonly BindableProperty IsZoomedProperty = IsZoomedPropertyKey.BindableProperty;

    /// <summary>Fast, low-resolution rendition shown while the medium photo downloads.</summary>
    public string ThumbSource
    {
        get => (string)GetValue(ThumbSourceProperty);
        set => SetValue(ThumbSourceProperty, value);
    }

    /// <summary>Medium (or full) rendition layered on top of the thumbnail.</summary>
    public string ImageSource
    {
        get => (string)GetValue(ImageSourceProperty);
        set => SetValue(ImageSourceProperty, value);
    }

    /// <summary>True while the photo is scaled above 1x; the gallery disables swipe then.</summary>
    public bool IsZoomed => (bool)GetValue(IsZoomedProperty);

    /// <summary>Returns the photo to 1x without a transition.</summary>
    public void Reset()
    {
        ImageHost.Scale = MinScale;
        ImageHost.TranslationX = 0;
        ImageHost.TranslationY = 0;
        SetIsZoomed(false);
    }

    private void ApplyThumbSource(string? source)
    {
        ThumbImage.Source = CreateImageSource(source);
        Reset();
    }

    private void ApplyImageSource(string? source)
    {
        PhotoImage.Source = CreateImageSource(source);
        Reset();
    }

    private static Microsoft.Maui.Controls.ImageSource? CreateImageSource(string? source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return null;
        }

        if (File.Exists(source))
        {
            return Microsoft.Maui.Controls.ImageSource.FromFile(source);
        }

        if (!Uri.TryCreate(source, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeFile))
        {
            return null;
        }

        if (uri.Scheme == Uri.UriSchemeFile)
        {
            return Microsoft.Maui.Controls.ImageSource.FromFile(uri.LocalPath);
        }

        return new UriImageSource
        {
            Uri = uri,
            CachingEnabled = true,
            CacheValidity = TimeSpan.FromDays(ImageCacheDays),
        };
    }

    private void OnPinchUpdated(object? sender, PinchGestureUpdatedEventArgs e)
    {
        switch (e.Status)
        {
            case GestureStatus.Started:
                _pinchStartScale = ImageHost.Scale;
                break;

            case GestureStatus.Running:
                SetScale(_pinchStartScale * e.Scale);
                break;

            case GestureStatus.Completed:
            case GestureStatus.Canceled:
                SetScale(ImageHost.Scale);
                break;
        }
    }

    private void OnPanUpdated(object? sender, PanUpdatedEventArgs e)
    {
        if (!IsZoomed)
        {
            return;
        }

        switch (e.StatusType)
        {
            case GestureStatus.Started:
                _panStartX = ImageHost.TranslationX;
                _panStartY = ImageHost.TranslationY;
                break;

            case GestureStatus.Running:
                ImageHost.TranslationX = _panStartX + e.TotalX;
                ImageHost.TranslationY = _panStartY + e.TotalY;
                ClampTranslation();
                break;

            case GestureStatus.Completed:
            case GestureStatus.Canceled:
                ClampTranslation();
                break;
        }
    }

    private void OnDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (IsZoomed)
        {
            Reset();
            return;
        }

        SetScale(DoubleTapScale);
    }

    private void OnSwipedLeft(object? sender, SwipedEventArgs e)
    {
        if (!IsZoomed)
        {
            SwipedLeft?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnSwipedRight(object? sender, SwipedEventArgs e)
    {
        if (!IsZoomed)
        {
            SwipedRight?.Invoke(this, EventArgs.Empty);
        }
    }

    private void SetScale(double scale)
    {
        var clamped = Math.Clamp(scale, MinScale, MaxScale);
        ImageHost.Scale = clamped;
        SetIsZoomed(clamped > ZoomThreshold);

        if (IsZoomed)
        {
            ClampTranslation();
        }
        else
        {
            ImageHost.TranslationX = 0;
            ImageHost.TranslationY = 0;
        }
    }

    private void ClampTranslation()
    {
        var maxX = Math.Max(0, (ImageHost.Scale - 1) * ImageHost.Width / 2);
        var maxY = Math.Max(0, (ImageHost.Scale - 1) * ImageHost.Height / 2);

        ImageHost.TranslationX = Math.Clamp(ImageHost.TranslationX, -maxX, maxX);
        ImageHost.TranslationY = Math.Clamp(ImageHost.TranslationY, -maxY, maxY);
    }

    private void SetIsZoomed(bool isZoomed)
    {
        if (IsZoomed == isZoomed)
        {
            return;
        }

        SetValue(IsZoomedPropertyKey, isZoomed);

        // Panning is only interesting while zoomed; detaching it keeps the gallery swipe usable.
        if (isZoomed)
        {
            if (!Root.GestureRecognizers.Contains(_panGesture))
            {
                Root.GestureRecognizers.Add(_panGesture);
            }
        }
        else
        {
            Root.GestureRecognizers.Remove(_panGesture);
        }
    }
}
