using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Resources.Strings;

namespace RoomToRentRadar.Pages.Controls.Common;

public enum RadaBadgeType
{
    Verified,
    Available,
    AlmostFull,
    Full,
    Custom
}

public partial class RadaBadge : ContentView
{
    private bool _hasExplicitText;

    public static readonly BindableProperty TextProperty =
        BindableProperty.Create(nameof(Text), typeof(string), typeof(RadaBadge), string.Empty,
            propertyChanged: (b, o, n) => ((RadaBadge)b).OnTextChanged((string?)n));

    public static readonly BindableProperty TypeProperty =
        BindableProperty.Create(nameof(Type), typeof(RadaBadgeType), typeof(RadaBadge), RadaBadgeType.Verified,
            propertyChanged: (b, o, n) => ((RadaBadge)b).ApplyBadgeType());

    public static readonly BindableProperty BadgeColorProperty =
        BindableProperty.Create(nameof(BadgeColor), typeof(Color), typeof(RadaBadge), Colors.Transparent);

    public static readonly BindableProperty BadgeTextColorProperty =
        BindableProperty.Create(nameof(BadgeTextColor), typeof(Color), typeof(RadaBadge), Colors.Transparent);

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public RadaBadgeType Type
    {
        get => (RadaBadgeType)GetValue(TypeProperty);
        set => SetValue(TypeProperty, value);
    }

    public Color BadgeColor
    {
        get => (Color)GetValue(BadgeColorProperty);
        set => SetValue(BadgeColorProperty, value);
    }

    public Color BadgeTextColor
    {
        get => (Color)GetValue(BadgeTextColorProperty);
        set => SetValue(BadgeTextColorProperty, value);
    }

    public RadaBadge()
    {
        InitializeComponent();
        ApplyBadgeType();
        _ = new WeakLocalizationSubscription<RadaBadge>(this, static badge => badge.RefreshDefaultText());
    }

    private void OnTextChanged(string? newValue)
    {
        if (!string.IsNullOrEmpty(newValue) && newValue != DefaultTextForType(Type))
        {
            _hasExplicitText = true;
        }
    }

    private void ApplyBadgeType()
    {
        switch (Type)
        {
            case RadaBadgeType.Verified:
                SetDynamicResource(BadgeColorProperty, "ActionAccentLight");
                SetDynamicResource(BadgeTextColorProperty, "ActionPrimaryLight");
                break;

            case RadaBadgeType.Available:
                SetDynamicResource(BadgeColorProperty, "SurfaceSubtleLight");
                SetDynamicResource(BadgeTextColorProperty, "StatusSuccessTextLight");
                break;

            case RadaBadgeType.AlmostFull:
                SetDynamicResource(BadgeColorProperty, "SurfaceSubtleLight");
                SetDynamicResource(BadgeTextColorProperty, "StatusWarningTextLight");
                break;

            case RadaBadgeType.Full:
                SetDynamicResource(BadgeColorProperty, "SurfaceSubtleLight");
                SetDynamicResource(BadgeTextColorProperty, "StatusDangerLight");
                break;

            case RadaBadgeType.Custom:
                return;
        }

        RefreshDefaultText();
    }

    private void RefreshDefaultText()
    {
        if (Type != RadaBadgeType.Custom && (!_hasExplicitText || string.IsNullOrEmpty(Text)))
        {
            Text = DefaultTextForType(Type);
        }
    }

    private static string DefaultTextForType(RadaBadgeType type) => type switch
    {
        RadaBadgeType.Verified => AppResources.GetString("Badge_Verified"),
        RadaBadgeType.Available => AppResources.GetString("Badge_Available"),
        RadaBadgeType.AlmostFull => AppResources.GetString("Badge_AlmostFull"),
        RadaBadgeType.Full => AppResources.GetString("Badge_Full"),
        _ => string.Empty
    };
}
