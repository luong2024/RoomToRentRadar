using System.Globalization;
using RoomToRentRadar.Converters;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadarUnitTests.Converters;

[TestFixture]
public class CultureAwareConverterEdgeCaseTests
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    [TestCase("vi-VN", "Phòng trọ")]
    [TestCase("en-US", "Boarding room")]
    [TestCase("  vi-VN  ", "Phòng trọ")]
    public void EnumLabelConverter_StringCultureParameter_ResolvesLocalizedLabel(string cultureCode, string expected)
    {
        var converter = new EnumLabelConverter();

        var result = converter.Convert(RoomType.BoardingRoom, typeof(string), cultureCode, English);

        Assert.That(result, Is.EqualTo(expected));
    }

    [Test]
    public void EnumLabelConverter_InvalidCultureCodeParameter_FallsBackToBindingCulture()
    {
        var converter = new EnumLabelConverter();

        var result = converter.Convert(RoomType.BoardingRoom, typeof(string), "xx-INVALID-CULTURE", Vietnamese);

        Assert.That(result, Is.EqualTo("Phòng trọ"));
    }

    [Test]
    public void EnumLabelConverter_MultiValueWithStringCulture_UsesProvidedCultureCode()
    {
        var converter = (IMultiValueConverter)new EnumLabelConverter();

        var viResult = converter.Convert([Amenity.AirConditioner, "vi-VN"], typeof(string), "en-US", English);
        var enResult = converter.Convert([Amenity.AirConditioner, "en-US"], typeof(string), "vi-VN", Vietnamese);

        Assert.Multiple(() =>
        {
            Assert.That(viResult, Is.EqualTo("Điều hòa"));
            Assert.That(enResult, Is.EqualTo("Air conditioner"));
        });
    }

    [Test]
    public void EnumLabelConverter_NullableEnums_HandleValueAndNullSafely()
    {
        var converter = new EnumLabelConverter();
        RoomType? someRoom = RoomType.MiniApartment;
        RoomType? nullRoom = null;
        Amenity? nullAmenity = null;
        SafetyFeature? nullSafety = null;

        Assert.Multiple(() =>
        {
            Assert.That(converter.Convert(someRoom, typeof(string), null, English), Is.EqualTo("Mini apartment"));
            Assert.That(converter.Convert(nullRoom, typeof(string), null, English), Is.EqualTo(CultureFormatting.FallbackValue));
            Assert.That(converter.Convert(nullAmenity, typeof(string), null, Vietnamese), Is.EqualTo(CultureFormatting.FallbackValue));
            Assert.That(converter.Convert(nullSafety, typeof(string), null, Vietnamese), Is.EqualTo(CultureFormatting.FallbackValue));
        });
    }

    [Test]
    public void EnumLabelConverter_OutOfRangeAmenityAndSafetyFeature_ReturnFallbackWithoutThrowing()
    {
        var converter = new EnumLabelConverter();

        Assert.Multiple(() =>
        {
            Assert.That(converter.Convert((Amenity)999, typeof(string), null, English), Is.EqualTo(CultureFormatting.FallbackValue));
            Assert.That(converter.Convert((SafetyFeature)999, typeof(string), null, Vietnamese), Is.EqualTo(CultureFormatting.FallbackValue));
        });
    }

    [Test]
    public void InverseBoolConverter_NullableBool_HandlesValuesFailSafely()
    {
        var converter = new InverseBoolConverter();
        bool? trueValue = true;
        bool? falseValue = false;
        bool? nullValue = null;

        Assert.Multiple(() =>
        {
            Assert.That(converter.Convert(trueValue, typeof(bool), null, English), Is.EqualTo(false));
            Assert.That(converter.Convert(falseValue, typeof(bool), null, English), Is.EqualTo(true));
            Assert.That(converter.Convert(nullValue, typeof(bool), null, English), Is.EqualTo(false));
            Assert.That(converter.ConvertBack(trueValue, typeof(bool), null, Vietnamese), Is.EqualTo(false));
            Assert.That(converter.ConvertBack(falseValue, typeof(bool), null, Vietnamese), Is.EqualTo(true));
            Assert.That(converter.ConvertBack(nullValue, typeof(bool), null, Vietnamese), Is.EqualTo(false));
        });
    }

    [Test]
    public void CultureFormatting_ResolveCulture_HandlesNullWhitespaceAndInvalidStrings()
    {
        Assert.Multiple(() =>
        {
            Assert.That(CultureFormatting.ResolveCulture(null, Vietnamese), Is.EqualTo(Vietnamese));
            Assert.That(CultureFormatting.ResolveCulture("   ", English), Is.EqualTo(English));
            Assert.That(CultureFormatting.ResolveCulture("invalid-tag-999", Vietnamese), Is.EqualTo(Vietnamese));
            Assert.That(CultureFormatting.ResolveCulture(12345, English), Is.EqualTo(English));
        });
    }
}
