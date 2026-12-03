using System.Globalization;
using System.Text;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Chat;

/// <summary>
/// Shared participant-scoping (anti-IDOR) and keyset cursor helpers for chat use cases (US14, BR-CHT-02).
/// </summary>
internal static class ChatRulesHelper
{
    public const int MaxMessagePageSize = 50;

    public static string NormalizeConversationIdOrThrow(string conversationId)
    {
        if (string.IsNullOrWhiteSpace(conversationId))
        {
            throw new EntityNotFoundException(ProblemCodes.NotFound, "Conversation was not found.");
        }

        return conversationId.Trim();
    }

    public static async Task<Conversation> GetParticipantConversationOrThrowAsync(
        IConversationRepository conversationRepository,
        string conversationId,
        string userId,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        var normalizedConversationId = NormalizeConversationIdOrThrow(conversationId);

        return await conversationRepository
            .GetByIdForParticipantAsync(normalizedConversationId, userId.Trim(), ct)
            .ConfigureAwait(false)
            ?? throw new EntityNotFoundException(ProblemCodes.NotFound, "Conversation was not found.");
    }

    public static string EncodeCursor(DateTime sentAtUtc, string messageId)
    {
        var utcTicks = NormalizeUtc(sentAtUtc).Ticks;
        var raw = string.Concat(utcTicks.ToString(CultureInfo.InvariantCulture), "|", messageId);
        var bytes = Encoding.UTF8.GetBytes(raw);
        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    public static (DateTime SentAtUtc, string MessageId) DecodeCursor(string cursor)
    {
        if (string.IsNullOrWhiteSpace(cursor))
        {
            throw new DomainValidationException("Invalid pagination cursor.", ProblemCodes.ValidationFailed);
        }

        try
        {
            var base64 = cursor.Trim().Replace('-', '+').Replace('_', '/');
            var padding = (4 - base64.Length % 4) % 4;
            if (padding > 0)
            {
                base64 = string.Concat(base64, new string('=', padding));
            }

            var raw = Encoding.UTF8.GetString(Convert.FromBase64String(base64));
            var separatorIndex = raw.IndexOf('|');
            if (separatorIndex <= 0 || separatorIndex >= raw.Length - 1)
            {
                throw new DomainValidationException("Invalid pagination cursor.", ProblemCodes.ValidationFailed);
            }

            var ticksPart = raw[..separatorIndex];
            var idPart = raw[(separatorIndex + 1)..];
            if (!long.TryParse(ticksPart, NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
                || string.IsNullOrWhiteSpace(idPart))
            {
                throw new DomainValidationException("Invalid pagination cursor.", ProblemCodes.ValidationFailed);
            }

            return (new DateTime(ticks, DateTimeKind.Utc), idPart);
        }
        catch (FormatException)
        {
            throw new DomainValidationException("Invalid pagination cursor.", ProblemCodes.ValidationFailed);
        }
        catch (ArgumentOutOfRangeException)
        {
            throw new DomainValidationException("Invalid pagination cursor.", ProblemCodes.ValidationFailed);
        }
    }

    private static DateTime NormalizeUtc(DateTime value) =>
        value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };
}
