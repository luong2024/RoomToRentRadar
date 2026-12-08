using RoomToRentRadar.Services.Auth.Core;

namespace RoomToRentRadarUnitTests.Auth;

[TestFixture]
public class GoogleOAuthPkceHelperTests
{
    [Test]
    public void ComputeCodeChallengeS256_Rfc7636Vector_MatchesExpectedChallenge()
    {
        // RFC 7636 Appendix B test vector
        const string verifier = "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk";
        const string expected = "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM";

        var challenge = GoogleOAuthPkceHelper.ComputeCodeChallengeS256(verifier);

        Assert.That(challenge, Is.EqualTo(expected));
    }

    [Test]
    public void BuildAuthorizationRequest_AllUserGoogleFlow_ContainsPkceScopesSingleSlashRedirectAndNoHdRestriction()
    {
        var options = new GoogleAuthOptions(
            ClientId: "123456-android.apps.googleusercontent.com",
            RedirectUri: GoogleAuthOptions.BuildDefaultRedirectUri("com.companyname.roomtorentradar"));

        var req = GoogleOAuthPkceHelper.BuildAuthorizationRequest(options);
        var query = req.AuthorizationUri.Query;

        Assert.Multiple(() =>
        {
            Assert.That(req.AuthorizationUri.AbsoluteUri, Does.StartWith(GoogleAuthOptions.AuthorizationEndpoint));
            Assert.That(req.CallbackUri.OriginalString, Is.EqualTo("com.companyname.roomtorentradar:/oauth2redirect"));
            Assert.That(query, Does.Contain("client_id=123456-android.apps.googleusercontent.com"));
            Assert.That(query, Does.Contain("response_type=code"));
            Assert.That(query, Does.Contain("code_challenge_method=S256"));
            Assert.That(query, Does.Contain("scope=openid%20email%20profile").Or.Contain("scope=openid+email+profile"));
            Assert.That(query, Does.Not.Contain("hd="));
            Assert.That(req.CodeVerifier.Length, Is.GreaterThanOrEqualTo(43));
            Assert.That(req.State, Is.Not.Empty);
            Assert.That(req.Nonce, Is.Not.Empty);
        });
    }

    [Test]
    public void ValidateCallbackAndExtractCode_MatchingState_ReturnsAuthorizationCode()
    {
        var props = new Dictionary<string, string>
        {
            ["code"] = "4/0A-auth-code",
            ["state"] = "expected-state-123"
        };

        var code = GoogleOAuthPkceHelper.ValidateCallbackAndExtractCode(props, "expected-state-123");

        Assert.That(code, Is.EqualTo("4/0A-auth-code"));
    }

    [Test]
    public void ValidateCallbackAndExtractCode_MismatchedState_ThrowsInvalidOperationException()
    {
        var props = new Dictionary<string, string>
        {
            ["code"] = "4/0A-auth-code",
            ["state"] = "tampered-state"
        };

        Assert.Throws<InvalidOperationException>(() =>
            GoogleOAuthPkceHelper.ValidateCallbackAndExtractCode(props, "expected-state-123"));
    }
}
