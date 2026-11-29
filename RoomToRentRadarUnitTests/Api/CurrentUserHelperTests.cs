using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using RoomToRentRadar.Api.Helpers;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadarUnitTests.Api;

[TestFixture]
public class CurrentUserHelperTests
{
    [Test]
    public void GetRequiredUserId_WithSubClaimAndAuthenticatedIdentity_ReturnsUserId()
    {
        var principal = CreatePrincipal(
            authenticated: true,
            new Claim(JwtRegisteredClaimNames.Sub, "user-123"));

        var userId = CurrentUserHelper.GetRequiredUserId(principal);

        Assert.That(userId, Is.EqualTo("user-123"));
    }

    [Test]
    public void GetRequiredUserId_WithNameIdentifierClaim_ReturnsUserId()
    {
        var principal = CreatePrincipal(
            authenticated: true,
            new Claim(ClaimTypes.NameIdentifier, "  user-456  "));

        var userId = CurrentUserHelper.GetRequiredUserId(principal);

        Assert.That(userId, Is.EqualTo("user-456"));
    }

    [Test]
    public void GetRequiredUserId_WhenPrincipalIsNull_ThrowsInvalidTokenException()
    {
        Assert.Throws<InvalidTokenException>(() => CurrentUserHelper.GetRequiredUserId(null));
    }

    [Test]
    public void GetRequiredUserId_WhenIdentityNotAuthenticated_ThrowsInvalidTokenException()
    {
        var principal = CreatePrincipal(
            authenticated: false,
            new Claim(JwtRegisteredClaimNames.Sub, "user-123"));

        Assert.Throws<InvalidTokenException>(() => CurrentUserHelper.GetRequiredUserId(principal));
    }

    [Test]
    public void GetRequiredUserId_WhenSubjectClaimMissingOrWhitespace_ThrowsInvalidTokenException()
    {
        var principal = CreatePrincipal(
            authenticated: true,
            new Claim(JwtRegisteredClaimNames.Sub, "   "));

        Assert.Throws<InvalidTokenException>(() => CurrentUserHelper.GetRequiredUserId(principal));
    }

    [Test]
    public void GetOptionalUserId_WhenAnonymous_ReturnsNull()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity());

        var userId = CurrentUserHelper.GetOptionalUserId(principal);

        Assert.That(userId, Is.Null);
    }

    [Test]
    public void GetOptionalUserId_WhenAuthenticatedWithSub_ReturnsUserId()
    {
        var principal = CreatePrincipal(
            authenticated: true,
            new Claim(JwtRegisteredClaimNames.Sub, "student-1"));

        var userId = CurrentUserHelper.GetOptionalUserId(principal);

        Assert.That(userId, Is.EqualTo("student-1"));
    }

    [Test]
    public void GetRole_SupportsBothStandardAndShortRoleClaims()
    {
        var withStandardRole = CreatePrincipal(true, new Claim(ClaimTypes.Role, "Landlord"));
        var withShortRole = CreatePrincipal(true, new Claim("role", "Admin"));
        var anonymous = CreatePrincipal(false, new Claim(ClaimTypes.Role, "Admin"));

        Assert.That(CurrentUserHelper.GetRole(withStandardRole), Is.EqualTo("Landlord"));
        Assert.That(CurrentUserHelper.GetRole(withShortRole), Is.EqualTo("Admin"));
        Assert.That(CurrentUserHelper.GetRole(anonymous), Is.Null);
    }

    [Test]
    public void IsAuthenticated_CoversNullAnonymousAndAuthenticatedPrincipals()
    {
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity());
        var authenticated = CreatePrincipal(authenticated: true, new Claim(JwtRegisteredClaimNames.Sub, "u-1"));

        Assert.That(CurrentUserHelper.IsAuthenticated(null), Is.False);
        Assert.That(CurrentUserHelper.IsAuthenticated(anonymous), Is.False);
        Assert.That(CurrentUserHelper.IsAuthenticated(authenticated), Is.True);
    }

    [Test]
    public void GetRequiredUserId_WhenAuthenticatedWithoutSubjectClaim_ThrowsInvalidTokenException()
    {
        var principal = CreatePrincipal(authenticated: true);

        Assert.Throws<InvalidTokenException>(() => CurrentUserHelper.GetRequiredUserId(principal));
    }

    [Test]
    public void GetOptionalUserId_WhenAuthenticatedWithoutOrBlankSubjectClaim_ReturnsNull()
    {
        var missingClaim = CreatePrincipal(authenticated: true);
        var blankClaim = CreatePrincipal(authenticated: true, new Claim(JwtRegisteredClaimNames.Sub, "   "));

        Assert.That(CurrentUserHelper.GetOptionalUserId(missingClaim), Is.Null);
        Assert.That(CurrentUserHelper.GetOptionalUserId(blankClaim), Is.Null);
    }

    [Test]
    public void GetRole_WhenAuthenticatedWithoutOrBlankRoleClaim_ReturnsNull()
    {
        var missingRole = CreatePrincipal(authenticated: true, new Claim(JwtRegisteredClaimNames.Sub, "u-1"));
        var blankRole = CreatePrincipal(authenticated: true, new Claim(ClaimTypes.Role, "   "));

        Assert.That(CurrentUserHelper.GetRole(missingRole), Is.Null);
        Assert.That(CurrentUserHelper.GetRole(blankRole), Is.Null);
    }

    private static ClaimsPrincipal CreatePrincipal(bool authenticated, params Claim[] claims)
    {
        var identity = authenticated
            ? new ClaimsIdentity(claims, "Bearer")
            : new ClaimsIdentity(claims);
        return new ClaimsPrincipal(identity);
    }
}
