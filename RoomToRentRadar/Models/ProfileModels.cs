using System.Windows.Input;

namespace RoomToRentRadar.Models;

public sealed class ProfileInfoRow(string label, string value)
{
    public string Label { get; } = label;

    public string Value { get; } = value;
}

public sealed class UserSettings
{
    public bool NotificationsEnabled { get; set; } = true;

    public bool NewListingsEnabled { get; set; } = true;

    public bool ShowPhoneEnabled { get; set; }

    public bool AllowMessagesEnabled { get; set; } = true;
}

public sealed class ProfileMenuItem(
    string title,
    string description,
    string icon,
    string automationId,
    ICommand command,
    bool isComingSoon = false)
{
    public string Title { get; } = title;

    public string Description { get; } = description;

    public string Icon { get; } = icon;

    public string AutomationId { get; } = automationId;

    public ICommand Command { get; } = command;

    public bool IsComingSoon { get; } = isComingSoon;
}
