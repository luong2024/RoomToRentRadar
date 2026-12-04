using System.Net;
using System.Text.Json;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadarUnitTests.TestInfrastructure.Tests;

[TestFixture]
public class TestHttpResponseFactoryTests
{
    private sealed record SamplePayload(string Id, RoomType RoomType);

    [Test]
    public async Task OkJson_EnumProperty_SerializesCamelCaseAndEnumAsString()
    {
        using var response = TestHttpResponseFactory.OkJson(new SamplePayload("room-1", RoomType.MiniApartment));
        var json = await response.Content.ReadAsStringAsync();

        using var doc = JsonDocument.Parse(json);
        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/json"));
            Assert.That(doc.RootElement.GetProperty("id").GetString(), Is.EqualTo("room-1"));
            Assert.That(doc.RootElement.GetProperty("roomType").GetString(), Is.EqualTo("MiniApartment"));
        });
    }

    [Test]
    public async Task ProblemJson_ValidError_ReturnsProblemMediaTypeAndAdr012Fields()
    {
        var errors = new Dictionary<string, string[]>
        {
            ["maxRentVnd"] = ["Must be positive."]
        };

        using var response = TestHttpResponseFactory.ProblemJson(
            HttpStatusCode.BadRequest,
            errorCode: "VALIDATION_FAILED",
            title: "Validation failed",
            detail: "One or more fields are invalid.",
            errors: errors);

        var json = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(json);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"));
            Assert.That(doc.RootElement.GetProperty("status").GetInt32(), Is.EqualTo(400));
            Assert.That(doc.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo("VALIDATION_FAILED"));
            Assert.That(doc.RootElement.GetProperty("title").GetString(), Is.EqualTo("Validation failed"));
            Assert.That(doc.RootElement.GetProperty("detail").GetString(), Is.EqualTo("One or more fields are invalid."));
            Assert.That(doc.RootElement.GetProperty("errors").GetProperty("maxRentVnd")[0].GetString(), Is.EqualTo("Must be positive."));
        });
    }

    [TestCase("", "Title")]
    [TestCase("ERROR_CODE", "")]
    public void ProblemJson_MissingRequiredFields_ThrowsArgumentException(string errorCode, string title)
    {
        Assert.Throws<ArgumentException>(() =>
            TestHttpResponseFactory.ProblemJson(HttpStatusCode.BadRequest, errorCode, title));
    }
}
