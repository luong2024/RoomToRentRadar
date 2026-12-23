using System.Globalization;
using BindableProperty = Microsoft.Maui.Controls.BindableProperty;
using RoomToRentRadar.Converters;

namespace RoomToRentRadarUnitTests.Converters;

[TestFixture]
public class InverseBoolConverterTests
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    // IB-01
    [Test]
    public void Convert_True_EnglishCulture_ReturnsFalse()
    {
        var converter = new InverseBoolConverter();

        Assert.That(converter.Convert(true, typeof(bool), null, English), Is.EqualTo(false));
    }

    // IB-02
    [Test]
    public void Convert_False_EnglishCulture_ReturnsTrue()
    {
        var converter = new InverseBoolConverter();

        Assert.That(converter.Convert(false, typeof(bool), null, English), Is.EqualTo(true));
    }

    // IB-03
    [Test]
    public void Convert_True_VietnameseCulture_ReturnsFalse()
    {
        var converter = new InverseBoolConverter();

        Assert.That(converter.Convert(true, typeof(bool), null, Vietnamese), Is.EqualTo(false));
    }

    // IB-04
    [Test]
    public void Convert_False_VietnameseCulture_ReturnsTrue()
    {
        var converter = new InverseBoolConverter();

        Assert.That(converter.Convert(false, typeof(bool), null, Vietnamese), Is.EqualTo(true));
    }

    // IB-05
    [Test]
    public void Convert_Null_ReturnsFalseAndNeverTrue()
    {
        var converter = new InverseBoolConverter();
        var result = converter.Convert(null, typeof(bool), null, English);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo(false));
            Assert.That(result, Is.Not.EqualTo(true));
        });
    }

    // IB-06
    [Test]
    public void Convert_UnsetValue_ReturnsFalseWithoutThrowing()
    {
        var converter = new InverseBoolConverter();
        object? result = null;

        Assert.DoesNotThrow(() => result = converter.Convert(BindableProperty.UnsetValue, typeof(bool), null, English));
        Assert.That(result, Is.EqualTo(false));
    }

    // IB-07
    [TestCase("true")]
    [TestCase("False")]
    [TestCase(1)]
    [TestCase(0)]
    [TestCase(1.0)]
    public void Convert_NonBoolInput_ReturnsFalseWithoutCoercion(object nonBool)
    {
        var converter = new InverseBoolConverter();
        object? result = null;

        Assert.DoesNotThrow(() => result = converter.Convert(nonBool, typeof(bool), null, English));
        Assert.That(result, Is.EqualTo(false));
    }

    // IB-07
    [Test]
    public void Convert_ArbitraryObject_ReturnsFalseWithoutThrowing()
    {
        var converter = new InverseBoolConverter();
        object? result = null;

        Assert.DoesNotThrow(() => result = converter.Convert(new object(), typeof(bool), null, Vietnamese));
        Assert.That(result, Is.EqualTo(false));
    }

    // IB-08
    [Test]
    public void ConvertBack_BoolAndNonBoolInputs_ReturnSymmetricFailSafeInversion()
    {
        var converter = new InverseBoolConverter();

        Assert.Multiple(() =>
        {
            Assert.That(converter.ConvertBack(true, typeof(bool), null, English), Is.EqualTo(false));
            Assert.That(converter.ConvertBack(false, typeof(bool), null, English), Is.EqualTo(true));
            Assert.That(converter.ConvertBack(null, typeof(bool), null, English), Is.EqualTo(false));
            Assert.That(converter.ConvertBack(BindableProperty.UnsetValue, typeof(bool), null, Vietnamese), Is.EqualTo(false));
            Assert.That(converter.ConvertBack("true", typeof(bool), null, Vietnamese), Is.EqualTo(false));
            Assert.That(converter.ConvertBack(1, typeof(bool), null, Vietnamese), Is.EqualTo(false));
        });
    }
}
