using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Maui.Controls;

namespace RoomToRentRadar.Pages;

public partial class Viewer360Page : ContentPage, IQueryAttributable
{
    public Viewer360Page()
    {
        InitializeComponent();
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

        PanoramaWebView.Source = await CreatePanoramaSourceAsync(imageUrl);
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
