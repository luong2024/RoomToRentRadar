using System.Net;
using System.Net.Http.Json;
using RoomToRentRadar.Shared.Payments;
using RoomToRentRadar.Shared.Serialization;

namespace RoomToRentRadar.Services.Api;

public sealed class BookingPaymentsApiClient(HttpClient httpClient) : IBookingPaymentsApiClient
{
    public Task<DepositCheckoutDto> CreateBookingAsync(
        Guid listingId,
        CancellationToken cancellationToken = default)
        => CreateBookingCoreAsync("api/v1/bookings", listingId, cancellationToken);

    public async Task<DepositCheckoutDto> ResumeBookingCheckoutAsync(
        Guid bookingId,
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.PostAsync(
            $"api/v1/bookings/{bookingId}/checkout",
            null,
            cancellationToken);

        if (!response.IsSuccessStatusCode)
            throw await CreateApiExceptionAsync(response, cancellationToken);

        var checkout = await response.Content.ReadFromJsonAsync<DepositCheckoutDto>(
            ApiJson.Options,
            cancellationToken);

        return checkout ?? throw new InvalidOperationException(
            "The booking checkout endpoint returned an empty response.");
    }

    public Task<DepositCheckoutDto> CreateDemoBookingAsync(
        Guid listingId,
        CancellationToken cancellationToken = default)
        => CreateBookingCoreAsync("api/v1/bookings/demo", listingId, cancellationToken);

    private async Task<DepositCheckoutDto> CreateBookingCoreAsync(
        string endpoint,
        Guid listingId,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            endpoint,
            new CreateBookingRequest(listingId),
            ApiJson.Options,
            cancellationToken);

        if (!response.IsSuccessStatusCode)
            throw await CreateApiExceptionAsync(response, cancellationToken);

        var checkout = await response.Content.ReadFromJsonAsync<DepositCheckoutDto>(
            ApiJson.Options,
            cancellationToken);

        return checkout ?? throw new InvalidOperationException(
            "The booking endpoint returned an empty response.");
    }

    public async Task<BookingDetailDto> CancelBookingAsync(
        Guid bookingId,
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.PostAsync(
            $"api/v1/bookings/{bookingId}/cancel",
            null,
            cancellationToken);

        if (!response.IsSuccessStatusCode)
            throw await CreateApiExceptionAsync(response, cancellationToken);

        return await response.Content.ReadFromJsonAsync<BookingDetailDto>(
            ApiJson.Options,
            cancellationToken) ?? throw new InvalidOperationException(
            "The booking cancellation endpoint returned an empty response.");
    }

    public async Task<BookingDetailDto> CancelDemoBookingAsync(
        Guid bookingId,
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.PostAsync(
            $"api/v1/bookings/demo/{bookingId}/cancel",
            null,
            cancellationToken);

        if (!response.IsSuccessStatusCode)
            throw await CreateApiExceptionAsync(response, cancellationToken);

        return await response.Content.ReadFromJsonAsync<BookingDetailDto>(
            ApiJson.Options,
            cancellationToken) ?? throw new InvalidOperationException(
            "The booking cancellation endpoint returned an empty response.");
    }

    public async Task<IReadOnlyList<BookingDetailDto>> GetBookingsAsync(
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync("api/v1/bookings", cancellationToken);

        if (!response.IsSuccessStatusCode)
            throw await CreateApiExceptionAsync(response, cancellationToken);

        return await response.Content.ReadFromJsonAsync<BookingDetailDto[]>(
            ApiJson.Options,
            cancellationToken) ?? throw new InvalidOperationException(
            "The bookings endpoint returned an empty response.");
    }

    public async Task<BookingDetailDto?> GetBookingAsync(
        Guid bookingId,
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync($"api/v1/bookings/{bookingId}", cancellationToken);

        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;

        if (!response.IsSuccessStatusCode)
            throw await CreateApiExceptionAsync(response, cancellationToken);

        return await response.Content.ReadFromJsonAsync<BookingDetailDto>(
            ApiJson.Options,
            cancellationToken) ?? throw new InvalidOperationException(
            "The booking detail endpoint returned an empty response.");
    }

    private static async Task<ApiException> CreateApiExceptionAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var problem = await ApiProblemReader.ReadAsync(response, cancellationToken);
        return new ApiException(problem.StatusCode, problem.Message, problem.Code, problem.AttemptsRemaining);
    }
}
