using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace RoomToRentRadar.Services.Api;

public sealed partial class ApiAuthService
{
    internal async Task<GoogleChallengeDto?> StartGoogleAsync(bool linking)
    {
        LastErrorMessage = null;
        if (!CanUseGoogleTransport())
        {
            LastErrorMessage = "Đăng nhập Google cần địa chỉ API HTTPS.";
            return null;
        }

        return await SendGoogleAsync("challenge", null, linking, async response =>
            await response.Content.ReadFromJsonAsync(AuthJsonContext.Default.GoogleChallengeDto));
    }

    internal async Task<bool> CompleteGoogleAsync(string idToken, bool linking)
    {
        if (!CanUseGoogleTransport())
            return false;

        var body = JsonContent.Create(new GoogleTokenBody(idToken), AuthJsonContext.Default.GoogleTokenBody);
        var result = await SendGoogleAsync("complete", body, linking, async response =>
        {
            if (linking)
                return response.StatusCode == HttpStatusCode.NoContent ? CurrentUser : null;

            var dto = await response.Content.ReadFromJsonAsync(AuthJsonContext.Default.AuthTokenDto);
            if (!AuthTokenStore.IsUsable(dto) || dto?.User is null)
                return null;

            await _tokens.SaveAsync(dto);
            return dto.User.ToAccount();
        });
        if (result is null && LastErrorMessage is null)
            LastErrorMessage = UnexpectedError;
        return result is not null;
    }

    private async Task<T?> SendGoogleAsync<T>(string action, HttpContent? body, bool linking,
        Func<HttpResponseMessage, Task<T?>> onSuccess) where T : class
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"api/auth/google/{action}") { Content = body };
            request.Options.Set(AuthTokenHandler.SkipSession, true);
            if (linking)
            {
                await _tokens.LoadAsync();
                if (_tokens.CurrentSession is not { } session)
                {
                    LastErrorMessage = "Hãy đăng nhập lại trước khi liên kết Google.";
                    return null;
                }
                request.Headers.Authorization = new("Bearer", session.AccessToken);
            }

            using var response = await _http.SendAsync(request);
            if (response.IsSuccessStatusCode)
                return await onSuccess(response);

            LastErrorMessage = await ReadErrorMessageAsync(response) ??
                "Máy chủ hiện chưa hỗ trợ đăng nhập Google.";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            LastErrorMessage = ConnectionError;
        }
        catch (JsonException)
        {
            LastErrorMessage = UnexpectedError;
        }

        return null;
    }

    private bool CanUseGoogleTransport()
    {
        if (_http.BaseAddress?.Scheme == Uri.UriSchemeHttps)
            return true;
#if DEBUG && ANDROID
        return _http.BaseAddress?.Host == "10.0.2.2" && DeviceInfo.Current.DeviceType == DeviceType.Virtual;
#else
        return false;
#endif
    }
}

internal sealed record GoogleChallengeDto(string ClientId, string Nonce);
internal sealed record GoogleTokenBody(string IdToken);
