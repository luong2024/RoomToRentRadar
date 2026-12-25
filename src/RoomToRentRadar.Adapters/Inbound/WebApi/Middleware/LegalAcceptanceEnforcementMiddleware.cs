using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Cosmos;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Adapters.Inbound.WebApi.Middleware;

/// <summary>
/// Enforces server-side Terms of Service and Privacy Policy acceptance for authenticated
/// non-Admin callers across protected API endpoints and SignalR hubs.
/// </summary>
public sealed class LegalAcceptanceEnforcementMiddleware
{
    public const string ErrorCode = "legal_acceptance_required";

    private readonly RequestDelegate _next;

    public LegalAcceptanceEnforcementMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(
        HttpContext context,
        IUserReader userReader,
        ITermsProvider termsProvider)
    {
        if (context.User.Identity?.IsAuthenticated != true)
        {
            await _next(context);
            return;
        }

        if (IsAllowListed(context))
        {
            await _next(context);
            return;
        }

        if (context.User.IsInRole(UserRole.Admin.ToRoleName()))
        {
            await _next(context);
            return;
        }

        var rawUserId = context.User.FindFirstValue(ClaimTypes.NameIdentifier)
                        ?? context.User.FindFirstValue("sub");
        if (!Guid.TryParse(rawUserId, out var userId) || userId == Guid.Empty)
        {
            await _next(context);
            return;
        }

        RoomToRentRadar.Domain.Entities.User? user;
        try
        {
            user = await userReader.GetByIdAsync(userId, context.RequestAborted);
        }
        catch (CosmosException ex) when (ex.StatusCode is HttpStatusCode.TooManyRequests
            or HttpStatusCode.ServiceUnavailable
            or HttpStatusCode.RequestTimeout)
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            var unavailable = new ProblemDetails
            {
                Status = StatusCodes.Status503ServiceUnavailable,
                Title = "Service Temporarily Unavailable",
                Detail = "Unable to verify legal acceptance status right now. Please retry.",
                Instance = context.Request.Path
            };
            unavailable.Extensions["code"] = "storage_unavailable";
            await context.Response.WriteAsJsonAsync(
                unavailable,
                options: null,
                contentType: "application/problem+json",
                cancellationToken: context.RequestAborted);
            return;
        }

        if (user is null || user.Role == UserRole.Admin)
        {
            await _next(context);
            return;
        }

        var current = termsProvider.GetCurrentTerms();
        var requiresTerms = user.RequiresTermsAcceptance(current.Terms.Version);
        var requiresPrivacy = user.RequiresPrivacyAcceptance(current.Privacy.Version);

        if (!requiresTerms && !requiresPrivacy)
        {
            await _next(context);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        var problem = new ProblemDetails
        {
            Status = StatusCodes.Status403Forbidden,
            Title = "Legal Acceptance Required",
            Detail = "You must review and accept the latest Terms of Service and Privacy Policy before accessing this resource.",
            Instance = context.Request.Path
        };
        problem.Extensions["code"] = ErrorCode;
        problem.Extensions["currentTermsVersion"] = current.Terms.Version;
        problem.Extensions["currentPrivacyVersion"] = current.Privacy.Version;
        problem.Extensions["currentTermsDocumentHash"] = current.Terms.DocumentHash;
        problem.Extensions["currentPrivacyDocumentHash"] = current.Privacy.DocumentHash;
        problem.Extensions["requiresTermsAcceptance"] = requiresTerms;
        problem.Extensions["requiresPrivacyAcceptance"] = requiresPrivacy;
        problem.Extensions["requiresLegalAcceptance"] = true;

        await context.Response.WriteAsJsonAsync(
            problem,
            options: null,
            contentType: "application/problem+json",
            cancellationToken: context.RequestAborted);
    }

    private static bool IsAllowListed(HttpContext context)
    {
        var endpoint = context.GetEndpoint();
        if (endpoint?.Metadata.GetMetadata<IAllowAnonymous>() is not null)
        {
            return true;
        }

        var path = context.Request.Path;
        return path.StartsWithSegments("/api/v1/terms/current") ||
               path.StartsWithSegments("/api/v1/auth/terms") ||
               path.StartsWithSegments("/api/v1/auth/refresh") ||
               path.StartsWithSegments("/api/v1/auth/logout") ||
               path.StartsWithSegments("/api/v1/auth/login") ||
               path.StartsWithSegments("/api/v1/auth/register") ||
               path.StartsWithSegments("/api/v1/auth/google") ||
               path.StartsWithSegments("/api/v1/payments/momo/webhook") ||
               path.StartsWithSegments("/health") ||
               path.StartsWithSegments("/api/v1/health");
    }
}
