using System.Globalization;
using System.Net;
using System.Text.Json.Serialization;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Models.Viewings;

namespace RoomToRentRadar.Services.Viewings;

public sealed class ViewingAppointmentService : IViewingAppointmentService
{
    private readonly IApiClient _apiClient;
    private readonly IErrorHandler? _errorHandler;

    public ViewingAppointmentService(IApiClient apiClient, IErrorHandler? errorHandler = null)
    {
        _apiClient = apiClient ?? throw new ArgumentNullException(nameof(apiClient));
        _errorHandler = errorHandler;
    }

    public async Task<ViewingActionResult> RequestViewingAsync(
        string roomId,
        DateTimeOffset scheduledStartUtc,
        string? note,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return ViewingActionResult.Failure("Room information is missing.", isValidationError: true);
        }

        if (scheduledStartUtc.ToUniversalTime() <= DateTimeOffset.UtcNow)
        {
            return ViewingActionResult.Failure(
                "Viewing date and time must be in the future.",
                isValidationError: true);
        }

        var normalizedNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        var endpoint = $"api/v1/rooms/{Uri.EscapeDataString(roomId.Trim())}/viewings";
        var payload = new RequestViewingApiRequest(scheduledStartUtc.ToUniversalTime(), normalizedNote);

        return await ExecuteActionAsync(
            () => _apiClient.PostAsync<RequestViewingApiRequest, ViewingAppointmentApiResponse>(endpoint, payload, cancellationToken),
            conflictMessage: "This time slot is already booked or you already have an overlapping request for this room.",
            badRequestMessage: "Viewing date and time must be in the future (within 30 days) and valid for this room.",
            cancellationToken: cancellationToken);
    }

    public Task<ViewingListResult> GetTenantViewingsAsync(
        ViewingAppointmentStatus? status = null,
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default) =>
        GetListAsync("api/v1/tenant/viewings", status, roomId: null, page, pageSize, cancellationToken);

    public Task<ViewingListResult> GetTenantViewingsAsync(
        ViewingAppointmentStatus? status,
        string? roomId,
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default) =>
        GetListAsync("api/v1/tenant/viewings", status, roomId, page, pageSize, cancellationToken);

    public Task<ViewingListResult> GetLandlordViewingsAsync(
        ViewingAppointmentStatus? status = null,
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default) =>
        GetListAsync("api/v1/landlord/viewings", status, roomId: null, page, pageSize, cancellationToken);

    public Task<ViewingListResult> GetLandlordViewingsAsync(
        ViewingAppointmentStatus? status,
        string? roomId,
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default) =>
        GetListAsync("api/v1/landlord/viewings", status, roomId, page, pageSize, cancellationToken);

    public async Task<LandlordViewingSummary?> GetLandlordSummaryAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var response = await _apiClient.GetAsync<LandlordViewingSummaryApiResponse>(
                "api/v1/landlord/viewings/summary",
                cancellationToken);

            return response is null
                ? null
                : new LandlordViewingSummary(
                    response.PendingCount,
                    response.ConfirmedTodayCount,
                    response.UpcomingCount);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _errorHandler?.HandleError(ex);
            return null;
        }
    }

    public async Task<IReadOnlyList<ViewingSlotItem>> GetRoomSlotsAsync(
        string roomId,
        DateOnly date,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return Array.Empty<ViewingSlotItem>();
        }

        try
        {
            var endpoint = $"api/v1/rooms/{Uri.EscapeDataString(roomId.Trim())}/viewings/slots?date={date:yyyy-MM-dd}";
            var response = await _apiClient.GetAsync<List<ViewingSlotApiResponse>>(endpoint, cancellationToken);
            if (response is null)
            {
                return Array.Empty<ViewingSlotItem>();
            }

            return response
                .Select(s => new ViewingSlotItem(s.StartUtc, s.EndUtc, s.IsAvailable))
                .ToList();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _errorHandler?.HandleError(ex);
            return Array.Empty<ViewingSlotItem>();
        }
    }

    public Task<ViewingActionResult> ConfirmViewingAsync(
        string appointmentId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(appointmentId))
        {
            return Task.FromResult(ViewingActionResult.Failure("Appointment ID is missing.", isValidationError: true));
        }

        var endpoint = $"api/v1/landlord/viewings/{Uri.EscapeDataString(appointmentId.Trim())}/confirm";
        return ExecuteActionAsync(
            () => _apiClient.PostAsync<object, ViewingAppointmentApiResponse>(endpoint, new { }, cancellationToken),
            conflictMessage: "Cannot confirm: this slot overlaps an existing confirmed viewing or the appointment status has already changed. Please refresh the list.",
            badRequestMessage: "This viewing request can no longer be confirmed.",
            cancellationToken: cancellationToken);
    }

    public Task<ViewingActionResult> DeclineViewingAsync(
        string appointmentId,
        string? reason,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(appointmentId))
        {
            return Task.FromResult(ViewingActionResult.Failure("Appointment ID is missing.", isValidationError: true));
        }

        var normalizedReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        var endpoint = $"api/v1/landlord/viewings/{Uri.EscapeDataString(appointmentId.Trim())}/decline";
        return ExecuteActionAsync(
            () => _apiClient.PostAsync<DeclineViewingApiRequest, ViewingAppointmentApiResponse>(
                endpoint,
                new DeclineViewingApiRequest(normalizedReason),
                cancellationToken),
            conflictMessage: "This viewing request has already been processed.",
            badRequestMessage: "Unable to decline this viewing request.",
            cancellationToken: cancellationToken);
    }

    public Task<ViewingActionResult> CancelViewingAsync(
        string appointmentId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(appointmentId))
        {
            return Task.FromResult(ViewingActionResult.Failure("Appointment ID is missing.", isValidationError: true));
        }

        var endpoint = $"api/v1/tenant/viewings/{Uri.EscapeDataString(appointmentId.Trim())}/cancel";
        return ExecuteActionAsync(
            () => _apiClient.PostAsync<object, ViewingAppointmentApiResponse>(endpoint, new { }, cancellationToken),
            conflictMessage: "This viewing appointment can no longer be cancelled.",
            badRequestMessage: "Viewing appointments cannot be cancelled at or after the scheduled time.",
            cancellationToken: cancellationToken);
    }

    public Task<ViewingActionResult> CancelViewingByLandlordAsync(
        string appointmentId,
        string reason,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(appointmentId))
        {
            return Task.FromResult(ViewingActionResult.Failure("Appointment ID is missing.", isValidationError: true));
        }

        var normalizedReason = reason?.Trim() ?? string.Empty;
        if (normalizedReason.Length < 5)
        {
            return Task.FromResult(ViewingActionResult.Failure(
                "Please provide a cancellation reason of at least 5 characters.",
                isValidationError: true));
        }

        var endpoint = $"api/v1/landlord/viewings/{Uri.EscapeDataString(appointmentId.Trim())}/cancel";
        return ExecuteActionAsync(
            () => _apiClient.PostAsync<CancelViewingByLandlordApiRequest, ViewingAppointmentApiResponse>(
                endpoint,
                new CancelViewingByLandlordApiRequest(normalizedReason),
                cancellationToken),
            conflictMessage: "This viewing appointment can no longer be cancelled.",
            badRequestMessage: "Please provide a valid cancellation reason (5-500 characters) before the scheduled time.",
            cancellationToken: cancellationToken);
    }

    private async Task<ViewingListResult> GetListAsync(
        string basePath,
        ViewingAppointmentStatus? status,
        string? roomId,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var queryParts = new List<string>
        {
            $"page={Math.Max(1, page).ToString(CultureInfo.InvariantCulture)}",
            $"pageSize={Math.Clamp(pageSize, 1, 50).ToString(CultureInfo.InvariantCulture)}"
        };
        if (status.HasValue)
        {
            queryParts.Add($"status={((int)status.Value).ToString(CultureInfo.InvariantCulture)}");
        }
        if (!string.IsNullOrWhiteSpace(roomId))
        {
            queryParts.Add($"roomId={Uri.EscapeDataString(roomId.Trim())}");
        }

        var endpoint = $"{basePath}?{string.Join("&", queryParts)}";

        try
        {
            var response = await _apiClient.GetAsync<PagedViewingAppointmentsApiResponse>(endpoint, cancellationToken);
            if (response is null)
            {
                return ViewingListResult.Failure("Unable to load viewing appointments.");
            }

            var items = (response.Items ?? [])
                .Select(MapItem)
                .ToList();

            return ViewingListResult.Success(new PagedViewingAppointmentsResult(
                Items: items,
                Page: response.Page,
                PageSize: response.PageSize,
                TotalCount: response.TotalCount));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.Unauthorized)
        {
            _errorHandler?.HandleError(ex);
            return ViewingListResult.Failure("Please sign in to view your appointments.", isUnauthorized: true);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.Forbidden)
        {
            _errorHandler?.HandleError(ex);
            return ViewingListResult.Failure("Your account role cannot access this viewing list.", isForbidden: true);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.TooManyRequests)
        {
            _errorHandler?.HandleError(ex);
            return ViewingListResult.Failure("Too many requests. Please wait a moment and try again.");
        }
        catch (Exception ex)
        {
            _errorHandler?.HandleError(ex);
            return ViewingListResult.Failure("Unable to load viewing appointments right now. Please try again.");
        }
    }

    private async Task<ViewingActionResult> ExecuteActionAsync(
        Func<Task<ViewingAppointmentApiResponse?>> apiCall,
        string conflictMessage,
        string badRequestMessage,
        CancellationToken cancellationToken)
    {
        try
        {
            var response = await apiCall();
            if (response is null || string.IsNullOrWhiteSpace(response.Id))
            {
                return ViewingActionResult.Failure("Unable to confirm the server response. Please refresh and try again.");
            }

            return ViewingActionResult.Success(MapItem(response));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (HttpRequestException ex) when (ex.StatusCode is { } status)
        {
            _errorHandler?.HandleError(ex);
            return status switch
            {
                HttpStatusCode.BadRequest => ViewingActionResult.Failure(badRequestMessage, isValidationError: true),
                HttpStatusCode.Unauthorized => ViewingActionResult.Failure("Please sign in again to continue.", isUnauthorized: true),
                HttpStatusCode.Forbidden => ViewingActionResult.Failure("You do not have permission for this action.", isForbidden: true),
                HttpStatusCode.NotFound => ViewingActionResult.Failure("The room or viewing appointment could not be found."),
                HttpStatusCode.Conflict => ViewingActionResult.Failure(conflictMessage, isConflict: true),
                HttpStatusCode.TooManyRequests => ViewingActionResult.Failure("Too many viewing requests. Please wait a moment and try again."),
                _ => ViewingActionResult.Failure($"Request failed ({(int)status}). Please try again.")
            };
        }
        catch (Exception ex)
        {
            _errorHandler?.HandleError(ex);
            return ViewingActionResult.Failure("Network or server error. Please try again.");
        }
    }

    private static ViewingAppointmentItem MapItem(ViewingAppointmentApiResponse dto) =>
        new(
            Id: dto.Id,
            RoomId: dto.RoomId,
            RoomTitle: dto.RoomTitle,
            TenantId: dto.TenantId,
            LandlordId: dto.LandlordId,
            ScheduledStartUtc: dto.ScheduledStartUtc,
            ScheduledEndUtc: dto.ScheduledEndUtc,
            Note: dto.Note,
            Status: Enum.IsDefined(typeof(ViewingAppointmentStatus), dto.Status)
                ? (ViewingAppointmentStatus)dto.Status
                : ViewingAppointmentStatus.Pending,
            DeclineReason: dto.DeclineReason,
            CreatedAtUtc: dto.CreatedAtUtc,
            UpdatedAtUtc: dto.UpdatedAtUtc,
            CancelledByRole: dto.CancelledByRole,
            CancellationReason: dto.CancellationReason,
            ConfirmedAtUtc: dto.ConfirmedAtUtc,
            DeclinedAtUtc: dto.DeclinedAtUtc,
            CancelledAtUtc: dto.CancelledAtUtc,
            RoomAddress: dto.RoomAddress,
            RoomThumbnailUrl: dto.RoomThumbnailUrl,
            RoomPrice: dto.RoomPrice,
            TenantDisplayName: dto.TenantDisplayName,
            TenantAvatarUrl: dto.TenantAvatarUrl,
            TenantPhone: dto.TenantPhone,
            LandlordDisplayName: dto.LandlordDisplayName,
            LandlordAvatarUrl: dto.LandlordAvatarUrl,
            LandlordPhone: dto.LandlordPhone);

    private sealed record RequestViewingApiRequest(
        [property: JsonPropertyName("scheduledStartUtc")] DateTimeOffset ScheduledStartUtc,
        [property: JsonPropertyName("note")] string? Note);

    private sealed record DeclineViewingApiRequest(
        [property: JsonPropertyName("reason")] string? Reason);

    private sealed record CancelViewingByLandlordApiRequest(
        [property: JsonPropertyName("reason")] string Reason);

    private sealed record ViewingSlotApiResponse(
        [property: JsonPropertyName("startUtc")] DateTimeOffset StartUtc,
        [property: JsonPropertyName("endUtc")] DateTimeOffset EndUtc,
        [property: JsonPropertyName("isAvailable")] bool IsAvailable);

    private sealed record LandlordViewingSummaryApiResponse(
        [property: JsonPropertyName("pendingCount")] int PendingCount,
        [property: JsonPropertyName("confirmedTodayCount")] int ConfirmedTodayCount,
        [property: JsonPropertyName("upcomingCount")] int UpcomingCount);

    private sealed record ViewingAppointmentApiResponse(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("roomId")] string RoomId,
        [property: JsonPropertyName("roomTitle")] string RoomTitle,
        [property: JsonPropertyName("tenantId")] Guid TenantId,
        [property: JsonPropertyName("landlordId")] Guid LandlordId,
        [property: JsonPropertyName("scheduledStartUtc")] DateTimeOffset ScheduledStartUtc,
        [property: JsonPropertyName("scheduledEndUtc")] DateTimeOffset ScheduledEndUtc,
        [property: JsonPropertyName("note")] string? Note,
        [property: JsonPropertyName("status")] int Status,
        [property: JsonPropertyName("declineReason")] string? DeclineReason,
        [property: JsonPropertyName("createdAtUtc")] DateTimeOffset CreatedAtUtc,
        [property: JsonPropertyName("updatedAtUtc")] DateTimeOffset UpdatedAtUtc,
        [property: JsonPropertyName("cancelledByRole")] string? CancelledByRole = null,
        [property: JsonPropertyName("cancellationReason")] string? CancellationReason = null,
        [property: JsonPropertyName("confirmedAtUtc")] DateTimeOffset? ConfirmedAtUtc = null,
        [property: JsonPropertyName("declinedAtUtc")] DateTimeOffset? DeclinedAtUtc = null,
        [property: JsonPropertyName("cancelledAtUtc")] DateTimeOffset? CancelledAtUtc = null,
        [property: JsonPropertyName("roomAddress")] string? RoomAddress = null,
        [property: JsonPropertyName("roomThumbnailUrl")] string? RoomThumbnailUrl = null,
        [property: JsonPropertyName("roomPrice")] decimal? RoomPrice = null,
        [property: JsonPropertyName("tenantDisplayName")] string? TenantDisplayName = null,
        [property: JsonPropertyName("tenantAvatarUrl")] string? TenantAvatarUrl = null,
        [property: JsonPropertyName("tenantPhone")] string? TenantPhone = null,
        [property: JsonPropertyName("landlordDisplayName")] string? LandlordDisplayName = null,
        [property: JsonPropertyName("landlordAvatarUrl")] string? LandlordAvatarUrl = null,
        [property: JsonPropertyName("landlordPhone")] string? LandlordPhone = null);

    private sealed record PagedViewingAppointmentsApiResponse(
        [property: JsonPropertyName("items")] IReadOnlyList<ViewingAppointmentApiResponse>? Items,
        [property: JsonPropertyName("page")] int Page,
        [property: JsonPropertyName("pageSize")] int PageSize,
        [property: JsonPropertyName("totalCount")] int TotalCount);
}
