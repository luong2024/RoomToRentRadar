using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Shared.Chat;
using RoomToRentRadar.Shared.Pagination;

namespace RoomToRentRadar.SqliteDataAccess.Repositories;

public sealed class ChatRepository(AppDbContext dbContext) : IChatRepository
{
    public Task<ChatConversation?> GetConversationByIdAsync(
        Guid conversationId,
        CancellationToken cancellationToken)
    {
        return dbContext.ChatConversations
            .Include(c => c.Listing!)
                .ThenInclude(l => l.Photos)
            .Include(c => c.Student)
            .Include(c => c.Landlord)
            .FirstOrDefaultAsync(c => c.Id == conversationId, cancellationToken);
    }

    public Task<ChatConversation?> GetConversationByListingAndStudentAsync(
        Guid listingId,
        Guid studentId,
        CancellationToken cancellationToken)
    {
        return dbContext.ChatConversations
            .Include(c => c.Listing!)
                .ThenInclude(l => l.Photos)
            .Include(c => c.Student)
            .Include(c => c.Landlord)
            .FirstOrDefaultAsync(
                c => c.ListingId == listingId && c.StudentId == studentId,
                cancellationToken);
    }

    public Task<Listing?> GetListingForChatAsync(
        Guid listingId,
        CancellationToken cancellationToken)
    {
        return dbContext.Listings
            .AsNoTracking()
            .Include(l => l.Photos)
            .Include(l => l.Amenities)
            .Include(l => l.Rules)
            .Include(l => l.HouseRules)
            .FirstOrDefaultAsync(l => l.Id == listingId, cancellationToken);
    }

    public async Task<PagedResult<ChatConversationSummaryDto>> GetConversationsForUserAsync(
        Guid userId,
        bool asLandlord,
        ChatConversationStatus? status,
        Guid? listingId,
        string? cursor,
        int limit,
        CancellationToken cancellationToken)
    {
        var query = dbContext.ChatConversations
            .AsNoTracking()
            .Where(c => asLandlord ? c.LandlordId == userId : c.StudentId == userId);

        if (status.HasValue)
        {
            query = query.Where(c => c.Status == status.Value);
        }

        if (listingId.HasValue)
        {
            query = query.Where(c => c.ListingId == listingId.Value);
        }

        if (TryDecodeCursor(cursor, out var cursorTimestamp, out var cursorId))
        {
            query = query.Where(c =>
                c.LastMessageAt < cursorTimestamp ||
                (c.LastMessageAt == cursorTimestamp && c.Id.CompareTo(cursorId) < 0));
        }

        var rows = await query
            .OrderByDescending(c => c.LastMessageAt)
            .ThenByDescending(c => c.Id)
            .Take(limit + 1)
            .Select(c => new
            {
                c.Id,
                c.ListingId,
                ListingTitle = c.Listing != null ? c.Listing.Title : "Phòng trọ",
                ThumbnailUrl = c.Listing != null
                    ? c.Listing.Photos
                        .OrderByDescending(p => p.IsCover)
                        .ThenBy(p => p.SortOrder)
                        .Select(p => p.ThumbUrl ?? p.Url)
                        .FirstOrDefault()
                    : null,
                c.StudentId,
                StudentName = c.Student != null ? c.Student.DisplayName : "Sinh viên",
                c.LandlordId,
                LandlordName = c.Landlord != null
                    ? c.Landlord.DisplayName
                    : (c.Listing != null && c.Listing.LandlordName != "" ? c.Listing.LandlordName : "Chủ nhà"),
                c.Status,
                c.HandoffReason,
                c.HandoffRequestedAt,
                c.LastMessageAt,
                LastMessage = c.Messages
                    .OrderByDescending(m => m.CreatedAt)
                    .ThenByDescending(m => m.Id)
                    .Select(m => new { m.Content, m.SenderRole })
                    .FirstOrDefault()
            })
            .ToListAsync(cancellationToken);

        var hasMore = rows.Count > limit;
        var pageItems = hasMore ? rows.Take(limit).ToList() : rows;

        var items = pageItems.Select(r => new ChatConversationSummaryDto(
            r.Id,
            r.ListingId,
            r.ListingTitle,
            r.ThumbnailUrl,
            r.StudentId,
            r.StudentName,
            r.LandlordId,
            r.LandlordName,
            r.Status,
            r.HandoffReason,
            r.HandoffRequestedAt,
            r.LastMessage?.Content,
            r.LastMessage?.SenderRole,
            r.LastMessageAt)).ToList();

        var nextCursor = hasMore && pageItems.Count > 0
            ? EncodeCursor(pageItems[^1].LastMessageAt, pageItems[^1].Id)
            : null;

        return new PagedResult<ChatConversationSummaryDto>(
            items,
            new PaginationInfo(limit, nextCursor, hasMore));
    }

    public async Task<PagedResult<ChatMessageDto>> GetMessagesAsync(
        Guid conversationId,
        string? cursor,
        int limit,
        CancellationToken cancellationToken)
    {
        var query = dbContext.ChatMessages
            .AsNoTracking()
            .Where(m => m.ConversationId == conversationId);

        if (TryDecodeCursor(cursor, out var cursorTimestamp, out var cursorId))
        {
            query = query.Where(m =>
                m.CreatedAt < cursorTimestamp ||
                (m.CreatedAt == cursorTimestamp && m.Id.CompareTo(cursorId) < 0));
        }

        var rows = await query
            .OrderByDescending(m => m.CreatedAt)
            .ThenByDescending(m => m.Id)
            .Take(limit + 1)
            .ToListAsync(cancellationToken);

        var hasMore = rows.Count > limit;
        var pageRows = hasMore ? rows.Take(limit).ToList() : rows;
        var nextCursor = hasMore && pageRows.Count > 0
            ? EncodeCursor(pageRows[^1].CreatedAt, pageRows[^1].Id)
            : null;

        pageRows.Reverse();

        var items = pageRows.Select(m => new ChatMessageDto(
            m.Id,
            m.ConversationId,
            m.SenderRole,
            m.SenderUserId,
            m.SenderName,
            m.Content,
            m.SuggestedHandoff,
            m.CreatedAt)).ToList();

        return new PagedResult<ChatMessageDto>(
            items,
            new PaginationInfo(limit, nextCursor, hasMore));
    }

    public async Task<IReadOnlyList<ChatMessage>> GetRecentMessagesAsync(
        Guid conversationId,
        int limit,
        CancellationToken cancellationToken)
    {
        var rows = await dbContext.ChatMessages
            .AsNoTracking()
            .Where(m => m.ConversationId == conversationId)
            .OrderByDescending(m => m.CreatedAt)
            .ThenByDescending(m => m.Id)
            .Take(limit)
            .ToListAsync(cancellationToken);

        rows.Reverse();
        return rows;
    }

    public async Task<bool> TryCreateConversationAsync(
        ChatConversation conversation,
        ChatMessage welcomeMessage,
        CancellationToken cancellationToken)
    {
        dbContext.ChatConversations.Add(conversation);
        dbContext.ChatMessages.Add(welcomeMessage);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException ex) when (IsConversationUniqueViolation(ex))
        {
            dbContext.Entry(welcomeMessage).State = EntityState.Detached;
            dbContext.Entry(conversation).State = EntityState.Detached;
            return false;
        }
    }

    public void AddMessage(ChatMessage message) =>
        dbContext.ChatMessages.Add(message);

    private static bool IsConversationUniqueViolation(DbUpdateException exception)
    {
        if (exception.InnerException is not SqliteException sqliteException)
        {
            return false;
        }

        const int sqliteConstraint = 19;
        const int sqliteConstraintUnique = 2067;
        return sqliteException.SqliteErrorCode == sqliteConstraint
            && (sqliteException.SqliteExtendedErrorCode == sqliteConstraintUnique
                || sqliteException.Message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase))
            && (sqliteException.Message.Contains("chat_conversations.listing_id", StringComparison.OrdinalIgnoreCase)
                || sqliteException.Message.Contains("ux_chat_conversations_listing_student", StringComparison.OrdinalIgnoreCase));
    }

    private static string EncodeCursor(DateTime timestampUtc, Guid id)
    {
        var raw = $"{timestampUtc.ToUniversalTime().Ticks}|{id:N}";
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(raw));
    }

    private static bool TryDecodeCursor(string? cursor, out DateTime timestampUtc, out Guid id)
    {
        timestampUtc = default;
        id = Guid.Empty;
        if (string.IsNullOrWhiteSpace(cursor))
        {
            return false;
        }

        try
        {
            var raw = Encoding.UTF8.GetString(Convert.FromBase64String(cursor));
            var parts = raw.Split('|');
            if (parts.Length != 2 ||
                !long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ticks) ||
                !Guid.TryParseExact(parts[1], "N", out id))
            {
                return false;
            }

            timestampUtc = new DateTime(ticks, DateTimeKind.Utc);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
