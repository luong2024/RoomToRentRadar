using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.Controls;

namespace RoomToRentRadar.Pages;

public partial class Viewer360Page : ContentPage, IQueryAttributable
{
    private readonly ILogger<Viewer360Page> _logger;
    private int _loadVersion;

    public Viewer360Page(ILogger<Viewer360Page> logger)
    {
        InitializeComponent();
        _logger = logger;
    }

    public async void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        var imageUrl = query.TryGetValue("imageUrl", out var imgObj) && imgObj is string s
            ? s
            : string.Empty;

        if (query.TryGetValue("caption", out var capObj) && capObj is string cap && !string.IsNullOrWhiteSpace(cap))
        {
            CaptionLabel.Text = $"{cap} • Kéo để xoay 360°";
        }

        var loadVersion = ++_loadVersion;
        PanoramaWebView.Source = null;
        try
        {
            var source = await CreatePanoramaSourceAsync(imageUrl);
            if (loadVersion == _loadVersion)
                PanoramaWebView.Source = source;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not load the full-screen panorama.");
            if (loadVersion == _loadVersion)
                CaptionLabel.Text = "Không thể mở ảnh 360°. Quay lại và thử lại.";
        }
    }

    internal static async Task<HtmlWebViewSource> CreatePanoramaSourceAsync(string imageUrl)
    {
        using var stream = await FileSystem.OpenAppPackageFileAsync("viewer360.html");
        using var reader = new StreamReader(stream);
        var template = await reader.ReadToEndAsync();

        var isRemote = Uri.TryCreate(imageUrl, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
        return new HtmlWebViewSource
        {
            BaseUrl = isRemote ? uri!.GetLeftPart(UriPartial.Authority) + "/" : null,
            Html = template.Replace("/* image URL */ null", JsonSerializer.Serialize(imageUrl))
        };
    }
}
