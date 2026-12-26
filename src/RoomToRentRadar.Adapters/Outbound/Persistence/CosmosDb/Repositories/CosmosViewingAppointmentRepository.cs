using System.Globalization;
using System.Net;
using Microsoft.Azure.Cosmos;
using Newtonsoft.Json.Linq;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;

public sealed class CosmosViewingAppointmentRepository : IViewingAppointmentRepository
{
    private const string AppointmentTypeFilterSql =
        "(c.documentType = @appointmentDocType OR NOT IS_DEFINED(c.documentType))";

    private readonly IViewingAppointmentsContainerProvider _containerProvider;
    private readonly TimeProvider _timeProvider;

    public CosmosViewingAppointmentRepository(
        IViewingAppointmentsContainerProvider containerProvider,
        TimeProvider timeProvider)
    {
        _containerProvider = containerProvider ?? throw new ArgumentNullException(nameof(containerProvider));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public async Task<ViewingAppointment?> GetByIdAsync(
        string appointmentId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(appointmentId))
        {
            return null;
        }

        var normalizedId = appointmentId.Trim();
        var queryDefinition = new QueryDefinition(
            $"SELECT * FROM c WHERE c.id = @id AND {AppointmentTypeFilterSql}")
            .WithParameter("@id", normalizedId)
            .WithParameter("@appointmentDocType", ViewingAppointmentDocument.AppointmentDocumentType);

        var query = new CosmosReadQuery<ViewingAppointmentDocument>(
            queryDefinition,
            docs => docs
                .Where(d =>
                    IsAppointmentDocument(d) &&
                    string.Equals(d.Value<string>("id"), normalizedId, StringComparison.Ordinal))
                .Take(1)
                .ToList());

        var results = await _containerProvider.ViewingAppointments.QueryAsync(query, cancellationToken);
        return results.FirstOrDefault()?.ToDomain();
    }

    public async Task<ViewingAppointment?> GetByIdempotencyKeyAsync(
        Guid tenantId,
        string roomId,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        if (tenantId == Guid.Empty || string.IsNullOrWhiteSpace(roomId) || string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return null;
        }

        var normalizedRoomId = roomId.Trim();
        var normalizedKey = idempotencyKey.Trim();
        var tenantIdText = tenantId.ToString("D");

        var queryDefinition = new QueryDefinition(
            $"SELECT * FROM c WHERE c.roomId = @roomId AND {AppointmentTypeFilterSql} AND c.tenantId = @tenantId AND c.idempotencyKey = @idempotencyKey")
            .WithParameter("@roomId", normalizedRoomId)
            .WithParameter("@appointmentDocType", ViewingAppointmentDocument.AppointmentDocumentType)
            .WithParameter("@tenantId", tenantIdText)
            .WithParameter("@idempotencyKey", normalizedKey);

        var query = new CosmosReadQuery<ViewingAppointmentDocument>(
            queryDefinition,
            docs => docs
                .Where(d =>
                    IsAppointmentDocument(d) &&
                    string.Equals(d.Value<string>("roomId"), normalizedRoomId, StringComparison.OrdinalIgnoreCase) &&
                    Guid.TryParse(d.Value<string>("tenantId"), out var parsedTenant) &&
                    parsedTenant == tenantId &&
                    string.Equals(d.Value<string>("idempotencyKey"), normalizedKey, StringComparison.Ordinal))
                .Take(1)
                .ToList(),
            partitionKey: normalizedRoomId);

        var results = await _containerProvider.ViewingAppointments.QueryAsync(query, cancellationToken);
        return results.FirstOrDefault()?.ToDomain();
    }

    public async Task<bool> HasActiveTenantSlotAsync(
        Guid tenantId,
        string roomId,
        DateTimeOffset scheduledStartUtc,
        DateTimeOffset scheduledEndUtc,
        CancellationToken cancellationToken = default)
    {
        if (tenantId == Guid.Empty || string.IsNullOrWhiteSpace(roomId))
        {
            return false;
        }

        var normalizedRoomId = roomId.Trim();
        var tenantIdText = tenantId.ToString("D");
        var pendingStatus = (int)ViewingAppointmentStatus.Pending;
        var confirmedStatus = (int)ViewingAppointmentStatus.Confirmed;
        var startUtc = scheduledStartUtc.ToUniversalTime();
        var endUtc = scheduledEndUtc.ToUniversalTime();

        var queryDefinition = new QueryDefinition(
            $"SELECT * FROM c WHERE c.roomId = @roomId AND {AppointmentTypeFilterSql} AND c.tenantId = @tenantId AND (c.status = @pendingStatus OR c.status = @confirmedStatus) AND c.scheduledStartUtc < @rangeEndUtc AND c.scheduledEndUtc > @rangeStartUtc")
            .WithParameter("@roomId", normalizedRoomId)
            .WithParameter("@appointmentDocType", ViewingAppointmentDocument.AppointmentDocumentType)
            .WithParameter("@tenantId", tenantIdText)
            .WithParameter("@pendingStatus", pendingStatus)
            .WithParameter("@confirmedStatus", confirmedStatus)
            .WithParameter("@rangeStartUtc", startUtc)
            .WithParameter("@rangeEndUtc", endUtc);

        var query = new CosmosReadQuery<ViewingAppointmentDocument>(
            queryDefinition,
            docs => docs
                .Where(d =>
                {
                    if (!IsAppointmentDocument(d))
                    {
                        return false;
                    }

                    if (!string.Equals(d.Value<string>("roomId"), normalizedRoomId, StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }

                    if (!Guid.TryParse(d.Value<string>("tenantId"), out var parsedTenant) || parsedTenant != tenantId)
                    {
                        return false;
                    }

                    var statusValue = d.Value<int?>("status");
                    if (statusValue != pendingStatus && statusValue != confirmedStatus)
                    {
                        return false;
                    }

                    var docStart = ReadDateTimeOffset(d, "scheduledStartUtc");
                    var docEnd = ReadDateTimeOffset(d, "scheduledEndUtc");
                    return docStart.HasValue && docEnd.HasValue && docStart.Value < endUtc && docEnd.Value > startUtc;
                })
                .Take(1)
                .ToList(),
            partitionKey: normalizedRoomId);

        var results = await _containerProvider.ViewingAppointments.QueryAsync(query, cancellationToken);
        return results.Count > 0;
    }

    public Task<PagedResult<ViewingAppointment>> GetByTenantIdAsync(
        Guid tenantId,
        ViewingAppointmentStatus? status,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default) =>
        GetByTenantIdAsync(tenantId, status, roomId: null, page, pageSize, cancellationToken);

    public Task<PagedResult<ViewingAppointment>> GetByTenantIdAsync(
        Guid tenantId,
        ViewingAppointmentStatus? status,
        string? roomId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default) =>
        QueryPagedByActorAsync(
            actorFieldName: "tenantId",
            actorId: tenantId,
            status: status,
            roomId: roomId,
            page: page,
            pageSize: pageSize,
            cancellationToken: cancellationToken);

    public Task<PagedResult<ViewingAppointment>> GetByLandlordIdAsync(
        Guid landlordId,
        ViewingAppointmentStatus? status,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default) =>
        GetByLandlordIdAsync(landlordId, status, roomId: null, page, pageSize, cancellationToken);

    public Task<PagedResult<ViewingAppointment>> GetByLandlordIdAsync(
        Guid landlordId,
        ViewingAppointmentStatus? status,
        string? roomId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default) =>
        QueryPagedByActorAsync(
            actorFieldName: "landlordId",
            actorId: landlordId,
            status: status,
            roomId: roomId,
            page: page,
            pageSize: pageSize,
            cancellationToken: cancellationToken);

    public async Task<LandlordViewingSummaryDto> GetLandlordSummaryAsync(
        Guid landlordId,
        DateTimeOffset utcNow,
        DateTimeOffset todayStartUtc,
        DateTimeOffset todayEndUtc,
        CancellationToken cancellationToken = default)
    {
        if (landlordId == Guid.Empty)
        {
            return new LandlordViewingSummaryDto(0, 0, 0);
        }

        var landlordIdText = landlordId.ToString("D");
        var pendingStatus = (int)ViewingAppointmentStatus.Pending;
        var confirmedStatus = (int)ViewingAppointmentStatus.Confirmed;
        var normalizedUtcNow = utcNow.ToUniversalTime();
        var normalizedTodayStart = todayStartUtc.ToUniversalTime();
        var normalizedTodayEnd = todayEndUtc.ToUniversalTime();

        var pendingQueryDef = new QueryDefinition(
            $"SELECT VALUE COUNT(1) FROM c WHERE c.landlordId = @actorId AND {AppointmentTypeFilterSql} AND c.status = @status")
            .WithParameter("@actorId", landlordIdText)
            .WithParameter("@appointmentDocType", ViewingAppointmentDocument.AppointmentDocumentType)
            .WithParameter("@status", pendingStatus);

        var pendingCount = await _containerProvider.ViewingAppointments.CountAsync(
            new CosmosReadQuery<ViewingAppointmentDocument>(
                pendingQueryDef,
                docs => docs.Where(d =>
                    IsAppointmentDocument(d) &&
                    Guid.TryParse(d.Value<string>("landlordId"), out var id) &&
                    id == landlordId &&
                    d.Value<int?>("status") == pendingStatus).ToList()),
            cancellationToken);

        var confirmedTodayQueryDef = new QueryDefinition(
            $"SELECT VALUE COUNT(1) FROM c WHERE c.landlordId = @actorId AND {AppointmentTypeFilterSql} AND c.status = @status AND c.scheduledStartUtc >= @startUtc AND c.scheduledStartUtc < @endUtc")
            .WithParameter("@actorId", landlordIdText)
            .WithParameter("@appointmentDocType", ViewingAppointmentDocument.AppointmentDocumentType)
            .WithParameter("@status", confirmedStatus)
            .WithParameter("@startUtc", normalizedTodayStart)
            .WithParameter("@endUtc", normalizedTodayEnd);

        var confirmedTodayCount = await _containerProvider.ViewingAppointments.CountAsync(
            new CosmosReadQuery<ViewingAppointmentDocument>(
                confirmedTodayQueryDef,
                docs => docs.Where(d =>
                {
                    if (!IsAppointmentDocument(d) ||
                        !Guid.TryParse(d.Value<string>("landlordId"), out var id) ||
                        id != landlordId ||
                        d.Value<int?>("status") != confirmedStatus)
                    {
                        return false;
                    }

                    var start = ReadDateTimeOffset(d, "scheduledStartUtc");
                    return start.HasValue && start.Value >= normalizedTodayStart && start.Value < normalizedTodayEnd;
                }).ToList()),
            cancellationToken);

        var upcomingQueryDef = new QueryDefinition(
            $"SELECT VALUE COUNT(1) FROM c WHERE c.landlordId = @actorId AND {AppointmentTypeFilterSql} AND c.status = @status AND c.scheduledStartUtc > @nowUtc")
            .WithParameter("@actorId", landlordIdText)
            .WithParameter("@appointmentDocType", ViewingAppointmentDocument.AppointmentDocumentType)
            .WithParameter("@status", confirmedStatus)
            .WithParameter("@nowUtc", normalizedUtcNow);

        var upcomingCount = await _containerProvider.ViewingAppointments.CountAsync(
            new CosmosReadQuery<ViewingAppointmentDocument>(
                upcomingQueryDef,
                docs => docs.Where(d =>
                {
                    if (!IsAppointmentDocument(d) ||
                        !Guid.TryParse(d.Value<string>("landlordId"), out var id) ||
                        id != landlordId ||
                        d.Value<int?>("status") != confirmedStatus)
                    {
                        return false;
                    }

                    var start = ReadDateTimeOffset(d, "scheduledStartUtc");
                    return start.HasValue && start.Value > normalizedUtcNow;
                }).ToList()),
            cancellationToken);

        return new LandlordViewingSummaryDto(pendingCount, confirmedTodayCount, upcomingCount);
    }

    public async Task<IReadOnlyList<ViewingAppointment>> GetConfirmedForRoomInRangeAsync(
        string roomId,
        DateTimeOffset rangeStartUtc,
        DateTimeOffset rangeEndUtc,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return Array.Empty<ViewingAppointment>();
        }

        var normalizedRoomId = roomId.Trim();
        var confirmedStatus = (int)ViewingAppointmentStatus.Confirmed;
        var startUtc = rangeStartUtc.ToUniversalTime();
        var endUtc = rangeEndUtc.ToUniversalTime();

        var queryDefinition = new QueryDefinition(
            $"SELECT * FROM c WHERE c.roomId = @roomId AND {AppointmentTypeFilterSql} AND c.status = @confirmedStatus AND c.scheduledStartUtc < @rangeEndUtc AND c.scheduledEndUtc > @rangeStartUtc")
            .WithParameter("@roomId", normalizedRoomId)
            .WithParameter("@appointmentDocType", ViewingAppointmentDocument.AppointmentDocumentType)
            .WithParameter("@confirmedStatus", confirmedStatus)
            .WithParameter("@rangeStartUtc", startUtc)
            .WithParameter("@rangeEndUtc", endUtc);

        var query = new CosmosReadQuery<ViewingAppointmentDocument>(
            queryDefinition,
            docs => docs
                .Where(d =>
                {
                    if (!IsAppointmentDocument(d))
                    {
                        return false;
                    }

                    if (!string.Equals(d.Value<string>("roomId"), normalizedRoomId, StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }

                    if (d.Value<int?>("status") != confirmedStatus)
                    {
                        return false;
                    }

                    var docStart = ReadDateTimeOffset(d, "scheduledStartUtc");
                    var docEnd = ReadDateTimeOffset(d, "scheduledEndUtc");

                    return docStart.HasValue && docEnd.HasValue && docStart.Value < endUtc && docEnd.Value > startUtc;
                })
                .ToList(),
            partitionKey: normalizedRoomId);

        var matches = await _containerProvider.ViewingAppointments.QueryAsync(query, cancellationToken);
        return matches.Select(d => d.ToDomain()).ToList();
    }

    public async Task<ViewingAppointment> AddAsync(
        ViewingAppointment appointment,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(appointment);

        const int maxAttempts = 5;
        var coordinatorId = ViewingAppointmentDocument.BuildRoomCoordinatorId(appointment.RoomId);

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            var coordinator = await _containerProvider.ViewingAppointments.ReadItemAsync(
                coordinatorId,
                appointment.RoomId,
                cancellationToken);

            // Re-verify idempotency key, confirmed slot overlaps, and tenant active slot overlaps
            // against the coordinator ETag snapshot before executing the atomic batch write.
            if (!string.IsNullOrWhiteSpace(appointment.IdempotencyKey))
            {
                var existingByKey = await GetByIdempotencyKeyAsync(
                    appointment.TenantId,
                    appointment.RoomId,
                    appointment.IdempotencyKey,
                    cancellationToken);

                if (existingByKey is not null)
                {
                    if (!existingByKey.MatchesRequestPayload(appointment.ScheduledStartUtc, appointment.Note))
                    {
                        throw new ViewingSlotConflictException(
                            "This Idempotency-Key was already used with a different viewing request payload.");
                    }

                    return existingByKey;
                }
            }

            var confirmedInRange = await GetConfirmedForRoomInRangeAsync(
                appointment.RoomId,
                appointment.ScheduledStartUtc,
                appointment.ScheduledEndUtc,
                cancellationToken);

            if (confirmedInRange.Any(existing => appointment.OverlapsConfirmedSlot(existing)))
            {
                throw new ViewingSlotConflictException(
                    "This time slot is already booked by another confirmed viewing. Please choose a different time.");
            }

            var hasDuplicateOpenRequest = await HasActiveTenantSlotAsync(
                appointment.TenantId,
                appointment.RoomId,
                appointment.ScheduledStartUtc,
                appointment.ScheduledEndUtc,
                cancellationToken);

            if (hasDuplicateOpenRequest)
            {
                throw new ViewingSlotConflictException(
                    "You already have an active viewing request for this room at an overlapping time.");
            }

            var doc = ViewingAppointmentDocument.FromDomain(appointment);
            var coordinatorDoc = ViewingAppointmentDocument.CreateRoomCoordinator(
                appointment.RoomId,
                appointment.CreatedAtUtc,
                coordinator?.ETag);

            var operations = new List<CosmosBatchOperation<ViewingAppointmentDocument>>
            {
                CosmosBatchOperation<ViewingAppointmentDocument>.Create(doc.Id, doc),
                coordinator is null
                    ? CosmosBatchOperation<ViewingAppointmentDocument>.Create(coordinatorDoc.Id, coordinatorDoc)
                    : CosmosBatchOperation<ViewingAppointmentDocument>.Replace(coordinatorDoc.Id, coordinatorDoc, coordinator.ETag)
            };

            if (!string.IsNullOrWhiteSpace(appointment.IdempotencyKey))
            {
                var idempotencyDoc = ViewingAppointmentDocument.CreateIdempotencyRecord(
                    appointment.TenantId,
                    appointment.RoomId,
                    appointment.IdempotencyKey,
                    appointment.Id,
                    appointment.CreatedAtUtc);
                operations.Add(CosmosBatchOperation<ViewingAppointmentDocument>.Create(idempotencyDoc.Id, idempotencyDoc));
            }

            try
            {
                await _containerProvider.ViewingAppointments.ExecuteTransactionalBatchAsync(
                    doc.RoomId,
                    operations,
                    cancellationToken);

                var persisted = await _containerProvider.ViewingAppointments.ReadItemAsync(
                    doc.Id,
                    doc.RoomId,
                    cancellationToken);

                var eTag = persisted?.ETag ?? doc.ETag;
                appointment.SetConcurrencyToken(eTag);
                return persisted?.ToDomain() ?? appointment;
            }
            catch (CosmosException ex) when (ex.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed)
            {
                if (attempt == maxAttempts)
                {
                    throw new ViewingSlotConflictException(
                        "A concurrent viewing request modified this room schedule. Please refresh and try again.");
                }
            }
        }

        throw new ViewingSlotConflictException(
            "A concurrent viewing request modified this room schedule. Please refresh and try again.");
    }

    public async Task<ViewingAppointment> UpdateAsync(
        ViewingAppointment appointment,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(appointment);

        var doc = ViewingAppointmentDocument.FromDomain(appointment);

        try
        {
            var updated = await _containerProvider.ViewingAppointments.ReplaceItemAsync(
                doc,
                doc.Id,
                doc.RoomId,
                ifMatchEtag: appointment.ConcurrencyToken,
                cancellationToken: cancellationToken);

            appointment.SetConcurrencyToken(updated.ETag);
            return updated.ToDomain();
        }
        catch (CosmosException ex) when (ex.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.Conflict)
        {
            throw new ViewingSlotConflictException(
                "The viewing appointment was modified concurrently. Please refresh and try again.");
        }
    }

    public async Task<ViewingAppointment> ConfirmAtomicallyAsync(
        ViewingAppointment appointment,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(appointment);

        const int maxAttempts = 3;
        var coordinatorId = ViewingAppointmentDocument.BuildRoomCoordinatorId(appointment.RoomId);

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            var coordinator = await _containerProvider.ViewingAppointments.ReadItemAsync(
                coordinatorId,
                appointment.RoomId,
                cancellationToken);

            // Re-check overlapping confirmed viewings after reading the coordinator ETag so any concurrent
            // confirmation that committed before us is visible or causes a 412 batch conflict below.
            var confirmedInRange = await GetConfirmedForRoomInRangeAsync(
                appointment.RoomId,
                appointment.ScheduledStartUtc,
                appointment.ScheduledEndUtc,
                cancellationToken);

            if (confirmedInRange.Any(existing => appointment.OverlapsConfirmedSlot(existing)))
            {
                throw new ViewingSlotConflictException(
                    "This time slot overlaps an existing confirmed viewing for this room.");
            }

            var appointmentDoc = ViewingAppointmentDocument.FromDomain(appointment);
            var coordinatorDoc = ViewingAppointmentDocument.CreateRoomCoordinator(
                appointment.RoomId,
                appointment.UpdatedAtUtc,
                coordinator?.ETag);

            var operations = new List<CosmosBatchOperation<ViewingAppointmentDocument>>
            {
                CosmosBatchOperation<ViewingAppointmentDocument>.Replace(
                    appointmentDoc.Id,
                    appointmentDoc,
                    appointment.ConcurrencyToken),
                coordinator is null
                    ? CosmosBatchOperation<ViewingAppointmentDocument>.Create(coordinatorDoc.Id, coordinatorDoc)
                    : CosmosBatchOperation<ViewingAppointmentDocument>.Replace(coordinatorDoc.Id, coordinatorDoc, coordinator.ETag)
            };

            try
            {
                await _containerProvider.ViewingAppointments.ExecuteTransactionalBatchAsync(
                    appointment.RoomId,
                    operations,
                    cancellationToken);

                var persisted = await _containerProvider.ViewingAppointments.ReadItemAsync(
                    appointmentDoc.Id,
                    appointmentDoc.RoomId,
                    cancellationToken);

                var eTag = persisted?.ETag ?? appointmentDoc.ETag;
                appointment.SetConcurrencyToken(eTag);
                return persisted?.ToDomain() ?? appointment;
            }
            catch (CosmosException ex) when (ex.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.Conflict)
            {
                var latestAppointmentDoc = await _containerProvider.ViewingAppointments.ReadItemAsync(
                    appointment.Id,
                    appointment.RoomId,
                    cancellationToken);

                if (latestAppointmentDoc is null ||
                    !string.Equals(latestAppointmentDoc.ETag, appointment.ConcurrencyToken, StringComparison.Ordinal))
                {
                    throw new ViewingSlotConflictException(
                        "The viewing appointment was modified concurrently. Please refresh and try again.");
                }

                if (attempt == maxAttempts)
                {
                    throw new ViewingSlotConflictException(
                        "This time slot was modified concurrently or overlaps an existing confirmed viewing. Please refresh and try again.");
                }
            }
        }

        throw new ViewingSlotConflictException(
            "This time slot was modified concurrently or overlaps an existing confirmed viewing. Please refresh and try again.");
    }

    public async Task<int> ReassignPendingLandlordForRoomAsync(
        string roomId,
        Guid newLandlordId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId) || newLandlordId == Guid.Empty)
        {
            return 0;
        }

        var normalizedRoomId = roomId.Trim();
        var pendingStatus = (int)ViewingAppointmentStatus.Pending;

        var queryDefinition = new QueryDefinition(
            $"SELECT * FROM c WHERE c.roomId = @roomId AND {AppointmentTypeFilterSql} AND c.status = @pendingStatus")
            .WithParameter("@roomId", normalizedRoomId)
            .WithParameter("@appointmentDocType", ViewingAppointmentDocument.AppointmentDocumentType)
            .WithParameter("@pendingStatus", pendingStatus);

        var query = new CosmosReadQuery<ViewingAppointmentDocument>(
            queryDefinition,
            docs => docs
                .Where(d =>
                    IsAppointmentDocument(d) &&
                    string.Equals(d.Value<string>("roomId"), normalizedRoomId, StringComparison.OrdinalIgnoreCase) &&
                    d.Value<int?>("status") == pendingStatus)
                .ToList(),
            partitionKey: normalizedRoomId);

        var pendingDocs = await _containerProvider.ViewingAppointments.QueryAsync(query, cancellationToken);
        var updatedCount = 0;

        foreach (var initialDoc in pendingDocs)
        {
            if (await TryReassignPendingDocAsync(initialDoc, normalizedRoomId, newLandlordId, cancellationToken))
            {
                updatedCount++;
            }
        }

        return updatedCount;
    }

    private async Task<bool> TryReassignPendingDocAsync(
        ViewingAppointmentDocument initialDoc,
        string normalizedRoomId,
        Guid newLandlordId,
        CancellationToken cancellationToken)
    {
        const int maxAttempts = 3;
        var current = initialDoc;

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            if (current.Status != (int)ViewingAppointmentStatus.Pending || current.LandlordId == newLandlordId)
            {
                return false;
            }

            current.LandlordId = newLandlordId;
            current.UpdatedAtUtc = _timeProvider.GetUtcNow();

            try
            {
                await _containerProvider.ViewingAppointments.ReplaceItemAsync(
                    current,
                    current.Id,
                    normalizedRoomId,
                    ifMatchEtag: current.ETag,
                    cancellationToken: cancellationToken);
                return true;
            }
            catch (CosmosException ex) when (ex.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.Conflict)
            {
                var latest = await _containerProvider.ViewingAppointments.ReadItemAsync(
                    current.Id,
                    normalizedRoomId,
                    cancellationToken);

                if (latest is null)
                {
                    return false;
                }

                current = latest;
            }
        }

        return false;
    }

    private async Task<PagedResult<ViewingAppointment>> QueryPagedByActorAsync(
        string actorFieldName,
        Guid actorId,
        ViewingAppointmentStatus? status,
        string? roomId,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var normalizedPage = Math.Max(1, page);
        var normalizedPageSize = Math.Max(1, pageSize);
        var offset = (long)(normalizedPage - 1) * normalizedPageSize;
        var actorIdText = actorId.ToString("D");
        var normalizedRoomId = string.IsNullOrWhiteSpace(roomId) ? null : roomId.Trim();

        var clauses = new List<string>
        {
            $"c.{actorFieldName} = @actorId",
            AppointmentTypeFilterSql
        };

        if (status.HasValue)
        {
            clauses.Add("c.status = @status");
        }

        if (normalizedRoomId is not null)
        {
            clauses.Add("c.roomId = @roomId");
        }

        var whereClause = string.Join(" AND ", clauses);

        var countDefinition = new QueryDefinition($"SELECT VALUE COUNT(1) FROM c WHERE {whereClause}")
            .WithParameter("@actorId", actorIdText)
            .WithParameter("@appointmentDocType", ViewingAppointmentDocument.AppointmentDocumentType);

        var dataDefinition = new QueryDefinition(
            $"SELECT * FROM c WHERE {whereClause} ORDER BY c.scheduledStartUtc DESC, c.id ASC OFFSET @offset LIMIT @limit")
            .WithParameter("@actorId", actorIdText)
            .WithParameter("@appointmentDocType", ViewingAppointmentDocument.AppointmentDocumentType)
            .WithParameter("@offset", offset)
            .WithParameter("@limit", normalizedPageSize);

        if (status.HasValue)
        {
            var statusInt = (int)status.Value;
            countDefinition = countDefinition.WithParameter("@status", statusInt);
            dataDefinition = dataDefinition.WithParameter("@status", statusInt);
        }

        if (normalizedRoomId is not null)
        {
            countDefinition = countDefinition.WithParameter("@roomId", normalizedRoomId);
            dataDefinition = dataDefinition.WithParameter("@roomId", normalizedRoomId);
        }

        bool MatchesInMemory(JObject doc)
        {
            if (!IsAppointmentDocument(doc))
            {
                return false;
            }

            if (!Guid.TryParse(doc.Value<string>(actorFieldName), out var parsedActorId) || parsedActorId != actorId)
            {
                return false;
            }

            if (status.HasValue && doc.Value<int?>("status") != (int)status.Value)
            {
                return false;
            }

            if (normalizedRoomId is not null &&
                !string.Equals(doc.Value<string>("roomId"), normalizedRoomId, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return true;
        }

        var countQuery = new CosmosReadQuery<ViewingAppointmentDocument>(
            countDefinition,
            docs => docs.Where(MatchesInMemory).ToList(),
            partitionKey: normalizedRoomId);

        var totalCount = await _containerProvider.ViewingAppointments.CountAsync(countQuery, cancellationToken);

        if (totalCount == 0 || offset >= totalCount)
        {
            return new PagedResult<ViewingAppointment>(
                Items: Array.Empty<ViewingAppointment>(),
                Page: normalizedPage,
                PageSize: normalizedPageSize,
                TotalCount: totalCount);
        }

        var dataQuery = new CosmosReadQuery<ViewingAppointmentDocument>(
            dataDefinition,
            docs => docs
                .Where(MatchesInMemory)
                .OrderByDescending(d => ReadDateTimeOffset(d, "scheduledStartUtc") ?? DateTimeOffset.MinValue)
                .ThenBy(d => d.Value<string>("id"), StringComparer.Ordinal)
                .Skip((int)offset)
                .Take(normalizedPageSize)
                .ToList(),
            partitionKey: normalizedRoomId);

        var documents = await _containerProvider.ViewingAppointments.QueryAsync(dataQuery, cancellationToken);
        var items = documents.Select(d => d.ToDomain()).ToList();

        return new PagedResult<ViewingAppointment>(
            Items: items,
            Page: normalizedPage,
            PageSize: normalizedPageSize,
            TotalCount: totalCount);
    }

    private static bool IsAppointmentDocument(JObject doc)
    {
        var docType = doc.Value<string>("documentType");
        return string.IsNullOrWhiteSpace(docType) ||
               string.Equals(docType, ViewingAppointmentDocument.AppointmentDocumentType, StringComparison.Ordinal);
    }

    private static DateTimeOffset? ReadDateTimeOffset(JObject doc, string propertyName)
    {
        var token = doc[propertyName];
        if (token is null || token.Type == JTokenType.Null)
        {
            return null;
        }

        if (token.Type == JTokenType.Date)
        {
            return token.ToObject<DateTimeOffset>();
        }

        return DateTimeOffset.TryParse(
            token.ToString(),
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind,
            out var parsed)
            ? parsed.ToUniversalTime()
            : null;
    }
}
