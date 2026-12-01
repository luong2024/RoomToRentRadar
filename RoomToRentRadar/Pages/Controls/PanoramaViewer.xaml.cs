using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace RoomToRentRadar.Pages.Controls;

/// <summary>
/// SCR-ROOM-03 360° viewer: hosts the bundled Pannellum build in a <see cref="HybridWebView"/>,
/// serves the cached equirectangular photo through the private <c>/__panorama_cache__/</c> route
/// and forwards device-motion angles (ADR-008, BR-MED-05).
/// </summary>
public partial class PanoramaViewer : ContentView
{
    private const string CacheRoutePrefix = "/__panorama_cache__/";
    private const int MotionThrottleMilliseconds = 33;

    private readonly Stopwatch _motionClock = Stopwatch.StartNew();

    private TimeSpan? _lastMotionSentAt;
    private bool _handlersAttached;
    private bool _isWebViewReady;
    private bool _isLoaded;
    private bool _hasError;
    private bool _isDisposed;

    public PanoramaViewer()
    {
        InitializeComponent();
        AttachHandlers();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        UpdateOverlays();
    }

    public static readonly BindableProperty PanoramaCachePathProperty = BindableProperty.Create(
        nameof(PanoramaCachePath), typeof(string), typeof(PanoramaViewer), string.Empty,
        propertyChanged: (bindable, _, _) => ((PanoramaViewer)bindable).OnPanoramaCachePathChanged());

    public static readonly BindableProperty PanoramaContentTypeProperty = BindableProperty.Create(
        nameof(PanoramaContentType), typeof(string), typeof(PanoramaViewer), "image/jpeg");

    public static readonly BindableProperty IsLoadingProperty = BindableProperty.Create(
        nameof(IsLoading), typeof(bool), typeof(PanoramaViewer), true, BindingMode.TwoWay,
        propertyChanged: (bindable, _, _) => ((PanoramaViewer)bindable).UpdateOverlays());

    /// <summary>Absolute path of the cached equirectangular panorama shown by the viewer.</summary>
    public string PanoramaCachePath
    {
        get => (string)GetValue(PanoramaCachePathProperty);
        set => SetValue(PanoramaCachePathProperty, value);
    }

    /// <summary>MIME type used when the viewer streams the cached panorama back to Pannellum.</summary>
    public string PanoramaContentType
    {
        get => (string)GetValue(PanoramaContentTypeProperty);
        set => SetValue(PanoramaContentTypeProperty, value);
    }

    public bool IsLoading
    {
        get => (bool)GetValue(IsLoadingProperty);
        set => SetValue(IsLoadingProperty, value);
    }

    /// <summary>Raised when Pannellum could not load the panorama (UC-04 A2).</summary>
    public event EventHandler? LoadFailed;

    /// <summary>Aims the panorama at the given yaw/pitch (degrees), throttled to ~30 messages per second.</summary>
    public void UpdateMotion(double yawDegrees, double pitchDegrees)
    {
        if (_isDisposed || !_isWebViewReady || !_isLoaded)
        {
            return;
        }

        var now = _motionClock.Elapsed;
        if (_lastMotionSentAt is { } lastSentAt &&
            now - lastSentAt < TimeSpan.FromMilliseconds(MotionThrottleMilliseconds))
        {
            return;
        }

        _lastMotionSentAt = now;

        var yaw = NormalizeDegrees(yawDegrees).ToString("0.##", CultureInfo.InvariantCulture);
        var pitch = pitchDegrees.ToString("0.##", CultureInfo.InvariantCulture);
        SendRaw($"{{\"type\":\"motion\",\"yaw\":{yaw},\"pitch\":{pitch}}}");
    }

    /// <summary>Tears down the Pannellum viewer and detaches the web view handlers. Safe to call repeatedly.</summary>
    public void DisposeViewer()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _isLoaded = false;
        _hasError = false;

        if (_isWebViewReady)
        {
            SendRaw("{\"type\":\"dispose\"}");
        }

        DetachHandlers();
        UpdateOverlays();
    }

    private static double NormalizeDegrees(double degrees)
    {
        var normalized = degrees % 360d;
        return normalized < 0d ? normalized + 360d : normalized;
    }

    private void OnLoaded(object? sender, EventArgs e)
    {
        if (_isDisposed)
        {
            Refresh();
        }
    }

    /// <summary>Re-attaches after the hosting page was hidden and shows the current panorama again.</summary>
    public void Refresh()
    {
        _isDisposed = false;
        AttachHandlers();
        _isLoaded = false;
        _hasError = false;
        IsLoading = !string.IsNullOrWhiteSpace(PanoramaCachePath);
        SendLoadIfPossible();
        UpdateOverlays();
    }

    private void OnUnloaded(object? sender, EventArgs e) => DisposeViewer();

    private void OnPanoramaCachePathChanged()
    {
        // A new panorama after the page was hidden means the viewer is needed again.
        if (_isDisposed)
        {
            _isDisposed = false;
            AttachHandlers();
        }

        _isLoaded = false;
        _hasError = false;
        IsLoading = !string.IsNullOrWhiteSpace(PanoramaCachePath);
        SendLoadIfPossible();
        UpdateOverlays();
    }

    private void SendLoadIfPossible()
    {
        if (!_isWebViewReady)
        {
            return;
        }

        var path = PanoramaCachePath;
        if (string.IsNullOrWhiteSpace(path))
        {
            SendRaw("{\"type\":\"clear\"}");
            return;
        }

        if (_isLoaded)
        {
            return;
        }

        var key = Path.GetFileName(path);
        if (string.IsNullOrEmpty(key))
        {
            return;
        }

        SendRaw($"{{\"type\":\"load\",\"key\":{JsonSerializer.Serialize(key)}}}");
        IsLoading = true;
    }

    private void OnRawMessageReceived(object? sender, HybridWebViewRawMessageReceivedEventArgs e)
    {
        var message = e.Message;
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        RunOnMainThread(() => HandleMessage(message));
    }

    private void HandleMessage(string message)
    {
        string type;
        string? errorMessage = null;

        try
        {
            using var document = JsonDocument.Parse(message);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            type = root.TryGetProperty("type", out var typeElement) ? typeElement.GetString() ?? string.Empty : string.Empty;
            if (root.TryGetProperty("message", out var messageElement) && messageElement.ValueKind == JsonValueKind.String)
            {
                errorMessage = messageElement.GetString();
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            Debug.WriteLine($"Unreadable panorama viewer message: {ex.Message}");
            return;
        }

        switch (type)
        {
            case "ready":
                _isWebViewReady = true;
                SendLoadIfPossible();
                break;

            case "loaded":
                _isLoaded = true;
                _hasError = false;
                IsLoading = false;
                break;

            case "error":
                _isLoaded = false;
                _hasError = true;
                IsLoading = false;
                Debug.WriteLine($"Panorama viewer failed to load: {errorMessage}");
                LoadFailed?.Invoke(this, EventArgs.Empty);
                break;
        }

        UpdateOverlays();
    }

    private void OnWebResourceRequested(object? sender, WebViewWebResourceRequestedEventArgs e)
    {
        var requestPath = e.Uri?.AbsolutePath ?? string.Empty;

        // Everything else (index.html, pannellum.js, pannellum.css) stays with HybridWebView.
        if (!requestPath.StartsWith(CacheRoutePrefix, StringComparison.Ordinal))
        {
            return;
        }

        e.Handled = true;

        string fileName;
        try
        {
            fileName = Uri.UnescapeDataString(requestPath[CacheRoutePrefix.Length..]);
        }
        catch (UriFormatException)
        {
            e.SetResponse(400, "Bad Request");
            return;
        }

        var cachePath = PanoramaCachePath;

        if (fileName.Length == 0 ||
            fileName.Contains('/') ||
            fileName.Contains('\\') ||
            string.IsNullOrWhiteSpace(cachePath) ||
            !string.Equals(fileName, Path.GetFileName(cachePath), StringComparison.Ordinal) ||
            !File.Exists(cachePath))
        {
            e.SetResponse(404, "Not Found");
            return;
        }

        try
        {
            var contentType = string.IsNullOrWhiteSpace(PanoramaContentType) ? "image/jpeg" : PanoramaContentType;
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Content-Type"] = contentType,
                ["Access-Control-Allow-Origin"] = "*",
                ["Cache-Control"] = "no-store",
            };

            e.SetResponse(200, "OK", headers, File.OpenRead(cachePath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"Panorama cache read failed: {ex.Message}");
            e.SetResponse(404, "Not Found");
        }
    }

    private void AttachHandlers()
    {
        if (_handlersAttached)
        {
            return;
        }

        _handlersAttached = true;
        PanoramaWebView.RawMessageReceived += OnRawMessageReceived;
        PanoramaWebView.WebResourceRequested += OnWebResourceRequested;
    }

    private void DetachHandlers()
    {
        if (!_handlersAttached)
        {
            return;
        }

        _handlersAttached = false;
        PanoramaWebView.RawMessageReceived -= OnRawMessageReceived;
        PanoramaWebView.WebResourceRequested -= OnWebResourceRequested;
    }

    private void SendRaw(string message)
    {
        try
        {
            PanoramaWebView.SendRawMessage(message);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Panorama viewer message failed: {ex.Message}");
        }
    }

    private void RunOnMainThread(Action action)
    {
        if (!Dispatcher.IsDispatchRequired)
        {
            action();
            return;
        }

        Dispatcher.Dispatch(action);
    }

    private void UpdateOverlays()
    {
        LoadingOverlay.IsVisible = IsLoading;
        HintCard.IsVisible = _isLoaded && !_hasError;
    }
}
