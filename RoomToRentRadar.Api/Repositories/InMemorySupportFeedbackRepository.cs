using System.Collections.Concurrent;
using RoomToRentRadar.Api.Models;

namespace RoomToRentRadar.Api.Repositories;

public sealed class InMemorySupportFeedbackRepository : ISupportFeedbackRepository
{
    private readonly ConcurrentDictionary<string, SupportFeedbackDocument> _byId = new(StringComparer.OrdinalIgnoreCase);

    public Task<SupportFeedbackDocument> AddAsync(SupportFeedbackDocument feedback, CancellationToken cancellationToken = default)
    {
        _byId[feedback.Id] = feedback;
        return Task.FromResult(feedback);
    }

    public Task<IReadOnlyList<SupportFeedbackDocument>> GetByEmailAsync(string email, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<SupportFeedbackDocument>>(
            _byId.Values.Where(f => string.Equals(f.Email, email, StringComparison.OrdinalIgnoreCase)).ToList());

    public Task<IReadOnlyList<SupportFeedbackDocument>> GetAllAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<SupportFeedbackDocument>>(_byId.Values.ToList());
}
