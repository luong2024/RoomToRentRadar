using System.Collections.Concurrent;
using RoomToRentRadar.Api.Models;

namespace RoomToRentRadar.Api.Repositories;

public sealed class InMemoryListingReportRepository : IListingReportRepository
{
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, ListingReportDocument>> _byListing =
        new(StringComparer.OrdinalIgnoreCase);

    public Task<ListingReportDocument> AddAsync(ListingReportDocument report, CancellationToken cancellationToken = default)
    {
        Partition(report.ListingId)[report.Id] = report;
        return Task.FromResult(report);
    }

    public Task<ListingReportDocument?> GetAsync(string listingId, string reportId, CancellationToken cancellationToken = default) =>
        Task.FromResult(
            _byListing.TryGetValue(listingId, out var partition) && partition.TryGetValue(reportId, out var report)
                ? report
                : null);

    public Task<IReadOnlyList<ListingReportDocument>> GetByListingIdAsync(string listingId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<ListingReportDocument>>(
            _byListing.TryGetValue(listingId, out var partition) ? partition.Values.ToList() : []);

    public Task<IReadOnlyList<ListingReportDocument>> GetAllAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<ListingReportDocument>>(
            _byListing.Values.SelectMany(partition => partition.Values).ToList());

    public Task<ListingReportDocument> UpdateAsync(ListingReportDocument report, CancellationToken cancellationToken = default)
    {
        Partition(report.ListingId)[report.Id] = report;
        return Task.FromResult(report);
    }

    private ConcurrentDictionary<string, ListingReportDocument> Partition(string listingId) =>
        _byListing.GetOrAdd(listingId, static _ => new ConcurrentDictionary<string, ListingReportDocument>(StringComparer.OrdinalIgnoreCase));
}
