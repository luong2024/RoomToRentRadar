using System.Globalization;
using System.Text.Json;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Requests.Landlord;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Contracts.Requests.Rooms;
using RoomToRentRadar.Ports.Contracts.Responses.Assistant;
using RoomToRentRadar.Ports.Inbound.UseCases.Admin;
using RoomToRentRadar.Ports.Inbound.UseCases.Landlord;
using RoomToRentRadar.Ports.Inbound.UseCases.Reports;
using RoomToRentRadar.Ports.Inbound.UseCases.Rooms;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadar.Application.Assistant;

public sealed class AiToolExecutor : IAiToolExecutor
{
    private readonly IAiToolRegistry _registry;
    private readonly ISearchRoomsUseCase _searchRooms;
    private readonly IGetRoomDetailUseCase _getRoomDetail;
    private readonly ICompareRoomsUseCase _compareRooms;
    private readonly IListMyListingsUseCase _listMyListings;
    private readonly IGetMyListingUseCase _getMyListing;
    private readonly IMarkListingAvailableUseCase _markAvailable;
    private readonly IMarkListingRentedUseCase _markRented;
    private readonly IUnpublishListingUseCase _unpublishListing;
    private readonly IRepublishListingUseCase _republishListing;
    private readonly IGetAdminDashboardSummaryUseCase _getAdminDashboard;
    private readonly IListPendingLandlordsUseCase _listPendingLandlords;
    private readonly IListReportsUseCase _listReports;
    private readonly IClock _clock;

    public AiToolExecutor(
        IAiToolRegistry registry,
        ISearchRoomsUseCase searchRooms,
        IGetRoomDetailUseCase getRoomDetail,
        ICompareRoomsUseCase compareRooms,
        IListMyListingsUseCase listMyListings,
        IGetMyListingUseCase getMyListing,
        IMarkListingAvailableUseCase markAvailable,
        IMarkListingRentedUseCase markRented,
        IUnpublishListingUseCase unpublishListing,
        IRepublishListingUseCase republishListing,
        IGetAdminDashboardSummaryUseCase getAdminDashboard,
        IListPendingLandlordsUseCase listPendingLandlords,
        IListReportsUseCase listReports,
        IClock clock)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(searchRooms);
        ArgumentNullException.ThrowIfNull(getRoomDetail);
        ArgumentNullException.ThrowIfNull(compareRooms);
        ArgumentNullException.ThrowIfNull(listMyListings);
        ArgumentNullException.ThrowIfNull(getMyListing);
        ArgumentNullException.ThrowIfNull(markAvailable);
        ArgumentNullException.ThrowIfNull(markRented);
        ArgumentNullException.ThrowIfNull(unpublishListing);
        ArgumentNullException.ThrowIfNull(republishListing);
        ArgumentNullException.ThrowIfNull(getAdminDashboard);
        ArgumentNullException.ThrowIfNull(listPendingLandlords);
        ArgumentNullException.ThrowIfNull(listReports);
        ArgumentNullException.ThrowIfNull(clock);

        _registry = registry;
        _searchRooms = searchRooms;
        _getRoomDetail = getRoomDetail;
        _compareRooms = compareRooms;
        _listMyListings = listMyListings;
        _getMyListing = getMyListing;
        _markAvailable = markAvailable;
        _markRented = markRented;
        _unpublishListing = unpublishListing;
        _republishListing = republishListing;
        _getAdminDashboard = getAdminDashboard;
        _listPendingLandlords = listPendingLandlords;
        _listReports = listReports;
        _clock = clock;
    }

    public async Task<AiToolExecutionResult> ExecuteAsync(
        AiExecutionContext context,
        AiToolCallRequest toolCall,
        string? conversationId,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(toolCall);

        var descriptor = _registry.EnsureToolAllowed(context, toolCall.ToolName);
        using var doc = ParseArguments(toolCall.ArgumentsJson);
        var root = doc.RootElement;

        return descriptor.Name switch
        {
            AiToolNames.SearchRooms => await ExecuteSearchRoomsAsync(root, ct),
            AiToolNames.GetRoomDetail => await ExecuteGetRoomDetailAsync(context, root, ct),
            AiToolNames.CompareRooms => await ExecuteCompareRoomsAsync(root, ct),
            AiToolNames.PrefillSearchFilters => ExecutePrefillSearchFilters(root),
            AiToolNames.NavigateStudentScreen => ExecuteNavigateStudentScreen(context, root),
            AiToolNames.ListMyListings => await ExecuteListMyListingsAsync(context, root, ct),
            AiToolNames.GetMyListing => await ExecuteGetMyListingAsync(context, root, ct),
            AiToolNames.NavigateMyListings => ExecuteNavigateMyListings(),
            AiToolNames.DraftListingInfo => ExecuteDraftListingInfo(root),
            AiToolNames.DraftHouseRules => ExecuteDraftHouseRules(root),
            AiToolNames.ChangeListingStatus => await ProposeChangeListingStatusAsync(context, root, conversationId, ct),
            AiToolNames.GetAdminDashboardSummary => await ExecuteAdminDashboardSummaryAsync(ct),
            AiToolNames.ListPendingLandlords => await ExecuteListPendingLandlordsAsync(root, ct),
            AiToolNames.ListOpenReports => await ExecuteListOpenReportsAsync(root, ct),
            AiToolNames.NavigateAdminScreen => ExecuteNavigateAdminScreen(root),
            _ => throw new AiToolForbiddenException($"Tool '{toolCall.ToolName}' is not supported.")
        };
    }

    public async Task<AiConfirmedWriteResult> ExecuteConfirmedWriteAsync(
        AiExecutionContext context,
        AssistantPendingAction action,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(action);

        _registry.EnsureToolAllowed(context, action.ToolName);

        if (!string.Equals(action.ToolName, AiToolNames.ChangeListingStatus, StringComparison.OrdinalIgnoreCase))
        {
            throw new AiToolForbiddenException($"Unsupported confirmed write tool '{action.ToolName}'.");
        }

        if (string.IsNullOrWhiteSpace(context.UserId))
        {
            throw new AiToolForbiddenException("Authenticated user is required to confirm write actions.");
        }

        using var doc = ParseArguments(action.ArgumentsJson);
        var root = doc.RootElement;
        var roomId = GetRequiredString(root, "roomId");
        var targetStatus = GetRequiredString(root, "targetStatus");
        var fromStatus = GetOptionalString(root, "fromStatus");
        var ifMatch = string.IsNullOrWhiteSpace(action.TargetConcurrencyToken)
            ? null
            : action.TargetConcurrencyToken.StartsWith('"')
                ? action.TargetConcurrencyToken
                : $"\"{action.TargetConcurrencyToken}\"";

        var command = new TransitionMyListingCommand(context.UserId, roomId, ifMatch);

        var updated = targetStatus.ToLowerInvariant() switch
        {
            "available" when string.Equals(fromStatus, nameof(ListingStatus.Unpublished), StringComparison.OrdinalIgnoreCase) =>
                await _republishListing.ExecuteAsync(command, ct),
            "available" => await _markAvailable.ExecuteAsync(command, ct),
            "rented" => await _markRented.ExecuteAsync(command, ct),
            "unpublished" => await _unpublishListing.ExecuteAsync(command, ct),
            _ => throw new DomainValidationException($"Unsupported target status '{targetStatus}'.")
        };

        var isEn = context.NormalizedLocale == "en";
        var reply = isEn
            ? $"Listing \"{updated.Listing.Title}\" has been updated to {updated.Status}."
            : $"Tin đăng \"{updated.Listing.Title}\" đã được cập nhật sang trạng thái {updated.Status}.";

        var clientAction = new AssistantClientActionDto(
            AiClientActionTypes.Navigate,
            new Dictionary<string, object?> { ["route"] = "my-listings" });

        return new AiConfirmedWriteResult(reply, [clientAction]);
    }

    private async Task<AiToolExecutionResult> ExecuteSearchRoomsAsync(JsonElement root, CancellationToken ct)
    {
        var roomTypes = GetEnumArray<RoomType>(root, "roomTypes");
        var request = new RoomSearchRequest(
            CampusId: GetOptionalString(root, "campusId"),
            MinRentVnd: GetOptionalLong(root, "minRentVnd"),
            MaxRentVnd: GetOptionalLong(root, "maxRentVnd"),
            MinAreaM2: GetOptionalDouble(root, "minAreaM2"),
            MaxAreaM2: GetOptionalDouble(root, "maxAreaM2"),
            RoomTypes: roomTypes.Length == 0 ? null : roomTypes,
            MaxDistanceKm: GetOptionalDouble(root, "maxDistanceKm"),
            Sort: GetOptionalString(root, "sort"),
            PageNumber: 1,
            PageSize: AiToolOutputSanitizer.MaxItemsPerToolResult);

        var page = await _searchRooms.ExecuteAsync(request, ct);
        var compact = new
        {
            totalCount = page.TotalCount,
            items = page.Items.Take(AiToolOutputSanitizer.MaxItemsPerToolResult).Select(r => new
            {
                id = r.Id,
                title = r.Title,
                monthlyRentVnd = r.MonthlyRentVnd,
                areaM2 = r.AreaM2,
                roomType = r.RoomType.ToString(),
                distanceKm = Math.Round(r.DistanceKm, 2),
                isVerified = r.IsVerified,
                averageRating = r.AverageRating,
                reviewCount = r.ReviewCount
            })
        };

        return new AiToolExecutionResult(
            AiToolOutputSanitizer.WrapUntrustedResult(AiToolNames.SearchRooms, compact));
    }

    private async Task<AiToolExecutionResult> ExecuteGetRoomDetailAsync(
        AiExecutionContext context,
        JsonElement root,
        CancellationToken ct)
    {
        var roomId = GetRequiredString(root, "roomId");
        var campusId = GetOptionalString(root, "campusId");
        var detail = await _getRoomDetail.ExecuteAsync(roomId, campusId, ct);

        var compact = new
        {
            id = detail.Id,
            title = detail.Title,
            description = detail.Description,
            roomType = detail.RoomType.ToString(),
            status = detail.Status.ToString(),
            monthlyRentVnd = detail.MonthlyRentVnd,
            depositVnd = detail.DepositVnd,
            areaM2 = detail.AreaM2,
            distanceKm = Math.Round(detail.DistanceKm, 2),
            furnishing = detail.Furnishing.ToString(),
            amenities = detail.Amenities.Select(a => a.ToString()).ToArray(),
            landlordName = detail.Landlord.DisplayName,
            landlordPhone = context.IsAuthenticated ? detail.Landlord.PhoneNumber : null
        };

        return new AiToolExecutionResult(
            AiToolOutputSanitizer.WrapUntrustedResult(AiToolNames.GetRoomDetail, compact));
    }

    private async Task<AiToolExecutionResult> ExecuteCompareRoomsAsync(JsonElement root, CancellationToken ct)
    {
        var roomIds = GetStringArray(root, "roomIds");
        if (roomIds.Length is < 2 or > 3)
        {
            throw new DomainValidationException("compare_rooms requires 2 to 3 roomIds.");
        }

        var comparison = await _compareRooms.ExecuteAsync(roomIds, GetOptionalString(root, "campusId"), ct);
        return new AiToolExecutionResult(
            AiToolOutputSanitizer.WrapUntrustedResult(AiToolNames.CompareRooms, comparison));
    }

    private static AiToolExecutionResult ExecutePrefillSearchFilters(JsonElement root)
    {
        var payload = new Dictionary<string, object?>();
        CopyOptionalString(root, payload, "campusId");
        CopyOptionalLong(root, payload, "minRentVnd");
        CopyOptionalLong(root, payload, "maxRentVnd");
        CopyOptionalDouble(root, payload, "minAreaM2");
        CopyOptionalDouble(root, payload, "maxAreaM2");
        CopyOptionalDouble(root, payload, "maxDistanceKm");
        CopyOptionalString(root, payload, "sort");
        var rawTargetScreen = GetOptionalString(root, "targetScreen")?.ToLowerInvariant();
        payload["targetScreen"] = rawTargetScreen is "explore" or "map" or "filters"
            ? rawTargetScreen
            : "explore";

        var roomTypes = GetStringArray(root, "roomTypes");
        if (roomTypes.Length > 0)
        {
            payload["roomTypes"] = roomTypes;
        }

        var action = new AssistantClientActionDto(AiClientActionTypes.PrefillSearchFilters, payload);
        return new AiToolExecutionResult(
            AiToolOutputSanitizer.WrapUntrustedResult(AiToolNames.PrefillSearchFilters, new { queued = true, payload }),
            ClientAction: action);
    }

    private static AiToolExecutionResult ExecuteNavigateStudentScreen(AiExecutionContext context, JsonElement root)
    {
        var screen = GetRequiredString(root, "screen").ToLowerInvariant();
        if (screen == "saved" && !context.IsAuthenticated)
        {
            var signInAction = new AssistantClientActionDto(
                AiClientActionTypes.RequireSignIn,
                new Dictionary<string, object?> { ["returnRoute"] = "saved" });
            return new AiToolExecutionResult(
                AiToolOutputSanitizer.WrapUntrustedResult(AiToolNames.NavigateStudentScreen, new { requiresSignIn = true, target = "saved" }),
                ClientAction: signInAction);
        }

        var payload = new Dictionary<string, object?>();
        switch (screen)
        {
            case "map":
                payload["route"] = "map";
                break;
            case "saved":
                payload["route"] = "saved";
                break;
            case "room_detail":
                payload["route"] = "room/detail";
                payload["roomId"] = GetRequiredString(root, "roomId");
                break;
            case "compare":
                payload["route"] = "compare";
                var roomIds = GetStringArray(root, "roomIds");
                if (roomIds.Length > 0)
                {
                    payload["roomIds"] = roomIds;
                }
                break;
            default:
                throw new DomainValidationException($"Unsupported student navigation screen '{screen}'.");
        }

        var action = new AssistantClientActionDto(AiClientActionTypes.Navigate, payload);
        return new AiToolExecutionResult(
            AiToolOutputSanitizer.WrapUntrustedResult(AiToolNames.NavigateStudentScreen, new { queued = true, payload }),
            ClientAction: action);
    }

    private async Task<AiToolExecutionResult> ExecuteListMyListingsAsync(
        AiExecutionContext context,
        JsonElement root,
        CancellationToken ct)
    {
        var landlordId = RequireAuthenticatedUserId(context);
        ListingStatus? status = null;
        var rawStatus = GetOptionalString(root, "status");
        if (!string.IsNullOrWhiteSpace(rawStatus) &&
            Enum.TryParse<ListingStatus>(rawStatus, true, out var parsed) &&
            Enum.IsDefined(parsed))
        {
            status = parsed;
        }

        var result = await _listMyListings.ExecuteAsync(
            new ListMyListingsRequest(landlordId, status, PageNumber: 1, PageSize: AiToolOutputSanitizer.MaxItemsPerToolResult),
            ct);

        var compact = new
        {
            totalCount = result.TotalCount,
            countsByStatus = result.CountsByStatus,
            items = result.Items.Take(AiToolOutputSanitizer.MaxItemsPerToolResult).Select(i => new
            {
                id = i.Id,
                title = i.Title,
                status = i.Status.ToString(),
                monthlyRentVnd = i.MonthlyRentVnd,
                statusReason = i.StatusReason
            })
        };

        return new AiToolExecutionResult(
            AiToolOutputSanitizer.WrapUntrustedResult(AiToolNames.ListMyListings, compact));
    }

    private async Task<AiToolExecutionResult> ExecuteGetMyListingAsync(
        AiExecutionContext context,
        JsonElement root,
        CancellationToken ct)
    {
        var landlordId = RequireAuthenticatedUserId(context);
        var roomId = GetRequiredString(root, "roomId");
        var detail = await _getMyListing.ExecuteAsync(landlordId, roomId, ct);

        var compact = new
        {
            id = detail.Id,
            title = detail.Listing.Title,
            status = detail.Status.ToString(),
            statusReason = detail.StatusReason,
            monthlyRentVnd = detail.Listing.MonthlyRentVnd,
            depositVnd = detail.Listing.DepositVnd,
            areaM2 = detail.Listing.AreaM2,
            version = detail.Version
        };

        return new AiToolExecutionResult(
            AiToolOutputSanitizer.WrapUntrustedResult(AiToolNames.GetMyListing, compact));
    }

    private static AiToolExecutionResult ExecuteNavigateMyListings()
    {
        var action = new AssistantClientActionDto(
            AiClientActionTypes.Navigate,
            new Dictionary<string, object?> { ["route"] = "my-listings" });

        return new AiToolExecutionResult(
            AiToolOutputSanitizer.WrapUntrustedResult(AiToolNames.NavigateMyListings, new { queued = true, route = "my-listings" }),
            ClientAction: action);
    }

    private static AiToolExecutionResult ExecuteDraftListingInfo(JsonElement root)
    {
        var payload = new Dictionary<string, object?>
        {
            ["title"] = GetRequiredString(root, "title"),
            ["description"] = GetRequiredString(root, "description")
        };
        CopyOptionalLong(root, payload, "monthlyRentVnd");
        CopyOptionalLong(root, payload, "depositVnd");
        CopyOptionalDouble(root, payload, "areaM2");
        CopyOptionalString(root, payload, "roomType");

        var action = new AssistantClientActionDto(AiClientActionTypes.OpenListingDraft, payload);
        return new AiToolExecutionResult(
            AiToolOutputSanitizer.WrapUntrustedResult(AiToolNames.DraftListingInfo, new { draftReady = true, payload }),
            ClientAction: action);
    }

    private static AiToolExecutionResult ExecuteDraftHouseRules(JsonElement root)
    {
        var payload = new Dictionary<string, object?>();
        CopyOptionalString(root, payload, "roomId");
        CopyOptionalString(root, payload, "quietHours");
        CopyOptionalString(root, payload, "curfew");
        CopyOptionalString(root, payload, "guestPolicy");
        CopyOptionalString(root, payload, "cookingPolicy");
        CopyOptionalString(root, payload, "otherRules");

        var action = new AssistantClientActionDto(AiClientActionTypes.OpenHouseRulesDraft, payload);
        return new AiToolExecutionResult(
            AiToolOutputSanitizer.WrapUntrustedResult(AiToolNames.DraftHouseRules, new { draftReady = true, payload }),
            ClientAction: action);
    }

    private async Task<AiToolExecutionResult> ProposeChangeListingStatusAsync(
        AiExecutionContext context,
        JsonElement root,
        string? conversationId,
        CancellationToken ct)
    {
        var landlordId = RequireAuthenticatedUserId(context);
        var roomId = GetRequiredString(root, "roomId");
        var targetStatusRaw = GetRequiredString(root, "targetStatus");

        if (!Enum.TryParse<ListingStatus>(targetStatusRaw, ignoreCase: true, out var targetStatus) ||
            targetStatus is not (ListingStatus.Available or ListingStatus.Rented or ListingStatus.Unpublished))
        {
            throw new DomainValidationException("targetStatus must be Available, Rented, or Unpublished.");
        }

        if (targetStatus == ListingStatus.Available && !context.IsVerifiedLandlord)
        {
            throw new LandlordNotApprovedException("Your landlord account must be verified by an admin before marking listings Available.");
        }

        var listing = await _getMyListing.ExecuteAsync(landlordId, roomId, ct);
        if (listing.Status == targetStatus)
        {
            throw new InvalidStateTransitionException($"Listing '{listing.Id}' is already {targetStatus}.");
        }

        if (!IsAllowedLandlordStatusTransition(listing.Status, targetStatus))
        {
            throw new InvalidStateTransitionException(
                $"Cannot transition listing '{listing.Id}' from {listing.Status} to {targetStatus}.");
        }

        var isEn = context.NormalizedLocale == "en";
        var previewTitle = isEn
            ? $"Change status to {targetStatus}"
            : $"Đổi trạng thái sang {targetStatus}";
        var previewSummary = isEn
            ? $"Update listing \"{listing.Listing.Title}\" from {listing.Status} to {targetStatus}."
            : $"Cập nhật tin đăng \"{listing.Listing.Title}\" từ {listing.Status} sang {targetStatus}.";

        var changes = new List<AssistantChangePreviewDto>
        {
            new("status", listing.Status.ToString(), targetStatus.ToString())
        };

        var normalizedArgs = JsonSerializer.Serialize(new
        {
            roomId = listing.Id,
            fromStatus = listing.Status.ToString(),
            targetStatus = targetStatus.ToString()
        });

        var pendingAction = AssistantPendingAction.Create(
            id: Guid.NewGuid().ToString("N"),
            conversationId: string.IsNullOrWhiteSpace(conversationId) ? Guid.NewGuid().ToString("N") : conversationId,
            userId: landlordId,
            effectiveRole: context.EffectiveRole,
            toolName: AiToolNames.ChangeListingStatus,
            argumentsJson: normalizedArgs,
            previewTitle: previewTitle,
            previewSummary: previewSummary,
            changesJson: AiPendingActionMapper.SerializeChanges(changes),
            targetEntityId: listing.Id,
            targetConcurrencyToken: listing.Version.ToString(CultureInfo.InvariantCulture),
            createdAtUtc: new DateTimeOffset(_clock.UtcNow, TimeSpan.Zero));

        return new AiToolExecutionResult(
            AiToolOutputSanitizer.WrapUntrustedResult(AiToolNames.ChangeListingStatus, new
            {
                awaitingConfirmation = true,
                actionId = pendingAction.Id,
                roomTitle = listing.Listing.Title,
                currentStatus = listing.Status.ToString(),
                targetStatus = targetStatus.ToString()
            }),
            ProposedPendingAction: pendingAction);
    }

    private async Task<AiToolExecutionResult> ExecuteAdminDashboardSummaryAsync(CancellationToken ct)
    {
        var summary = await _getAdminDashboard.ExecuteAsync(ct);
        return new AiToolExecutionResult(
            AiToolOutputSanitizer.WrapUntrustedResult(AiToolNames.GetAdminDashboardSummary, summary));
    }

    private async Task<AiToolExecutionResult> ExecuteListPendingLandlordsAsync(JsonElement root, CancellationToken ct)
    {
        var pageSize = Math.Clamp(GetOptionalInt(root, "pageSize") ?? AiToolOutputSanitizer.MaxItemsPerToolResult, 1, AiToolOutputSanitizer.MaxItemsPerToolResult);
        var page = await _listPendingLandlords.ExecuteAsync(new ListPendingLandlordsQuery(1, pageSize), ct);

        var compact = new
        {
            totalCount = page.TotalCount,
            items = page.Items.Take(AiToolOutputSanitizer.MaxItemsPerToolResult).Select(p => new
            {
                id = p.Id,
                fullName = p.FullName,
                email = p.Email,
                createdAtUtc = p.CreatedAtUtc
            })
        };

        return new AiToolExecutionResult(
            AiToolOutputSanitizer.WrapUntrustedResult(AiToolNames.ListPendingLandlords, compact));
    }

    private async Task<AiToolExecutionResult> ExecuteListOpenReportsAsync(JsonElement root, CancellationToken ct)
    {
        var pageSize = Math.Clamp(GetOptionalInt(root, "pageSize") ?? AiToolOutputSanitizer.MaxItemsPerToolResult, 1, AiToolOutputSanitizer.MaxItemsPerToolResult);
        var targetType = GetOptionalString(root, "targetType");
        var page = await _listReports.ExecuteAsync(
            new ListReportsQuery(Status: "Open", PageNumber: 1, PageSize: pageSize, TargetType: targetType),
            ct);

        var compact = new
        {
            totalCount = page.TotalCount,
            items = page.Items.Take(AiToolOutputSanitizer.MaxItemsPerToolResult).Select(r => new
            {
                id = r.Id,
                targetType = r.TargetType.ToString(),
                reason = r.Reason.ToString(),
                isHighPriority = r.IsHighPriority,
                roomTitle = r.RoomTitle,
                targetUserName = r.TargetUserName,
                createdAtUtc = r.CreatedAtUtc
            })
        };

        return new AiToolExecutionResult(
            AiToolOutputSanitizer.WrapUntrustedResult(AiToolNames.ListOpenReports, compact));
    }

    private static AiToolExecutionResult ExecuteNavigateAdminScreen(JsonElement root)
    {
        var screen = GetRequiredString(root, "screen").ToLowerInvariant();
        var payload = new Dictionary<string, object?>();

        switch (screen)
        {
            case "moderation_users":
                payload["route"] = "moderation";
                payload["tab"] = "users";
                break;
            case "moderation_reports":
                payload["route"] = "moderation";
                payload["tab"] = "reports";
                break;
            case "admin_report":
                payload["route"] = "admin/report";
                payload["reportId"] = GetRequiredString(root, "reportId");
                break;
            case "admin_user":
                payload["route"] = "admin/user";
                payload["userId"] = GetRequiredString(root, "userId");
                break;
            default:
                throw new DomainValidationException($"Unsupported admin navigation screen '{screen}'.");
        }

        var action = new AssistantClientActionDto(AiClientActionTypes.Navigate, payload);
        return new AiToolExecutionResult(
            AiToolOutputSanitizer.WrapUntrustedResult(AiToolNames.NavigateAdminScreen, new { queued = true, payload }),
            ClientAction: action);
    }

    private static bool IsAllowedLandlordStatusTransition(ListingStatus current, ListingStatus target) =>
        (current, target) switch
        {
            (ListingStatus.Available, ListingStatus.Rented) => true,
            (ListingStatus.Available, ListingStatus.Unpublished) => true,
            (ListingStatus.Rented, ListingStatus.Available) => true,
            (ListingStatus.Rented, ListingStatus.Unpublished) => true,
            (ListingStatus.Unpublished, ListingStatus.Available) => true,
            _ => false
        };

    private static string RequireAuthenticatedUserId(AiExecutionContext context)
    {
        if (!context.IsAuthenticated || string.IsNullOrWhiteSpace(context.UserId))
        {
            throw new AiToolForbiddenException("Authentication is required for this AI tool.");
        }

        return context.UserId;
    }

    private static JsonDocument ParseArguments(string argumentsJson)
    {
        try
        {
            return JsonDocument.Parse(string.IsNullOrWhiteSpace(argumentsJson) ? "{}" : argumentsJson);
        }
        catch (JsonException)
        {
            throw new DomainValidationException("Invalid tool arguments JSON.");
        }
    }

    private static string GetRequiredString(JsonElement root, string name)
    {
        var value = GetOptionalString(root, name);
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new DomainValidationException($"Tool argument '{name}' is required.");
        }

        return value;
    }

    private static string? GetOptionalString(JsonElement root, string name)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(name, out var prop))
        {
            return null;
        }

        return prop.ValueKind == JsonValueKind.String ? prop.GetString()?.Trim() : null;
    }

    private static long? GetOptionalLong(JsonElement root, string name)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(name, out var prop))
        {
            return null;
        }

        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt64(out var val))
        {
            return val;
        }

        if (prop.ValueKind == JsonValueKind.Number &&
            prop.TryGetDouble(out var dbl) &&
            double.IsFinite(dbl) &&
            dbl is >= long.MinValue and <= long.MaxValue)
        {
            return (long)Math.Round(dbl);
        }

        return null;
    }

    private static int? GetOptionalInt(JsonElement root, string name)
    {
        var val = GetOptionalLong(root, name);
        return val.HasValue && val.Value is >= int.MinValue and <= int.MaxValue ? (int)val.Value : null;
    }

    private static double? GetOptionalDouble(JsonElement root, string name)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(name, out var prop))
        {
            return null;
        }

        return prop.ValueKind == JsonValueKind.Number && prop.TryGetDouble(out var val) && double.IsFinite(val)
            ? val
            : null;
    }

    private static string[] GetStringArray(JsonElement root, string name)
    {
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty(name, out var prop) ||
            prop.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return prop.EnumerateArray()
            .Where(e => e.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(e.GetString()))
            .Select(e => e.GetString()!.Trim())
            .ToArray();
    }

    private static TEnum[] GetEnumArray<TEnum>(JsonElement root, string name) where TEnum : struct, Enum
    {
        var raw = GetStringArray(root, name);
        var list = new List<TEnum>(raw.Length);
        foreach (var item in raw)
        {
            if (Enum.TryParse<TEnum>(item, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed))
            {
                list.Add(parsed);
            }
        }

        return list.ToArray();
    }

    private static void CopyOptionalString(JsonElement root, IDictionary<string, object?> target, string name)
    {
        var value = GetOptionalString(root, name);
        if (!string.IsNullOrWhiteSpace(value))
        {
            target[name] = value;
        }
    }

    private static void CopyOptionalLong(JsonElement root, IDictionary<string, object?> target, string name)
    {
        var value = GetOptionalLong(root, name);
        if (value.HasValue)
        {
            target[name] = value.Value;
        }
    }

    private static void CopyOptionalDouble(JsonElement root, IDictionary<string, object?> target, string name)
    {
        var value = GetOptionalDouble(root, name);
        if (value.HasValue)
        {
            target[name] = value.Value;
        }
    }
}
