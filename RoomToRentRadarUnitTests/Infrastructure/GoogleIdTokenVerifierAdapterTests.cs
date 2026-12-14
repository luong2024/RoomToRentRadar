using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.IdentityModel.Tokens;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Infrastructure.Adapters.Mocks;
using RoomToRentRadar.Infrastructure.Adapters.Security;

namespace RoomToRentRadarUnitTests.Infrastructure;

[TestFixture]
public class GoogleIdTokenVerifierAdapterTests
{
    private const string ValidClientId = "1234567890-testclient.apps.googleusercontent.com";

    [Test]
    public async Task VerifyIdTokenAsync_ValidRsaSignedGmailToken_ReturnsVerifiedGooglePayload()
    {
        using var rsa = RSA.Create(2048);
        var (token, jwk) = BuildSignedGoogleJwt(
            rsa,
            kid: "key-1",
            issuer: "https://accounts.google.com",
            audience: ValidClientId,
            email: "minh@gmail.com",
            emailVerified: "true",
            sub: "google-sub-123",
            name: "Nguyen Minh");

        var jwksProvider = Substitute.For<IGoogleJwksProvider>();
        jwksProvider.GetSigningKeysAsync(false, Arg.Any<CancellationToken>())
            .Returns(new SecurityKey[] { jwk });

        var sut = new GoogleIdTokenVerifierAdapter(jwksProvider, CreateSettings(ValidClientId));

        var payload = await sut.VerifyIdTokenAsync(token);

        Assert.Multiple(() =>
        {
            Assert.That(payload.Email, Is.EqualTo("minh@gmail.com"));
            Assert.That(payload.EmailVerified, Is.True);
            Assert.That(payload.FullName, Is.EqualTo("Nguyen Minh"));
            Assert.That(payload.SubjectId, Is.EqualTo("google-sub-123"));
            Assert.That(payload.IsIctuHostedDomain, Is.False);
            Assert.That(payload.SuggestedStudentCode, Is.Null);
        });
    }

    [Test]
    public async Task VerifyIdTokenAsync_ValidIctuHostedDomainToken_MarksIctuAndDerivesStudentCode()
    {
        using var rsa = RSA.Create(2048);
        var (token, jwk) = BuildSignedGoogleJwt(
            rsa,
            kid: "key-ictu",
            issuer: "https://accounts.google.com",
            audience: ValidClientId,
            email: "dtc235210045@ictu.edu.vn",
            emailVerified: "true",
            sub: "google-sub-ictu",
            name: "Student ICTU",
            hostedDomain: "ictu.edu.vn");

        var jwksProvider = Substitute.For<IGoogleJwksProvider>();
        jwksProvider.GetSigningKeysAsync(false, Arg.Any<CancellationToken>())
            .Returns(new SecurityKey[] { jwk });

        var sut = new GoogleIdTokenVerifierAdapter(jwksProvider, CreateSettings(ValidClientId));

        var payload = await sut.VerifyIdTokenAsync(token);

        Assert.Multiple(() =>
        {
            Assert.That(payload.HostedDomain, Is.EqualTo("ictu.edu.vn"));
            Assert.That(payload.IsIctuHostedDomain, Is.True);
            Assert.That(payload.SuggestedStudentCode, Is.EqualTo("DTC235210045"));
        });
    }

    [Test]
    public async Task VerifyIdTokenAsync_WrongSigningKey_ThrowsInvalidTokenException()
    {
        using var attackerRsa = RSA.Create(2048);
        using var googleRsa = RSA.Create(2048);
        var (forgedToken, _) = BuildSignedGoogleJwt(
            attackerRsa, "key-1", "https://accounts.google.com", ValidClientId,
            "victim@gmail.com", "true", "sub-1", "Victim");
        var (_, realJwk) = BuildSignedGoogleJwt(
            googleRsa, "key-1", "https://accounts.google.com", ValidClientId,
            "other@gmail.com", "true", "sub-2", "Other");

        var jwksProvider = Substitute.For<IGoogleJwksProvider>();
        jwksProvider.GetSigningKeysAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(new SecurityKey[] { realJwk });

        var sut = new GoogleIdTokenVerifierAdapter(jwksProvider, CreateSettings(ValidClientId));

        Assert.ThrowsAsync<InvalidTokenException>(async () =>
            await sut.VerifyIdTokenAsync(forgedToken));
        await Task.CompletedTask;
    }

    [Test]
    public async Task VerifyIdTokenAsync_WrongAudience_ThrowsInvalidTokenException()
    {
        using var rsa = RSA.Create(2048);
        var (token, jwk) = BuildSignedGoogleJwt(
            rsa, "key-1", "https://accounts.google.com", "999999-other-app.apps.googleusercontent.com",
            "user@gmail.com", "true", "sub-1", "User");

        var jwksProvider = Substitute.For<IGoogleJwksProvider>();
        jwksProvider.GetSigningKeysAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(new SecurityKey[] { jwk });

        var sut = new GoogleIdTokenVerifierAdapter(jwksProvider, CreateSettings(ValidClientId));

        Assert.ThrowsAsync<InvalidTokenException>(async () =>
            await sut.VerifyIdTokenAsync(token));
        await Task.CompletedTask;
    }

    [Test]
    public async Task VerifyIdTokenAsync_EmailNotVerified_ThrowsInvalidTokenException()
    {
        using var rsa = RSA.Create(2048);
        var (token, jwk) = BuildSignedGoogleJwt(
            rsa, "key-1", "https://accounts.google.com", ValidClientId,
            "user@gmail.com", "false", "sub-1", "User");

        var jwksProvider = Substitute.For<IGoogleJwksProvider>();
        jwksProvider.GetSigningKeysAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(new SecurityKey[] { jwk });

        var sut = new GoogleIdTokenVerifierAdapter(jwksProvider, CreateSettings(ValidClientId));

        Assert.ThrowsAsync<InvalidTokenException>(async () =>
            await sut.VerifyIdTokenAsync(token));
        await Task.CompletedTask;
    }

    [Test]
    public async Task VerifyIdTokenAsync_UnknownKid_RefreshesJwksOnceAndSucceeds()
    {
        using var oldRsa = RSA.Create(2048);
        using var newRsa = RSA.Create(2048);
        var (_, oldJwk) = BuildSignedGoogleJwt(
            oldRsa, "old-key", "https://accounts.google.com", ValidClientId,
            "a@gmail.com", "true", "sub-a", "A");
        var (tokenWithRotatedKey, newJwk) = BuildSignedGoogleJwt(
            newRsa, "rotated-key", "https://accounts.google.com", ValidClientId,
            "rotated@gmail.com", "true", "sub-rot", "Rotated User");

        var jwksProvider = Substitute.For<IGoogleJwksProvider>();
        jwksProvider.GetSigningKeysAsync(false, Arg.Any<CancellationToken>())
            .Returns(new SecurityKey[] { oldJwk });
        jwksProvider.GetSigningKeysAsync(true, Arg.Any<CancellationToken>())
            .Returns(new SecurityKey[] { oldJwk, newJwk });

        var sut = new GoogleIdTokenVerifierAdapter(jwksProvider, CreateSettings(ValidClientId));

        var payload = await sut.VerifyIdTokenAsync(tokenWithRotatedKey);

        Assert.That(payload.Email, Is.EqualTo("rotated@gmail.com"));
        await jwksProvider.Received(1).GetSigningKeysAsync(true, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task VerifyIdTokenAsync_EmptyAllowedClientIds_FailsClosed()
    {
        using var rsa = RSA.Create(2048);
        var (token, jwk) = BuildSignedGoogleJwt(
            rsa, "key-1", "https://accounts.google.com", ValidClientId,
            "user@gmail.com", "true", "sub-1", "User");

        var jwksProvider = Substitute.For<IGoogleJwksProvider>();
        jwksProvider.GetSigningKeysAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(new SecurityKey[] { jwk });

        var sut = new GoogleIdTokenVerifierAdapter(jwksProvider, new GoogleAuthSettings());

        Assert.ThrowsAsync<InvalidTokenException>(async () =>
            await sut.VerifyIdTokenAsync(token));
        await Task.CompletedTask;
    }

    [Test]
    public async Task MockGoogleIdTokenVerifierAdapter_ValidIctuAndGmailTokens_ReturnsExpectedPayloads()
    {
        var mock = new MockGoogleIdTokenVerifierAdapter();

        var ictu = await mock.VerifyIdTokenAsync("mock-google:dtc235210045@ictu.edu.vn:Nguyen Van A:ictu.edu.vn:sub-ictu");
        var gmail = await mock.VerifyIdTokenAsync("mock-google:user@gmail.com:User Gmail::sub-gmail");

        Assert.Multiple(() =>
        {
            Assert.That(ictu.IsIctuHostedDomain, Is.True);
            Assert.That(ictu.SuggestedStudentCode, Is.EqualTo("DTC235210045"));
            Assert.That(ictu.SubjectId, Is.EqualTo("sub-ictu"));
            Assert.That(gmail.IsIctuHostedDomain, Is.False);
            Assert.That(gmail.SuggestedStudentCode, Is.Null);
            Assert.That(gmail.SubjectId, Is.EqualTo("sub-gmail"));
        });
    }

    [Test]
    public async Task MockGoogleIdTokenVerifierAdapter_UnknownPrefix_ThrowsInvalidTokenException()
    {
        var mock = new MockGoogleIdTokenVerifierAdapter();

        Assert.ThrowsAsync<InvalidTokenException>(async () =>
            await mock.VerifyIdTokenAsync("not-a-mock-google-token"));
        await Task.CompletedTask;
    }

    private static GoogleAuthSettings CreateSettings(string clientId) => new()
    {
        AllowedClientIds = new List<string> { clientId },
        UseMockVerifier = false
    };

    private static (string Token, SecurityKey PublicKey) BuildSignedGoogleJwt(
        RSA rsa,
        string kid,
        string issuer,
        string audience,
        string email,
        string emailVerified,
        string sub,
        string name,
        string? hostedDomain = null)
    {
        var privateKey = new RsaSecurityKey(rsa) { KeyId = kid };
        var publicKey = new RsaSecurityKey(rsa.ExportParameters(includePrivateParameters: false)) { KeyId = kid };

        var claims = new List<Claim>
        {
            new("sub", sub),
            new("email", email),
            new("email_verified", emailVerified),
            new("name", name)
        };
        if (!string.IsNullOrWhiteSpace(hostedDomain))
        {
            claims.Add(new Claim("hd", hostedDomain));
        }

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            Subject = new ClaimsIdentity(claims),
            Expires = DateTime.UtcNow.AddHours(1),
            SigningCredentials = new SigningCredentials(privateKey, SecurityAlgorithms.RsaSha256)
        };

        var handler = new JwtSecurityTokenHandler();
        var jwt = handler.CreateJwtSecurityToken(descriptor);
        return (handler.WriteToken(jwt), publicKey);
    }
}
