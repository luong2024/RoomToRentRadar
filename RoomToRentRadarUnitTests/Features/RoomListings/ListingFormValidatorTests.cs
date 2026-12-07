using NUnit.Framework;
using RoomToRentRadar.Models.RoomListings;
using RoomToRentRadar.Services.RoomListings;

namespace RoomToRentRadarUnitTests.Features.RoomListings;

[TestFixture]
public sealed class ListingFormValidatorTests
{
    [Test]
    public void Validate_ValidFieldsAndThreeExistingPhotos_Passes()
    {
        var photos = new[]
        {
            EditListingPhotoItem.FromRemoteUrl("https://cdn.test/1.jpg"),
            EditListingPhotoItem.FromRemoteUrl("https://cdn.test/2.jpg"),
            EditListingPhotoItem.FromRemoteUrl("https://cdn.test/3.jpg")
        };

        var result = ListingFormValidator.Validate(
            "Bright Room Near ICTU",
            "BoardingRoom",
            "22.5",
            "10 Z115 Street",
            "2500000",
            "0",
            "Clean room with private bathroom",
            photos,
            RoomTypeOption.DefaultOptions);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsValid, Is.True);
            Assert.That(result.ParsedPrice, Is.EqualTo(2_500_000m));
            Assert.That(result.ParsedDeposit, Is.Zero);
            Assert.That(result.ParsedArea, Is.EqualTo(22.5));
        });
    }

    [Test]
    public void Validate_InvalidRequiredFieldsAndDepositAboveTripleRent_ReturnsFieldErrors()
    {
        var photos = new[]
        {
            EditListingPhotoItem.FromRemoteUrl("https://cdn.test/1.jpg"),
            EditListingPhotoItem.FromRemoteUrl("https://cdn.test/2.jpg")
        };

        var result = ListingFormValidator.Validate(
            "Short",
            "InvalidType",
            "3",
            " ",
            "1000000",
            "3500000",
            new string('a', 2001),
            photos,
            RoomTypeOption.DefaultOptions);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsValid, Is.False);
            Assert.That(result.TitleError, Is.Not.Null);
            Assert.That(result.RoomTypeError, Is.Not.Null);
            Assert.That(result.AreaError, Is.Not.Null);
            Assert.That(result.AddressError, Is.Not.Null);
            Assert.That(result.PriceError, Is.Null);
            Assert.That(result.DepositError, Is.Not.Null);
            Assert.That(result.PhotosError, Is.Not.Null);
            Assert.That(result.DescriptionError, Is.Not.Null);
        });
    }

    [TestCase("photo.jpg", ListingFormValidator.MaxPhotoSizeBytes, true)]
    [TestCase("photo.PNG", ListingFormValidator.MaxPhotoSizeBytes, true)]
    [TestCase("photo.jpg", ListingFormValidator.MaxPhotoSizeBytes + 1, false)]
    [TestCase("photo.gif", 1024, false)]
    public void ValidateNewPhoto_EnforcesFormatAndTenMegabyteLimit(string fileName, long sizeBytes, bool expectedValid)
    {
        var error = ListingFormValidator.ValidateNewPhoto(new ListingPhotoItem
        {
            FilePath = fileName,
            FileName = fileName,
            FileSizeBytes = sizeBytes
        });

        Assert.That(error is null, Is.EqualTo(expectedValid));
    }
}
