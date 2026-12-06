using System;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace RoomToRentRadar.Models;

public class ListingPhotoDraftModel : ObservableObject
{
    private bool _is360;
    private int _order;

    public string Id { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = "image/jpeg";
    public long SizeBytes { get; set; }
    public string LocalPathOrUrl { get; set; } = string.Empty;

    public bool Is360
    {
        get => _is360;
        set
        {
            if (SetProperty(ref _is360, value))
            {
                OnPropertyChanged(nameof(Badge360Text));
                OnPropertyChanged(nameof(Badge360BackgroundHex));
                OnPropertyChanged(nameof(Badge360TextColorHex));
            }
        }
    }

    public int Order
    {
        get => _order;
        set
        {
            if (SetProperty(ref _order, value))
            {
                OnPropertyChanged(nameof(DisplayTitle));
            }
        }
    }

    public string DisplayTitle => $"#{Order} • {FileName}";

    public string FormattedSize => SizeBytes >= 1024 * 1024
        ? string.Format(CultureInfo.GetCultureInfo("vi-VN"), "{0:0.0} MB", SizeBytes / (1024.0 * 1024.0))
        : string.Format(CultureInfo.GetCultureInfo("vi-VN"), "{0:0} KB", Math.Max(1, SizeBytes / 1024.0));

    public string Badge360Text => Is360 ? "360° VR" : "Ảnh thường";

    public string Badge360BackgroundHex => Is360 ? "#0F172A" : "#F1F5F9";

    public string Badge360TextColorHex => Is360 ? "#FFFFFF" : "#334155";
}

public class SelectableAmenityModel : ObservableObject
{
    private bool _isSelected;

    public string Code { get; set; } = string.Empty;
    public string Icon { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string DisplayText => string.IsNullOrEmpty(Icon) ? Label : $"{Icon} {Label}";

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value))
            {
                OnPropertyChanged(nameof(ChipBackgroundHex));
                OnPropertyChanged(nameof(ChipTextColorHex));
                OnPropertyChanged(nameof(ChipStrokeHex));
            }
        }
    }

    public string ChipBackgroundHex => IsSelected ? "#0F172A" : "#F8FAFC";
    public string ChipTextColorHex => IsSelected ? "#FFFFFF" : "#334155";
    public string ChipStrokeHex => IsSelected ? "#0F172A" : "#CBD5E1";
}

public class ListingRoomTypeOptionModel : ObservableObject
{
    private bool _isSelected;

    public string Value { get; set; } = string.Empty;
    public string Icon { get; set; } = string.Empty;
    public string DisplayName => string.IsNullOrEmpty(Icon) ? Value : $"{Icon} {Value}";

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value))
            {
                OnPropertyChanged(nameof(ChipBackgroundHex));
                OnPropertyChanged(nameof(ChipTextColorHex));
            }
        }
    }

    public string ChipBackgroundHex => IsSelected ? "#0F172A" : "#F8FAFC";
    public string ChipTextColorHex => IsSelected ? "#FFFFFF" : "#334155";
}
