namespace RoomToRentRadar.Api.Middlewares;

/// <summary>
/// Marks an action that uses a mutating HTTP method but changes nothing, for example a search whose
/// criteria travel in the body. BR-AUD-01 audits mutating requests, so <see cref="AuditLoggingMiddleware"/>
/// writes no entry for it. Never put this on an action that changes data or on a security event.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class ReadOnlyEndpointAttribute : Attribute;
