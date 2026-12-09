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
    private readonly IViewingAppointmentsContainerProvider _containerProvider;

    public CosmosViewingAppointmentRepository(IViewingAppointmentsContainerProvider containerProvider)
    {
        _containerProvider = containerProvider ?? throw new ArgumentNullException(nameof(containerProvider));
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
            "SELECT * FROM c WHERE c.id = @id")
            .WithParameter("@id", normalizedId);

        var query = new CosmosReadQuery<ViewingAppointmentDocument>(
            queryDefinition,
            docs => docs
                .Where(d => string.Equals(d.Value<string>("id"), normalizedId, StringComparison.Ordinal))
                .Take(1)
                .ToList());

        var results = await _containerProvider.ViewingAppointments.QueryAsync(query, cancellationToken);
        return results.FirstOrDefault()?.ToDomain();
    }

    public Task<PagedResult<ViewingAppointment>> GetByTenantIdAsync(
        Guid tenantId,
        ViewingAppointmentStatus? status,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default) =>
        QueryPagedByActorAsync(
            actorFieldName: "tenantId",
            actorId: tenantId,
            status: status,
            page: page,
            pageSize: pageSize,
            cancellationToken: cancellationToken);

    public Task<PagedResult<ViewingAppointment>> GetByLandlordIdAsync(
        Guid landlordId,
        ViewingAppointmentStatus? status,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default) =>
        QueryPagedByActorAsync(
            actorFieldName: "landlordId",
            actorId: landlordId,
            status: status,
            page: page,
            pageSize: pageSize,
            cancellationToken: cancellationToken);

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
            "SELECT * FROM c WHERE c.roomId = @roomId AND c.status = @confirmedStatus AND c.scheduledStartUtc < @rangeEndUtc AND c.scheduledEndUtc > @rangeStartUtc")
            .WithParameter("@roomId", normalizedRoomId)
            .WithParameter("@confirmedStatus", confirmedStatus)
            .WithParameter("@rangeStartUtc", startUtc)
            .WithParameter("@rangeEndUtc", endUtc);

        var query = new CosmosReadQuery<ViewingAppointmentDocument>(
            queryDefinition,
            docs => docs
                .Where(d =>
                {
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

        var doc = ViewingAppointmentDocument.FromDomain(appointment);
        var created = await _containerProvider.ViewingAppointments.CreateItemAsync(
            doc,
            doc.RoomId,
            cancellationToken);

        appointment.SetConcurrencyToken(created.ETag);
        return created.ToDomain();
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

    private async Task<PagedResult<ViewingAppointment>> QueryPagedByActorAsync(
        string actorFieldName,
        Guid actorId,
        ViewingAppointmentStatus? status,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var normalizedPage = Math.Max(1, page);
        var normalizedPageSize = Math.Max(1, pageSize);
        var offset = (long)(normalizedPage - 1) * normalizedPageSize;
        var actorIdText = actorId.ToString("D");

        var whereClause = status.HasValue
            ? $"c.{actorFieldName} = @actorId AND c.status = @status"
            : $"c.{actorFieldName} = @actorId";

        var countDefinition = new QueryDefinition($"SELECT VALUE COUNT(1) FROM c WHERE {whereClause}")
            .WithParameter("@actorId", actorIdText);

        var dataDefinition = new QueryDefinition(
            $"SELECT * FROM c WHERE {whereClause} ORDER BY c.scheduledStartUtc DESC, c.id ASC OFFSET @offset LIMIT @limit")
            .WithParameter("@actorId", actorIdText)
            .WithParameter("@offset", offset)
            .WithParameter("@limit", normalizedPageSize);

        if (status.HasValue)
        {
            var statusInt = (int)status.Value;
            countDefinition = countDefinition.WithParameter("@status", statusInt);
            dataDefinition = dataDefinition.WithParameter("@status", statusInt);
        }

        bool MatchesInMemory(JObject doc)
        {
            if (!Guid.TryParse(doc.Value<string>(actorFieldName), out var parsedActorId) || parsedActorId != actorId)
            {
                return false;
            }

            if (status.HasValue && doc.Value<int?>("status") != (int)status.Value)
            {
                return false;
            }

            return true;
        }

        var countQuery = new CosmosReadQuery<ViewingAppointmentDocument>(
            countDefinition,
            docs => docs.Where(MatchesInMemory).ToList());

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
                .ToList());

        var documents = await _containerProvider.ViewingAppointments.QueryAsync(dataQuery, cancellationToken);
        var items = documents.Select(d => d.ToDomain()).ToList();

        return new PagedResult<ViewingAppointment>(
            Items: items,
            Page: normalizedPage,
            PageSize: normalizedPageSize,
            TotalCount: totalCount);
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

        return DateTimeOffset.TryParse(token.ToString(), out var parsed)
            ? parsed.ToUniversalTime()
            : null;
    }
}
