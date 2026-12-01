using System.Net.Http.Json;
using RoomToRentRadar.Shared.Serialization;

namespace RoomToRentRadar.Services.Api;

internal abstract class ModerationClientBase(HttpClient httpClient)
{
    protected async Task SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using var response = await httpClient.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw await CreateApiExceptionAsync(response, cancellationToken);
        }
    }

    protected async Task<T> SendAsync<T>(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using var response = await httpClient.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw await CreateApiExceptionAsync(response, cancellationToken);
        }

        return await response.Content.ReadFromJsonAsync<T>(ApiJson.Options, cancellationToken)
            ?? throw new InvalidOperationException("The moderation endpoint returned an empty response.");
    }

    private static async Task<ApiException> CreateApiExceptionAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var problem = await ApiProblemReader.ReadAsync(response, cancellationToken);
        return new ApiException(problem.StatusCode, problem.Message, problem.Code);
    }
}
