using System.Globalization;
using System.Net.Mail;
using System.Text;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Api.Models;
using RoomToRentRadar.Api.Repositories;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Services.Support;

public interface ISupportFeedbackService
{
    /// <summary>Lưu góp ý và chuyển tới hộp thư hỗ trợ.</summary>
    /// <exception cref="RequestValidationException">Email / nội dung không hợp lệ.</exception>
    /// <exception cref="SupportFeedbackRateLimitException">Gửi quá nhiều góp ý trong thời gian ngắn.</exception>
    Task<SupportFeedbackResponse> SubmitAsync(
        SupportFeedbackRequest request,
        string? userId,
        CancellationToken cancellationToken = default);

    /// <summary>FAQ, lọc theo từ khóa (không phân biệt dấu/hoa thường) và nhóm.</summary>
    /// <exception cref="RequestValidationException">Nhóm FAQ không hợp lệ.</exception>
    IReadOnlyList<SupportFaqItemDto> GetFaq(string? query, string? category);

    SupportContactInfoDto GetContactInfo();

    /// <summary>Hộp thư góp ý cho Moderator/Admin, mới nhất trước.</summary>
    Task<SupportFeedbackInboxResponse> GetInboxAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// US15 / T15.2 — API góp ý (form "Gmail góp ý") và FAQ cho Support Center.
/// AC3: hotline/Zalo, FAQ, lối tắt báo cáo tin; AC4: validate email/nội dung và gửi tới hộp thư hỗ trợ.
/// </summary>
public sealed class SupportFeedbackService(
    ISupportFeedbackRepository repository,
    ISupportInboxSender inboxSender,
    IOptions<SupportOptions> options,
    TimeProvider timeProvider,
    ILogger<SupportFeedbackService> logger) : ISupportFeedbackService
{
    public const string ConfirmationMessage = "Cảm ơn bạn! Góp ý đã được gửi tới bộ phận hỗ trợ RoomToRentRadar.";
    public const string QueuedMessage = "Cảm ơn bạn! Góp ý đã được ghi nhận và sẽ được chuyển tới bộ phận hỗ trợ sớm.";

    private readonly SupportOptions _options = options.Value;

    public async Task<SupportFeedbackResponse> SubmitAsync(
        SupportFeedbackRequest request,
        string? userId,
        CancellationToken cancellationToken = default)
    {
        var email = NormalizeEmail(request.Email);
        var content = NormalizeContent(request.Content);
        var now = timeProvider.GetUtcNow();

        await EnsureWithinRateLimitAsync(email, now, cancellationToken);

        var feedback = new SupportFeedbackDocument
        {
            Email = email,
            Content = content,
            UserId = string.IsNullOrWhiteSpace(userId) ? null : userId.Trim(),
            CreatedAt = now
        };

        try
        {
            await inboxSender.SendAsync(feedback, _options.InboxEmail, cancellationToken);
            feedback.Status = SupportFeedbackStatus.Received;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Không làm mất góp ý khi hộp thư lỗi: lưu trạng thái Queued để gửi lại.
            logger.LogWarning(ex, "Không chuyển được góp ý {TicketId} tới hộp thư hỗ trợ; xếp hàng gửi lại.", feedback.Id);
            feedback.Status = SupportFeedbackStatus.Queued;
        }

        await repository.AddAsync(feedback, cancellationToken);

        return new SupportFeedbackResponse
        {
            TicketId = feedback.Id,
            Status = feedback.Status,
            CreatedAt = feedback.CreatedAt,
            Message = feedback.Status == SupportFeedbackStatus.Received ? ConfirmationMessage : QueuedMessage
        };
    }

    public IReadOnlyList<SupportFaqItemDto> GetFaq(string? query, string? category)
    {
        var categoryFilter = ResolveCategory(category);
        var keyword = Fold(query);

        return SupportFaqCatalog.Items
            .Where(i => categoryFilter is null || i.Category == categoryFilter)
            .Where(i => keyword.Length == 0
                        || Fold(i.Question).Contains(keyword, StringComparison.Ordinal)
                        || Fold(i.Answer).Contains(keyword, StringComparison.Ordinal))
            .ToList();
    }

    public SupportContactInfoDto GetContactInfo() => new()
    {
        Hotline = _options.Hotline,
        HotlineHours = _options.HotlineHours,
        Zalo = _options.Zalo,
        SupportEmail = _options.InboxEmail
    };

    public async Task<SupportFeedbackInboxResponse> GetInboxAsync(CancellationToken cancellationToken = default)
    {
        var items = (await repository.GetAllAsync(cancellationToken))
            .OrderByDescending(f => f.CreatedAt)
            .Select(f => new SupportFeedbackTicketDto
            {
                TicketId = f.Id,
                Email = f.Email,
                Content = f.Content,
                UserId = f.UserId,
                Status = f.Status,
                CreatedAt = f.CreatedAt
            })
            .ToList();

        return new SupportFeedbackInboxResponse { TotalCount = items.Count, Items = items };
    }

    private async Task EnsureWithinRateLimitAsync(string email, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var windowStart = now.AddMinutes(-Math.Max(1, _options.RateLimitWindowMinutes));
        var recent = (await repository.GetByEmailAsync(email, cancellationToken))
            .Count(f => f.CreatedAt > windowStart);

        if (recent >= Math.Max(1, _options.MaxFeedbackPerWindow))
        {
            throw new SupportFeedbackRateLimitException(
                $"Bạn đã gửi {recent} góp ý trong {_options.RateLimitWindowMinutes} phút qua. Vui lòng thử lại sau.");
        }
    }

    private static string NormalizeEmail(string? email)
    {
        var trimmed = email?.Trim() ?? string.Empty;
        if (trimmed.Length is 0 or > SupportFeedbackRequest.MaxEmailLength || !IsValidEmail(trimmed))
        {
            throw RequestValidationException.For("email", "Email không hợp lệ (ví dụ: tenban@gmail.com).");
        }

        return trimmed.ToLowerInvariant();
    }

    private static bool IsValidEmail(string value)
    {
        // MailAddress chấp nhận cả "Tên <a@b>" => bắt buộc chuỗi gốc chính là địa chỉ, và domain phải có dấu chấm.
        if (!MailAddress.TryCreate(value, out var address) || address.Address != value)
        {
            return false;
        }

        var domain = address.Host;
        return domain.Contains('.') && !domain.StartsWith('.') && !domain.EndsWith('.');
    }

    private static string NormalizeContent(string? content)
    {
        var trimmed = content?.Trim() ?? string.Empty;
        return trimmed.Length is < SupportFeedbackRequest.MinContentLength or > SupportFeedbackRequest.MaxContentLength
            ? throw RequestValidationException.For(
                "content",
                $"Nội dung góp ý cần từ {SupportFeedbackRequest.MinContentLength} đến {SupportFeedbackRequest.MaxContentLength} ký tự.")
            : trimmed;
    }

    private static string? ResolveCategory(string? category)
    {
        if (string.IsNullOrWhiteSpace(category))
        {
            return null;
        }

        var folded = Fold(category);
        return SupportFaqCatalog.Categories.FirstOrDefault(c => Fold(c) == folded)
            ?? throw RequestValidationException.For(
                "category",
                $"Nhóm '{category}' không hợp lệ. Chọn một trong: {string.Join(", ", SupportFaqCatalog.Categories)}.");
    }

    /// <summary>Bỏ dấu tiếng Việt + chữ thường để tìm "phong" khớp "Phòng".</summary>
    private static string Fold(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(text.Length);
        foreach (var ch in text.Trim().Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(ch == 'đ' || ch == 'Đ' ? 'd' : char.ToLowerInvariant(ch));
            }
        }

        return builder.ToString().Normalize(NormalizationForm.FormC);
    }
}
