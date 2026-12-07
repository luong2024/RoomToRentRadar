using System.Globalization;
using System.Net;
using NUnit.Framework;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Resources.Strings;

namespace RoomToRentRadarUnitTests.PageModels;

[TestFixture]
public class AuthErrorMessageMapperTests
{
    [TestCase("INVALID_TOKEN", HttpStatusCode.Unauthorized, "Auth_SsoFailed")]
    [TestCase("UNAUTHORIZED", HttpStatusCode.Unauthorized, "Auth_SignInFailed")]
    [TestCase("FORBIDDEN_ROLE", HttpStatusCode.Forbidden, "Auth_RegisterFailed")]
    [TestCase("NOT_FOUND", HttpStatusCode.NotFound, "Auth_SignInFailed")]
    public void Map_Unmapped4xxAuthCode_UsesAuthFallbackInCurrentCulture(
        string errorCode,
        HttpStatusCode statusCode,
        string expectedFallbackKey)
    {
        var vi = new CultureInfo("vi-VN");
        var ex = new ApiException("raw server message", statusCode, errorCode);

        var actual = AuthErrorMessageMapper.Map(ex, expectedFallbackKey, vi);

        Assert.That(actual, Is.EqualTo(AppResources.GetString(expectedFallbackKey, vi)));
    }

    [Test]
    public void Map_KnownErrorCodeFromUiSpec_UsesLocalizedErrorMessage()
    {
        var vi = new CultureInfo("vi-VN");
        var ex = new ApiException("Bad credentials", HttpStatusCode.Unauthorized, "INVALID_CREDENTIALS");

        var actual = AuthErrorMessageMapper.Map(ex, "Auth_SignInFailed", vi);

        Assert.That(actual, Is.EqualTo(AppResources.GetString("Error_INVALID_CREDENTIALS", vi)));
    }

    [Test]
    public void Map_Server5xxError_UsesUnexpectedErrorInsteadOfAuthFallback()
    {
        var en = new CultureInfo("en-US");
        var ex = new ApiException("Internal boom", HttpStatusCode.InternalServerError, "INTERNAL_ERROR");

        var actual = AuthErrorMessageMapper.Map(ex, "Auth_SsoFailed", en);

        Assert.That(actual, Is.EqualTo(AppResources.GetString("Error_Unexpected", en)));
    }
}
