using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Adapters.Tests.Inbound;

[TestFixture]
public sealed class ListingFormJsonParserTests
{
    [Test]
    public void MultipartPresenceTracking_DistinguishesOmittedExplicitNullZeroFalseAndEmptyArray()
    {
        var form = new FormCollection(new Dictionary<string, StringValues>
        {
            ["availableRoomCount"] = "0",
            ["availableFrom"] = "null",
            ["contactInformation"] = """{"contactZalo":null,"landlordType":"Owner"}""",
            ["amenities"] = "[]",
            ["rentalRules"] = """{"allowsPets":false,"curfewTime":null}"""
        });

        var context = new DefaultHttpContext();
        context.Request.ContentType = "multipart/form-data; boundary=test";
        context.Request.Form = form;

        var availableRoomCount = ListingFormJsonParser.ParseOptionalInt(context.Request, "availableRoomCount", null);
        var maxOccupants = ListingFormJsonParser.ParseOptionalInt(context.Request, "maxOccupants", null);
        var availableFrom = ListingFormJsonParser.ParseOptionalDate(context.Request, "availableFrom", null);
        var contact = ListingFormJsonParser.ParseContactInformation(context.Request, null);
        var amenities = ListingFormJsonParser.ParseAmenities(context.Request, null);
        var facilities = ListingFormJsonParser.ParseFacilities(context.Request, null);
        var rules = ListingFormJsonParser.ParseRentalRules(context.Request, null);

        Assert.Multiple(() =>
        {
            Assert.That(availableRoomCount.IsSpecified, Is.True);
            Assert.That(availableRoomCount.Value, Is.Zero);
            Assert.That(maxOccupants.IsSpecified, Is.False);
            Assert.That(availableFrom.IsSpecified, Is.True);
            Assert.That(availableFrom.Value, Is.Null);

            Assert.That(contact.IsSpecified, Is.True);
            Assert.That(contact.Value!.ContactName.IsSpecified, Is.False);
            Assert.That(contact.Value.ContactZalo.IsSpecified, Is.True);
            Assert.That(contact.Value.ContactZalo.Value, Is.Null);
            Assert.That(contact.Value.LandlordType.Value, Is.EqualTo(LandlordType.Owner));

            Assert.That(amenities.IsSpecified, Is.True);
            Assert.That(amenities.Value, Is.Empty);
            Assert.That(facilities.IsSpecified, Is.False);

            Assert.That(rules.IsSpecified, Is.True);
            Assert.That(rules.Value!.AllowsPets.IsSpecified, Is.True);
            Assert.That(rules.Value.AllowsPets.Value, Is.False);
            Assert.That(rules.Value.CurfewTime.IsSpecified, Is.True);
            Assert.That(rules.Value.CurfewTime.Value, Is.Null);
            Assert.That(rules.Value.AllowsCooking.IsSpecified, Is.False);
        });
    }

    [TestCase("""{"landlordType":0}""")]
    [TestCase("""{"landlordType":1}""")]
    [TestCase("""{"landlordType":"InvalidRole"}""")]
    [TestCase("""{malformed json""")]
    [TestCase("")]
    public void ParseContactInformation_RejectsIntegerEnumsAndMalformedJsonWith400Validation(string rawJson)
    {
        var context = new DefaultHttpContext();
        context.Request.ContentType = "multipart/form-data; boundary=test";
        context.Request.Form = new FormCollection(new Dictionary<string, StringValues>
        {
            ["contactInformation"] = rawJson
        });

        Assert.Throws<RequestValidationException>(() =>
            ListingFormJsonParser.ParseContactInformation(context.Request, null));
    }

    [Test]
    public void GlobalJsonSerializerDefaults_RemainUnchanged()
    {
        // Enum serialization in default System.Text.Json remains untouched globally.
        var serialized = JsonSerializer.Serialize(LandlordType.Owner);
        Assert.That(serialized, Is.EqualTo("1"));
    }
}
