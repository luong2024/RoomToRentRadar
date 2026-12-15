using System.Globalization;
using System.Xml.Linq;
using BindableProperty = Microsoft.Maui.Controls.BindableProperty;
using RoomToRentRadar.Converters;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Resources.Strings;

namespace RoomToRentRadarUnitTests.Converters;

[TestFixture]
[NonParallelizable]
public class EnumLabelConverterTests
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    private CultureInfo _originalCulture = null!;
    private CultureInfo _originalUiCulture = null!;
    private CultureInfo? _originalDefaultCulture;
    private CultureInfo? _originalDefaultUiCulture;
    private CultureInfo? _originalResourceCulture;

    [SetUp]
    public void SetUp()
    {
        _originalCulture = Thread.CurrentThread.CurrentCulture;
        _originalUiCulture = Thread.CurrentThread.CurrentUICulture;
        _originalDefaultCulture = CultureInfo.DefaultThreadCurrentCulture;
        _originalDefaultUiCulture = CultureInfo.DefaultThreadCurrentUICulture;
        _originalResourceCulture = AppResources.Culture;
    }

    [TearDown]
    public void TearDown()
    {
        AppResources.Culture = _originalResourceCulture;
        CultureInfo.DefaultThreadCurrentCulture = _originalDefaultCulture;
        CultureInfo.DefaultThreadCurrentUICulture = _originalDefaultUiCulture;
        Thread.CurrentThread.CurrentCulture = _originalCulture;
        Thread.CurrentThread.CurrentUICulture = _originalUiCulture;
    }

    // EL-01
    [Test]
    public void Convert_RoomTypeBoardingRoom_EnglishCulture_ReturnsEnglishLabel()
    {
        var converter = new EnumLabelConverter();

        Assert.That(converter.Convert(RoomType.BoardingRoom, typeof(string), null, English), Is.EqualTo("Boarding room"));
    }

    // EL-02
    [Test]
    public void Convert_RoomTypeBoardingRoom_VietnameseCulture_ReturnsVietnameseLabel()
    {
        var converter = new EnumLabelConverter();

        Assert.That(converter.Convert(RoomType.BoardingRoom, typeof(string), null, Vietnamese), Is.EqualTo("Phòng trọ"));
    }

    // EL-03
    [TestCase(Amenity.WaterHeater, "Water heater", "Bình nóng lạnh")]
    [TestCase(Amenity.Wifi, "Wi-Fi", "Wi-Fi")]
    [TestCase(Amenity.AirConditioner, "Air conditioner", "Điều hòa")]
    [TestCase(Amenity.PrivateBathroom, "Private bathroom", "Vệ sinh khép kín")]
    public void Convert_Amenity_ReturnsLocalizedLabel(Amenity amenity, string englishLabel, string vietnameseLabel)
    {
        var converter = new EnumLabelConverter();

        Assert.That(converter.Convert(amenity, typeof(string), null, English), Is.EqualTo(englishLabel));
        Assert.That(converter.Convert(amenity, typeof(string), null, Vietnamese), Is.EqualTo(vietnameseLabel));
    }

    // EL-04
    [TestCase(SafetyFeature.Cctv, "CCTV at the entrance", "Camera giám sát tại lối vào")]
    [TestCase(SafetyFeature.SecureEntrance, "Secure entrance (fingerprint lock)", "Cửa an toàn (khóa vân tay / thẻ từ)")]
    [TestCase(SafetyFeature.FireSafety, "Fire extinguisher and emergency exit", "Bình chữa cháy & lối thoát hiểm")]
    [TestCase(SafetyFeature.OwnerOrGuardOnSite, "Owner lives on site", "Chủ trọ sống cùng khu trọ")]
    [TestCase(SafetyFeature.WellLitAccess, "Well-lit access path", "Lối vào có đèn chiếu sáng ban đêm")]
    public void Convert_SafetyFeature_ReturnsLocalizedLabel(SafetyFeature feature, string englishLabel, string vietnameseLabel)
    {
        var converter = new EnumLabelConverter();

        Assert.That(converter.Convert(feature, typeof(string), null, English), Is.EqualTo(englishLabel));
        Assert.That(converter.Convert(feature, typeof(string), null, Vietnamese), Is.EqualTo(vietnameseLabel));
    }

    // EL-05
    [Test]
    public void Convert_NullAndUnsetValue_ReturnsFallbackValue()
    {
        var converter = new EnumLabelConverter();
        IValueConverter single = converter;
        var multi = (IMultiValueConverter)converter;

        Assert.Multiple(() =>
        {
            Assert.That(single.Convert(null, typeof(string), null, English), Is.EqualTo(CultureFormatting.FallbackValue));
            Assert.That(single.Convert(BindableProperty.UnsetValue, typeof(string), null, English), Is.EqualTo(CultureFormatting.FallbackValue));
            Assert.That(multi.Convert(null!, typeof(string), null!, English), Is.EqualTo(CultureFormatting.FallbackValue));
            Assert.That(multi.Convert([], typeof(string), null!, English), Is.EqualTo(CultureFormatting.FallbackValue));
            Assert.That(multi.Convert([null!, English], typeof(string), null!, English), Is.EqualTo(CultureFormatting.FallbackValue));
            Assert.That(multi.Convert([BindableProperty.UnsetValue, English], typeof(string), null!, English), Is.EqualTo(CultureFormatting.FallbackValue));
        });
    }

    // EL-06
    [TestCase("BoardingRoom")]
    [TestCase(42)]
    [TestCase(true)]
    [TestCase(DayOfWeek.Monday)]
    [TestCase((RoomType)999)]
    [TestCase(ListingStatus.Available)]
    public void Convert_UnsupportedInput_ReturnsFallbackValueWithoutThrowing(object unsupported)
    {
        var converter = new EnumLabelConverter();
        var multi = (IMultiValueConverter)converter;

        Assert.Multiple(() =>
        {
            Assert.That(converter.Convert(unsupported, typeof(string), null, English), Is.EqualTo(CultureFormatting.FallbackValue));
            Assert.That(multi.Convert([unsupported, Vietnamese], typeof(string), null!, English), Is.EqualTo(CultureFormatting.FallbackValue));
        });
    }

    // EL-07
    [Test]
    public void GetLocalizedLabel_CultureWithoutTranslation_FallsBackToEnglish()
    {
        var french = CultureInfo.GetCultureInfo("fr-FR");
        var converter = new EnumLabelConverter();

        Assert.That(EnumLabelConverter.GetLocalizedLabel("RoomType_BoardingRoom", french), Is.EqualTo("Boarding room"));
        Assert.That(converter.Convert(RoomType.BoardingRoom, typeof(string), null, french), Is.EqualTo("Boarding room"));
    }

    // EL-08
    [Test]
    public void GetLocalizedLabel_KeyMissingInBothLanguages_ReturnsFallbackNotBracketedKey()
    {
        var label = EnumLabelConverter.GetLocalizedLabel("T00_18_Missing_Key_For_Test", Vietnamese);

        Assert.Multiple(() =>
        {
            Assert.That(label, Is.EqualTo(CultureFormatting.FallbackValue));
            Assert.That(label, Is.Not.Empty);
            Assert.That(label, Does.Not.StartWith("["));
            Assert.That(label, Does.Not.Contain("T00_18_Missing_Key_For_Test"));
        });
    }

    // EL-09
    [Test]
    public void Convert_CultureSwitch_SameInstance_ReturnsLabelForActiveCulture()
    {
        var converter = new EnumLabelConverter();
        var multi = (IMultiValueConverter)converter;

        LocalizedStrings.Instance.SetCulture(English);
        Assert.That(converter.Convert(RoomType.BoardingRoom, typeof(string), null, CultureInfo.CurrentCulture), Is.EqualTo("Boarding room"));

        LocalizedStrings.Instance.SetCulture(Vietnamese);
        Assert.That(converter.Convert(RoomType.BoardingRoom, typeof(string), null, CultureInfo.CurrentCulture), Is.EqualTo("Phòng trọ"));

        // MultiBinding [enum, culture] reflects the supplied culture value on the same stateless instance.
        Assert.That(multi.Convert([RoomType.BoardingRoom, Vietnamese], typeof(string), null!, English), Is.EqualTo("Phòng trọ"));
        Assert.That(multi.Convert([RoomType.BoardingRoom, English], typeof(string), null!, Vietnamese), Is.EqualTo("Boarding room"));

        // An unset or absent culture value falls back to the parameter/culture like the other converters.
        Assert.That(multi.Convert([RoomType.BoardingRoom, BindableProperty.UnsetValue], typeof(string), Vietnamese, English), Is.EqualTo("Phòng trọ"));
        Assert.That(multi.Convert([RoomType.BoardingRoom], typeof(string), Vietnamese, English), Is.EqualTo("Phòng trọ"));
    }

    // EL-10
    [Test]
    public void Convert_ExplicitCulture_OverridesThreadCulture()
    {
        LocalizedStrings.Instance.SetCulture(Vietnamese);
        var converter = new EnumLabelConverter();

        Assert.That(CultureInfo.CurrentCulture.Name, Is.EqualTo("vi-VN"));
        Assert.That(converter.Convert(RoomType.BoardingRoom, typeof(string), null, English), Is.EqualTo("Boarding room"));
        Assert.That(converter.Convert(RoomType.BoardingRoom, typeof(string), Vietnamese, English), Is.EqualTo("Phòng trọ"));
    }

    // EL-11
    [Test]
    public void ConvertBack_WhenInvoked_ThrowsNotSupportedException()
    {
        var converter = new EnumLabelConverter();
        var multi = (IMultiValueConverter)converter;

        Assert.Multiple(() =>
        {
            Assert.Throws<NotSupportedException>(() => converter.ConvertBack("Boarding room", typeof(object), null, English));
            Assert.Throws<NotSupportedException>(() => multi.ConvertBack("Boarding room", [typeof(object)], null!, English));
        });
    }

    // EL-12
    [Test]
    public void TryGetResourceKey_AllSupportedEnumValues_MapToKeysPresentInBothResx()
    {
        var (englishResx, vietnameseResx) = LoadBothResx();
        var roomTypes = Enum.GetValues<RoomType>();
        var amenities = Enum.GetValues<Amenity>();
        var safetyFeatures = Enum.GetValues<SafetyFeature>();

        Assert.That(roomTypes.Length, Is.EqualTo(4));
        Assert.That(amenities.Length, Is.EqualTo(15));
        Assert.That(safetyFeatures.Length, Is.EqualTo(5));

        var failures = new List<string>();
        foreach (var value in roomTypes.Cast<object>()
                     .Concat(amenities.Cast<object>())
                     .Concat(safetyFeatures.Cast<object>()))
        {
            if (!EnumLabelConverter.TryGetResourceKey(value, out var resourceKey))
            {
                failures.Add($"Unmapped {value.GetType().Name}.{value}");
                continue;
            }

            if (!englishResx.TryGetValue(resourceKey, out var englishValue) || string.IsNullOrWhiteSpace(englishValue))
            {
                failures.Add($"Missing English value for {resourceKey}");
            }

            if (!vietnameseResx.TryGetValue(resourceKey, out var vietnameseValue) || string.IsNullOrWhiteSpace(vietnameseValue))
            {
                failures.Add($"Missing Vietnamese value for {resourceKey}");
            }
        }

        Assert.That(failures, Is.Empty, string.Join("; ", failures));
    }

    private static (Dictionary<string, string> English, Dictionary<string, string> Vietnamese) LoadBothResx()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var enPath = Path.Combine(dir.FullName, "RoomToRentRadar", "Resources", "Strings", "AppResources.resx");
            var viPath = Path.Combine(dir.FullName, "RoomToRentRadar", "Resources", "Strings", "AppResources.vi.resx");
            if (File.Exists(enPath) && File.Exists(viPath))
            {
                return (LoadResx(enPath), LoadResx(viPath));
            }

            dir = dir.Parent;
        }

        Assert.Fail("AppResources.resx files were not found.");
        return default;
    }

    private static Dictionary<string, string> LoadResx(string path) =>
        XDocument.Load(path)
            .Descendants("data")
            .Select(data => (Name: data.Attribute("name")?.Value, Value: data.Element("value")?.Value))
            .Where(data => !string.IsNullOrEmpty(data.Name))
            .ToDictionary(data => data.Name!, data => data.Value ?? string.Empty);
}
