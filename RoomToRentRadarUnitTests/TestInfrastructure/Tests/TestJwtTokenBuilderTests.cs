using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;

namespace RoomToRentRadarUnitTests.TestInfrastructure.Tests;

[TestFixture]
public class TestJwtTokenBuilderTests
{
    [Test]
    public void Constructor_SigningKeyShorterThan32Bytes_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => new TestJwtTokenBuilder(signingKey: "short-key"));
    }

    [Test]
    public void CreateToken_ValidInputs_IncludesExpectedClaims()
    {
        var builder = new TestJwtTokenBuilder();

        var jwt = builder.CreateToken("student-42", role: "Student", isVerified: true);
        var parsed = new JwtSecurityTokenHandler().ReadJwtToken(jwt);

        Assert.Multiple(() =>
        {
            Assert.That(parsed.Issuer, Is.EqualTo(TestJwtTokenBuilder.DefaultIssuer));
            Assert.That(parsed.Audiences, Does.Contain(TestJwtTokenBuilder.DefaultAudience));
            Assert.That(parsed.Claims.FirstOrDefault(c => c.Type == "sub")?.Value, Is.EqualTo("student-42"));
            Assert.That(parsed.Claims.FirstOrDefault(c => c.Type == "role")?.Value, Is.EqualTo("Student"));
            Assert.That(parsed.Claims.FirstOrDefault(c => c.Type == ClaimTypes.Role)?.Value, Is.EqualTo("Student"));
            Assert.That(parsed.Claims.FirstOrDefault(c => c.Type == "is_verified")?.Value, Is.EqualTo("true"));
            Assert.That(parsed.ValidTo, Is.GreaterThan(DateTime.UtcNow));
        });
    }

    [Test]
    public void CreateExpiredToken_DefaultDuration_ProducesAlreadyExpiredJwt()
    {
        var builder = new TestJwtTokenBuilder();

        var jwt = builder.CreateExpiredToken("student-42");
        var parsed = new JwtSecurityTokenHandler().ReadJwtToken(jwt);

        Assert.That(parsed.ValidTo, Is.LessThan(DateTime.UtcNow));
    }

    [Test]
    public async Task ApiAuth_ValidVsExpiredAndWrongKeyTokens_EnforcesJwtValidation()
    {
        using var factory = new TestApiFactory();
        var builder = factory.Jwt;

        using var validRequest = new HttpRequestMessage(HttpMethod.Get, "/api/me/favourites");
        TestJwtTokenBuilder.AttachBearerToken(validRequest, builder.CreateToken("student-1", "Student"));
        var validResponse = await factory.Client.SendAsync(validRequest);

        using var expiredRequest = new HttpRequestMessage(HttpMethod.Get, "/api/me/favourites");
        TestJwtTokenBuilder.AttachBearerToken(expiredRequest, builder.CreateExpiredToken("student-1", "Student"));
        var expiredResponse = await factory.Client.SendAsync(expiredRequest);

        using var wrongKeyRequest = new HttpRequestMessage(HttpMethod.Get, "/api/me/favourites");
        var wrongKeyToken = builder.CreateTokenWithSigningKey(
            "completely-different-signing-key-at-least-32-bytes!",
            "student-1",
            "Student");
        TestJwtTokenBuilder.AttachBearerToken(wrongKeyRequest, wrongKeyToken);
        var wrongKeyResponse = await factory.Client.SendAsync(wrongKeyRequest);

        Assert.Multiple(() =>
        {
            Assert.That(validResponse.StatusCode, Is.Not.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(expiredResponse.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(wrongKeyResponse.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        });
    }
}
