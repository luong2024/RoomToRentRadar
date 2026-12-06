using System.Net.Http.Json;
using RoomToRentRadar.Shared.Auth;
using RoomToRentRadar.Shared.Profile;
using RoomToRentRadar.Shared.Serialization;

namespace RoomToRentRadar.Services.Api;

public sealed class ProfileClient(HttpClient httpClient) : IProfileClient
{
    public async Task<UserProfileDto> GetProfileAsync(CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync("api/v1/auth/me", cancellationToken);
        return await ReadProfileAsync(response, cancellationToken);
    }

    public async Task<UserProfileDto> UpdateDisplayNameAsync(
        string displayName,
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.PutAsJsonAsync(
            "api/v1/auth/me",
            new UpdateProfileRequest(displayName),
            ApiJson.Options,
            cancellationToken);

        return await ReadProfileAsync(response, cancellationToken);
    }

    public async Task<UserProfileDto> UpdateProfileDetailsAsync(
        UpdateUserProfileDetailsRequest request,
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.PutAsJsonAsync(
            "api/v1/auth/me/details",
            request,
            ApiJson.Options,
            cancellationToken);

        return await ReadProfileAsync(response, cancellationToken);
    }

    private static async Task<UserProfileDto> ReadProfileAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw await CreateApiExceptionAsync(response, cancellationToken);
        }

        return await response.Content.ReadFromJsonAsync<UserProfileDto>(
            ApiJson.Options,
            cancellationToken)
            ?? throw new InvalidOperationException("The profile endpoint returned an empty response.");
    }

    private static async Task<ApiException> CreateApiExceptionAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var problem = await ApiProblemReader.ReadAsync(response, cancellationToken);
        return new ApiException(problem.StatusCode, problem.Message, problem.Code);
    }
}
