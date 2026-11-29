using Microsoft.AspNetCore.Http;
using RoomToRentRadar.Api.Helpers;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadarUnitTests.Api;

[TestFixture]
public class EtagHelperTests
{
    private sealed record SampleRoomPayload(string Id, string? LandlordPhone);

    [Test]
    public void SetConcurrencyEtag_WritesQuotedStrongVersionHeader()
    {
        var context = new DefaultHttpContext();

        EtagHelper.SetConcurrencyEtag(context.Response, version: 7);

        Assert.That(context.Response.Headers.ETag.ToString(), Is.EqualTo("\"7\""));
    }

    [Test]
    public void FormatStrongEtag_WhenVersionLessThanOne_ThrowsArgumentOutOfRangeException()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => EtagHelper.FormatStrongEtag(0));
    }

    [Test]
    public void EnsureIfMatchMatches_WhenHeaderMissing_ThrowsIfMatchRequiredException()
    {
        var context = new DefaultHttpContext();

        Assert.Throws<IfMatchRequiredException>(() =>
            EtagHelper.EnsureIfMatchMatches(context.Request, currentVersion: 3));
    }

    [Test]
    public void EnsureIfMatchMatches_WhenHeaderWhitespace_ThrowsIfMatchRequiredException()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers["If-Match"] = "   ";

        Assert.Throws<IfMatchRequiredException>(() =>
            EtagHelper.EnsureIfMatchMatches(context.Request, currentVersion: 3));
    }

    [TestCase("\"3\"")]
    [TestCase("3")]
    [TestCase(" \"3\" ")]
    public void EnsureIfMatchMatches_WhenVersionMatches_ReturnsParsedVersion(string headerValue)
    {
        var context = new DefaultHttpContext();
        context.Request.Headers["If-Match"] = headerValue;

        var version = EtagHelper.EnsureIfMatchMatches(context.Request, currentVersion: 3);

        Assert.That(version, Is.EqualTo(3));
    }

    [TestCase("\"2\"")]
    [TestCase("W/\"3\"")]
    [TestCase("*")]
    [TestCase("abc")]
    [TestCase("0")]
    [TestCase("-1")]
    public void EnsureIfMatchMatches_WhenVersionMismatchesOrMalformed_ThrowsEtagMismatchException(string headerValue)
    {
        var context = new DefaultHttpContext();
        context.Request.Headers["If-Match"] = headerValue;

        Assert.Throws<EtagMismatchException>(() =>
            EtagHelper.EnsureIfMatchMatches(context.Request, currentVersion: 3));
    }

    [Test]
    public void ComputeWeakEtag_ProducesWeakSha256AndDiffersPerCallerPayload()
    {
        var guestPayload = new SampleRoomPayload("room-1", null);
        var signedInPayload = new SampleRoomPayload("room-1", "0987654321");

        var guestEtag = EtagHelper.ComputeWeakEtag(guestPayload);
        var signedInEtag = EtagHelper.ComputeWeakEtag(signedInPayload);

        Assert.That(guestEtag, Does.StartWith("W/\""));
        Assert.That(guestEtag, Does.EndWith("\""));
        Assert.That(guestEtag.Length, Is.EqualTo(68)); // W/" + 64 hex chars + "
        Assert.That(guestEtag, Is.Not.EqualTo(signedInEtag));
    }

    [Test]
    public void TryRespondWithCacheEtag_WhenNoIfNoneMatch_SetsHeadersAndReturnsFalse()
    {
        var context = new DefaultHttpContext();
        var payload = new SampleRoomPayload("room-1", "0987654321");

        var isNotModified = EtagHelper.TryRespondWithCacheEtag(context, payload);

        Assert.That(isNotModified, Is.False);
        Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
        Assert.That(context.Response.Headers.CacheControl.ToString(), Is.EqualTo("private, no-cache"));
        Assert.That(context.Response.Headers.Vary.ToString(), Is.EqualTo("Authorization"));
        Assert.That(context.Response.Headers.ETag.ToString(), Does.StartWith("W/\""));
    }

    [Test]
    public void TryRespondWithCacheEtag_WhenIfNoneMatchMatchesExactOrInList_ReturnsTrueAndSets304()
    {
        var payload = new SampleRoomPayload("room-1", null);
        var expectedEtag = EtagHelper.ComputeWeakEtag(payload);
        var context = new DefaultHttpContext();
        context.Request.Headers["If-None-Match"] = $"\"other\", {expectedEtag.ToUpperInvariant()}";

        var isNotModified = EtagHelper.TryRespondWithCacheEtag(context, payload);

        Assert.That(isNotModified, Is.True);
        Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status304NotModified));
        Assert.That(context.Response.Headers.ETag.ToString(), Is.EqualTo(expectedEtag));
    }

    [Test]
    public void TryRespondWithCacheEtag_WhenIfNoneMatchIsWildcard_ReturnsTrueAndSets304()
    {
        var payload = new SampleRoomPayload("room-1", null);
        var context = new DefaultHttpContext();
        context.Request.Headers["If-None-Match"] = "*";

        var isNotModified = EtagHelper.TryRespondWithCacheEtag(context, payload);

        Assert.That(isNotModified, Is.True);
        Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status304NotModified));
    }

    [Test]
    public void TryRespondWithCacheEtag_WhenIfNoneMatchDoesNotMatch_ReturnsFalse()
    {
        var payload = new SampleRoomPayload("room-1", null);
        var context = new DefaultHttpContext();
        context.Request.Headers["If-None-Match"] = "W/\"different\"";

        var isNotModified = EtagHelper.TryRespondWithCacheEtag(context, payload);

        Assert.That(isNotModified, Is.False);
        Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
    }
}
