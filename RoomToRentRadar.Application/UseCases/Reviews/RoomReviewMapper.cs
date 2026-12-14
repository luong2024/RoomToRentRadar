using System.Globalization;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Reviews;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Reviews;

internal static class RoomReviewMapper
{
    internal static RoomReviewDto ToDto(RoomReview review, string studentName, int version) =>
        new(
            Id: review.Id,
            RoomId: review.RoomId,
            StudentId: review.StudentId,
            StudentName: studentName,
            Rating: review.Rating,
            Comment: review.Comment,
            CreatedAtUtc: review.CreatedAtUtc,
            UpdatedAtUtc: review.UpdatedAtUtc,
            ConcurrencyToken: version.ToString(CultureInfo.InvariantCulture));

    internal static RoomReviewDto ToDto(RoomReviewReadRow row) =>
        new(
            Id: row.Id,
            RoomId: row.RoomId,
            StudentId: row.StudentId,
            StudentName: row.StudentName,
            Rating: row.Rating,
            Comment: row.Comment,
            CreatedAtUtc: row.CreatedAtUtc,
            UpdatedAtUtc: row.UpdatedAtUtc,
            ConcurrencyToken: row.Version.ToString(CultureInfo.InvariantCulture));

    internal static RoomRatingSummaryDto ToSummaryDto(RoomRatingSummary summary) =>
        new(
            AverageRating: summary.AverageRating,
            TotalReviews: summary.TotalReviews,
            Breakdown: new StarBreakdownDto(
                FiveStars: summary.Breakdown.FiveStars,
                FourStars: summary.Breakdown.FourStars,
                ThreeStars: summary.Breakdown.ThreeStars,
                TwoStars: summary.Breakdown.TwoStars,
                OneStar: summary.Breakdown.OneStar),
            Tier: summary.Tier);

    internal static PagedResult<RoomReviewDto> ToPagedDto(PagedResult<RoomReviewReadRow> rows)
    {
        var items = rows.Items.Select(ToDto).ToList();
        return new PagedResult<RoomReviewDto>(
            Items: items,
            TotalCount: rows.TotalCount,
            PageNumber: rows.PageNumber,
            PageSize: rows.PageSize);
    }
}
