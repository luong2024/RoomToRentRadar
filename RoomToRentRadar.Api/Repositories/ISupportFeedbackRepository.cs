using RoomToRentRadar.Api.Models;

namespace RoomToRentRadar.Api.Repositories;

/// <summary>US15 / T15.2 — lưu góp ý hỗ trợ (container SupportFeedback).</summary>
public interface ISupportFeedbackRepository
{
    Task<SupportFeedbackDocument> AddAsync(SupportFeedbackDocument feedback, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SupportFeedbackDocument>> GetByEmailAsync(string email, CancellationToken cancellationToken = default);

    /// <summary>Toàn bộ góp ý (cross-partition) — hộp thư cho Moderator/Admin.</summary>
    Task<IReadOnlyList<SupportFeedbackDocument>> GetAllAsync(CancellationToken cancellationToken = default);
}
