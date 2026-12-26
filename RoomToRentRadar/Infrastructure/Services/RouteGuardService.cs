using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Models.Authentication;

namespace RoomToRentRadar.Infrastructure.Services;

/// <summary>
/// Evaluates route authorization rules, role restrictions, session hydration readiness,
/// and returnUrl preservation using declarative route policy rules.
/// </summary>
public class RouteGuardService : IRouteGuardService
{
    public const string RoleMismatchAlertMessage =
        "This page is not available for your current account role.";

    private enum RouteRequirement
    {
        GuestOnly,
        Public,
        Authenticated,
        VerifiedChatUser,
        Roles
    }

    private sealed record RoutePolicyRule(
        string[] ExactRoutes,
        string[] PrefixRoutes,
        RouteRequirement Requirement,
        string[] AllowedRoles,
        bool IsRelativeStackRoute = false)
    {
        public bool Matches(string normalizedRoute)
        {
            foreach (var exact in ExactRoutes)
            {
                if (string.Equals(normalizedRoute, exact, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            foreach (var prefix in PrefixRoutes)
            {
                if (normalizedRoute.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
    }

    private static readonly IReadOnlyList<RoutePolicyRule> DefaultRules =
    [
        new(
            [AppRoutes.Login, "login", "auth", "auth/login", "register", "auth/register"],
            [],
            RouteRequirement.GuestOnly,
            []),
        new(
            ["..", AppRoutes.Home, AppRoutes.RoomListings, AppRoutes.MapSearch],
            [],
            RouteRequirement.Public,
            []),
        new(
            [AppRoutes.RoomDetail, AppRoutes.RoomDetails, AppRoutes.RoomComparison],
            [],
            RouteRequirement.Public,
            [],
            IsRelativeStackRoute: true),
        new(
            [AppRoutes.Conversations, AppRoutes.Conversation],
            [],
            RouteRequirement.VerifiedChatUser,
            [],
            IsRelativeStackRoute: true),
        new(
            [AppRoutes.RentalConfirmationForm, AppRoutes.RentalConfirmationHistory, AppRoutes.RentalConfirmationDetail,
                AppRoutes.InspectionChecklist],
            [],
            RouteRequirement.Roles,
            [UserRoleConstants.Student],
            IsRelativeStackRoute: true),
        new(
            [AppRoutes.RentalInbox, AppRoutes.DepositNotifications],
            [],
            RouteRequirement.Roles,
            [UserRoleConstants.Student, UserRoleConstants.Landlord],
            IsRelativeStackRoute: true),
        new(
            [AppRoutes.RentalReviewDetail],
            [],
            RouteRequirement.Roles,
            [UserRoleConstants.Landlord],
            IsRelativeStackRoute: true),
        new(
            [AppRoutes.DepositCheckout, AppRoutes.DepositPaymentResult, AppRoutes.DepositHistory],
            [],
            RouteRequirement.Roles,
            [UserRoleConstants.Student],
            IsRelativeStackRoute: true),
        new(
            [AppRoutes.CreateListing],
            [],
            RouteRequirement.Roles,
            [UserRoleConstants.Landlord, UserRoleConstants.Admin],
            IsRelativeStackRoute: true),
        new(
            ["create-listing"],
            [],
            RouteRequirement.Roles,
            [UserRoleConstants.Landlord, UserRoleConstants.Admin]),
        new(
            [AppRoutes.MyListings, AppRoutes.EditListing],
            [],
            RouteRequirement.Roles,
            [UserRoleConstants.Landlord],
            IsRelativeStackRoute: true),
        new(
            ["my-listings"],
            ["my-listings/"],
            RouteRequirement.Roles,
            [UserRoleConstants.Landlord]),
        new(
            [AppRoutes.RoommateMatching],
            ["roommates/"],
            RouteRequirement.Roles,
            [UserRoleConstants.Student, UserRoleConstants.Admin]),
        new(
            [AppRoutes.AdminModeration],
            [],
            RouteRequirement.Roles,
            [UserRoleConstants.Admin],
            IsRelativeStackRoute: true),
        new(
            [AppRoutes.AdminModerationShell],
            ["admin-moderation/", "admin/"],
            RouteRequirement.Roles,
            [UserRoleConstants.Admin]),
        new(
            [AppRoutes.Booking, AppRoutes.Profile, AppRoutes.AlertSettings],
            ["booking/", "profile/", "alert-settings/"],
            RouteRequirement.Authenticated,
            []),
        new(
            [AppRoutes.ViewingAppointments],
            ["viewings/"],
            RouteRequirement.Roles,
            [UserRoleConstants.Student, UserRoleConstants.Landlord])
    ];

    private readonly IAuthSessionState? _sessionState;

    public RouteGuardService()
    {
    }

    public RouteGuardService(IAuthSessionState sessionState)
    {
        _sessionState = sessionState;
    }

    public RouteAccessStatus EvaluateRouteAccess(string? routeUri, AuthUser? currentUser)
    {
        if (string.IsNullOrWhiteSpace(routeUri))
        {
            return RouteAccessStatus.Allowed;
        }

        var normalizedRoute = NormalizeRoute(routeUri);
        if (string.IsNullOrEmpty(normalizedRoute))
        {
            return RouteAccessStatus.Allowed;
        }

        var matchedRule = FindMatchingRule(normalizedRoute);
        if (matchedRule is null)
        {
            return RouteAccessStatus.Allowed;
        }

        return matchedRule.Requirement switch
        {
            RouteRequirement.GuestOnly => currentUser is not null
                ? RouteAccessStatus.RedirectGuestOnlyToHome
                : RouteAccessStatus.Allowed,

            RouteRequirement.Public => RouteAccessStatus.Allowed,

            RouteRequirement.Authenticated => currentUser is null
                ? RouteAccessStatus.RequiresAuthentication
                : RouteAccessStatus.Allowed,

            RouteRequirement.VerifiedChatUser => currentUser is null
                ? RouteAccessStatus.RequiresAuthentication
                : currentUser.CanUseChat
                    ? RouteAccessStatus.Allowed
                    : RouteAccessStatus.AccessDeniedRoleMismatch,

            RouteRequirement.Roles => EvaluateRoleRequirement(currentUser, matchedRule.AllowedRoles),

            _ => RouteAccessStatus.Allowed
        };
    }

    public async Task<RouteGuardDecision> InterceptNavigationAsync(
        string? routeUri,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (_sessionState is not null)
            {
                await _sessionState.EnsureInitializedAsync(cancellationToken);
            }

            var currentUser = _sessionState?.CurrentUser;
            var status = EvaluateRouteAccess(routeUri, currentUser);

            return status switch
            {
                RouteAccessStatus.Allowed => new RouteGuardDecision(
                    RouteAccessStatus.Allowed,
                    IsAllowed: true),

                RouteAccessStatus.RequiresAuthentication => new RouteGuardDecision(
                    RouteAccessStatus.RequiresAuthentication,
                    IsAllowed: false,
                    RedirectRoute: BuildLoginRedirectRoute(routeUri)),

                RouteAccessStatus.RedirectGuestOnlyToHome => new RouteGuardDecision(
                    RouteAccessStatus.RedirectGuestOnlyToHome,
                    IsAllowed: false,
                    RedirectRoute: AppRoutes.Explore),

                RouteAccessStatus.AccessDeniedRoleMismatch => new RouteGuardDecision(
                    RouteAccessStatus.AccessDeniedRoleMismatch,
                    IsAllowed: false,
                    RedirectRoute: AppRoutes.Explore,
                    AlertMessage: RoleMismatchAlertMessage),

                _ => new RouteGuardDecision(
                    RouteAccessStatus.RequiresAuthentication,
                    IsAllowed: false,
                    RedirectRoute: AppRoutes.Explore)
            };
        }
        catch
        {
            // Fail-closed: cancel navigation and redirect to a safe fallback route when guard check fails
            return new RouteGuardDecision(
                RouteAccessStatus.RequiresAuthentication,
                IsAllowed: false,
                RedirectRoute: AppRoutes.Explore);
        }
    }

    public string ResolvePostLoginRedirectRoute(string? returnUrl, AuthUser? authenticatedUser)
    {
        var defaultRoute = GetDefaultPostLoginRoute(authenticatedUser);

        if (string.IsNullOrWhiteSpace(returnUrl) || authenticatedUser is null)
        {
            return defaultRoute;
        }

        var candidate = returnUrl.Trim();
        if (string.IsNullOrWhiteSpace(candidate) || IsExternalOrInvalidUri(candidate))
        {
            return defaultRoute;
        }

        var normalizedBase = NormalizeRoute(candidate);
        if (string.IsNullOrEmpty(normalizedBase) || IsGuestOnlyRoute(normalizedBase))
        {
            return defaultRoute;
        }

        var accessStatus = EvaluateRouteAccess(candidate, authenticatedUser);
        if (accessStatus != RouteAccessStatus.Allowed)
        {
            return defaultRoute;
        }

        return FormatInternalNavigationRoute(candidate, normalizedBase);
    }

    private static string GetDefaultPostLoginRoute(AuthUser? authenticatedUser) =>
        authenticatedUser is not null &&
        string.Equals(authenticatedUser.Role, UserRoleConstants.Admin, StringComparison.OrdinalIgnoreCase)
            ? $"//{AppRoutes.AdminModerationShell}"
            : AppRoutes.Explore;

    string IRouteGuardService.BuildLoginRedirectRoute(string? targetRouteUri) =>
        BuildLoginRedirectRoute(targetRouteUri);

    public static string BuildLoginRedirectRoute(string? targetRouteUri)
    {
        var sanitized = SanitizeReturnUrl(targetRouteUri);
        if (string.IsNullOrEmpty(sanitized))
        {
            return $"//{AppRoutes.Login}";
        }

        return $"//{AppRoutes.Login}?returnUrl={Uri.EscapeDataString(sanitized)}";
    }

    public static string? SanitizeReturnUrl(string? rawRouteUri)
    {
        if (string.IsNullOrWhiteSpace(rawRouteUri))
        {
            return null;
        }

        var trimmed = rawRouteUri.Trim();
        if (IsExternalOrInvalidUri(trimmed))
        {
            return null;
        }

        var normalizedBase = NormalizeRoute(trimmed);
        if (string.IsNullOrEmpty(normalizedBase) || IsGuestOnlyRoute(normalizedBase))
        {
            return null;
        }

        return FormatInternalNavigationRoute(trimmed, normalizedBase);
    }

    public static string NormalizeRoute(string rawRoute)
    {
        var cleaned = rawRoute.Trim();

        var queryIndex = cleaned.IndexOf('?');
        if (queryIndex >= 0)
        {
            cleaned = cleaned[..queryIndex];
        }

        var hashIndex = cleaned.IndexOf('#');
        if (hashIndex >= 0)
        {
            cleaned = cleaned[..hashIndex];
        }

        cleaned = cleaned.TrimStart('/').TrimEnd('/');
        return cleaned.ToLowerInvariant();
    }

    private static RouteAccessStatus EvaluateRoleRequirement(AuthUser? currentUser, string[] allowedRoles)
    {
        if (currentUser is null)
        {
            return RouteAccessStatus.RequiresAuthentication;
        }

        foreach (var role in allowedRoles)
        {
            if (string.Equals(currentUser.Role, role, StringComparison.OrdinalIgnoreCase))
            {
                return RouteAccessStatus.Allowed;
            }
        }

        return RouteAccessStatus.AccessDeniedRoleMismatch;
    }

    private static RoutePolicyRule? FindMatchingRule(string normalizedRoute)
    {
        foreach (var rule in DefaultRules)
        {
            if (rule.Matches(normalizedRoute))
            {
                return rule;
            }
        }

        return null;
    }

    private static bool IsGuestOnlyRoute(string normalizedRoute) =>
        FindMatchingRule(normalizedRoute)?.Requirement == RouteRequirement.GuestOnly;

    private static string FormatInternalNavigationRoute(string rawRouteWithQuery, string normalizedBase)
    {
        if (normalizedBase == AppRoutes.Home)
        {
            return AppRoutes.Explore;
        }

        var querySuffix = string.Empty;
        var queryIndex = rawRouteWithQuery.IndexOf('?');
        if (queryIndex >= 0)
        {
            var fragmentIndex = rawRouteWithQuery.IndexOf('#', queryIndex);
            querySuffix = fragmentIndex >= 0
                ? rawRouteWithQuery[queryIndex..fragmentIndex]
                : rawRouteWithQuery[queryIndex..];
        }

        var rule = FindMatchingRule(normalizedBase);
        return rule?.IsRelativeStackRoute == true
            ? $"{normalizedBase}{querySuffix}"
            : $"//{normalizedBase}{querySuffix}";
    }

    private static bool IsExternalOrInvalidUri(string candidate)
    {
        var queryIndex = candidate.IndexOf('?');
        var pathSegment = queryIndex >= 0 ? candidate[..queryIndex] : candidate;

        return candidate.Contains("://", StringComparison.OrdinalIgnoreCase) ||
               candidate.StartsWith("http:", StringComparison.OrdinalIgnoreCase) ||
               candidate.StartsWith("https:", StringComparison.OrdinalIgnoreCase) ||
               candidate.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase) ||
               pathSegment.Contains(':', StringComparison.Ordinal) ||
               pathSegment.Contains('%', StringComparison.Ordinal);
    }
}
