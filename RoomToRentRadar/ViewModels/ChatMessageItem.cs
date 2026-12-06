using RoomToRentRadar.Shared.Chat;

namespace RoomToRentRadar.ViewModels;

public sealed class ChatMessageItem
{
    public ChatMessageItem(ChatMessageDto dto, bool isMine)
    {
        Id = dto.Id;
        SenderRole = dto.SenderRole;
        SenderName = dto.SenderName;
        Content = dto.Content;
        SuggestedHandoff = dto.SuggestedHandoff;
        CreatedAt = dto.CreatedAt;
        IsMine = isMine;
    }

    public Guid Id { get; }
    public ChatSenderRole SenderRole { get; }
    public string SenderName { get; }
    public string Content { get; }
    public bool SuggestedHandoff { get; }
    public DateTime CreatedAt { get; }
    public bool IsMine { get; }

    public bool IsIncoming => !IsMine && !IsSystem;
    public bool IsAi => SenderRole == ChatSenderRole.AiAssistant;
    public bool IsLandlord => SenderRole == ChatSenderRole.Landlord;
    public bool IsSystem => SenderRole == ChatSenderRole.System;

    public string RoleBadgeText => SenderRole switch
    {
        ChatSenderRole.AiAssistant => "Trợ lý AI",
        ChatSenderRole.Landlord => "Chủ nhà",
        ChatSenderRole.Student => "Sinh viên",
        _ => string.Empty
    };

    public string TimeText => CreatedAt.ToLocalTime().ToString("HH:mm");
}
