namespace RoomToRentRadar.Services.Deposits;

/// <summary>
/// Launches validated Sandbox payment URLs in the platform's system-preferred browser
/// so payment pages remain isolated from app WebView DOM/cookies across Android, Windows, iOS, and MacCatalyst.
/// </summary>
public interface IPaymentBrowserLauncher
{
    Task<bool> OpenSandboxPaymentAsync(Uri validatedSandboxUri, CancellationToken cancellationToken = default);
}

public sealed class MauiPaymentBrowserLauncher : IPaymentBrowserLauncher
{
    private readonly ISandboxPaymentUrlValidator _urlValidator;

    public MauiPaymentBrowserLauncher(ISandboxPaymentUrlValidator urlValidator)
    {
        _urlValidator = urlValidator ?? throw new ArgumentNullException(nameof(urlValidator));
    }

    public async Task<bool> OpenSandboxPaymentAsync(Uri validatedSandboxUri, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(validatedSandboxUri);
        cancellationToken.ThrowIfCancellationRequested();

        // Defense-in-depth re-validation before opening the platform browser.
        if (!_urlValidator.TryValidate(validatedSandboxUri.AbsoluteUri, out var safeUri, out _) || safeUri is null)
        {
            return false;
        }

#if ANDROID || IOS || MACCATALYST || WINDOWS
        try
        {
            var options = new BrowserLaunchOptions
            {
                LaunchMode = BrowserLaunchMode.SystemPreferred,
                TitleMode = BrowserTitleMode.Show
            };

            return await Browser.Default.OpenAsync(safeUri, options);
        }
        catch
        {
            return false;
        }
#else
        await Task.CompletedTask;
        return false;
#endif
    }
}
