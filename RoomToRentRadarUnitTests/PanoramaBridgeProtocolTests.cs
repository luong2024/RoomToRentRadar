using RoomToRentRadar.Services.Media;

namespace RoomToRentRadarUnitTests;

[TestFixture]
public class PanoramaBridgeProtocolTests
{
    [TestCase("{\"type\":\"viewer-ready\"}", PanoramaBridgeMessage.ViewerReady)]
    [TestCase("{\"type\":\"ready\"}", PanoramaBridgeMessage.Ready)]
    [TestCase("{\"type\":\"error\"}", PanoramaBridgeMessage.Error)]
    [TestCase("{\"type\":\"something-else\"}", PanoramaBridgeMessage.Unknown)]
    [TestCase("{\"type\":\"\"}", PanoramaBridgeMessage.Unknown)]
    [TestCase("{\"type\":null}", PanoramaBridgeMessage.Unknown)]
    [TestCase("{\"type\":42}", PanoramaBridgeMessage.Unknown)]
    [TestCase("{\"other\":\"ready\"}", PanoramaBridgeMessage.Unknown)]
    [TestCase("{}", PanoramaBridgeMessage.Unknown)]
    public void Parse_WhenThePayloadIsAJsonObject_ReadsTheTypeProperty(
        string message,
        PanoramaBridgeMessage expected)
    {
        Assert.That(PanoramaBridgeProtocol.Parse(message), Is.EqualTo(expected));
    }

    [TestCase("[1,2,3]", TestName = "Parse_WhenTheRootIsAnArray_ReturnsUnknown")]
    [TestCase("\"ready\"", TestName = "Parse_WhenTheRootIsAString_ReturnsUnknown")]
    [TestCase("42", TestName = "Parse_WhenTheRootIsANumber_ReturnsUnknown")]
    [TestCase("null", TestName = "Parse_WhenTheRootIsNull_ReturnsUnknown")]
    [TestCase("{not json", TestName = "Parse_WhenThePayloadIsMalformed_ReturnsUnknown")]
    [TestCase("", TestName = "Parse_WhenThePayloadIsEmpty_ReturnsUnknown")]
    [TestCase("   ", TestName = "Parse_WhenThePayloadIsWhitespace_ReturnsUnknown")]
    [TestCase(null, TestName = "Parse_WhenThePayloadIsNull_ReturnsUnknown")]
    public void Parse_WhenThePayloadIsNotABridgeCommand_ReturnsUnknown(string? message)
    {
        // Non-object JSON used to throw InvalidOperationException from TryGetProperty.
        Assert.That(PanoramaBridgeProtocol.Parse(message), Is.EqualTo(PanoramaBridgeMessage.Unknown));
    }
}