using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using RoomToRentRadar.Adapters.Inbound.WebApi.Middleware;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Adapters.Tests.Inbound;

public class GlobalExceptionHandlerTests
{
    private readonly GlobalExceptionHandler _handler = new(NullLogger<GlobalExceptionHandler>.Instance);

    private static IEnumerable<TestCaseData> ExceptionMappingCases()
    {
        yield return new TestCaseData(
            new RequestValidationException("email", "Email is required."),
            StatusCodes.Status400BadRequest);
        yield return new TestCaseData(
            new ValidationException("CampusId", "Campus ID is required."),
            StatusCodes.Status400BadRequest);
        yield return new TestCaseData(
            new ListingDomainException("electricityFee", "electricityFee amount must be a whole VND amount."),
            StatusCodes.Status400BadRequest);
        yield return new TestCaseData(
            new InvalidEmailException("Invalid email."),
            StatusCodes.Status400BadRequest);
        yield return new TestCaseData(
            new InvalidRoleException("Invalid role."),
            StatusCodes.Status400BadRequest);
        yield return new TestCaseData(
            new AdminSelfRegistrationForbiddenException(),
            StatusCodes.Status400BadRequest);
        yield return new TestCaseData(
            new DuplicateEmailException(),
            StatusCodes.Status409Conflict);
        yield return new TestCaseData(
            new ExternalIdentityConflictException(),
            StatusCodes.Status409Conflict);
        yield return new TestCaseData(
            new AuthenticationFailedException(),
            StatusCodes.Status401Unauthorized);
        yield return new TestCaseData(
            new InvalidGoogleTokenException(),
            StatusCodes.Status401Unauthorized);
        yield return new TestCaseData(
            new InvalidRefreshTokenException(),
            StatusCodes.Status401Unauthorized);
        yield return new TestCaseData(
            new UserInactiveException(),
            StatusCodes.Status401Unauthorized);
        yield return new TestCaseData(
            new NotFoundException("Room was not found."),
            StatusCodes.Status404NotFound);
        yield return new TestCaseData(
            new RentalCostValidationException("monthlyRent", "monthlyRent must be greater than 0."),
            StatusCodes.Status400BadRequest);
        yield return new TestCaseData(
            new RentalCostEstimateNotFoundException(Guid.NewGuid()),
            StatusCodes.Status404NotFound);
        yield return new TestCaseData(
            new RentalCostEstimateAccessDeniedException(Guid.NewGuid()),
            StatusCodes.Status403Forbidden);
        yield return new TestCaseData(
            new RentalCostEstimateQuotaExceededException(50),
            StatusCodes.Status409Conflict);
        yield return new TestCaseData(
            new RouteNotFoundException(),
            StatusCodes.Status404NotFound);
        yield return new TestCaseData(
            new RoutingProviderUnavailableException("OSRM is unavailable."),
            StatusCodes.Status502BadGateway);
        yield return new TestCaseData(
            new RoutingProviderTimeoutException(),
            StatusCodes.Status504GatewayTimeout);
        yield return new TestCaseData(
            new InvalidOperationException("Unexpected failure"),
            StatusCodes.Status500InternalServerError);
    }

    [TestCaseSource(nameof(ExceptionMappingCases))]
    public async Task TryHandleAsync_ShouldMapExceptionsToExpectedProblemDetailsStatusCode(
        Exception exception,
        int expectedStatusCode)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = "/api/v1/auth/login";
        using var bodyStream = new MemoryStream();
        context.Response.Body = bodyStream;

        var handled = await _handler.TryHandleAsync(context, exception, CancellationToken.None);

        bodyStream.Position = 0;
        var problemDetails = await JsonSerializer.DeserializeAsync<ProblemDetails>(
            bodyStream,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

        Assert.Multiple(() =>
        {
            Assert.That(handled, Is.True);
            Assert.That(context.Response.StatusCode, Is.EqualTo(expectedStatusCode));
            Assert.That(problemDetails, Is.Not.Null);
            Assert.That(problemDetails!.Status, Is.EqualTo(expectedStatusCode));
            Assert.That(problemDetails.Instance, Is.EqualTo("/api/v1/auth/login"));
        });
    }

    [Test]
    public async Task TryHandleAsync_ListingDomainException_IncludesFieldErrorsExtension()
    {
        var context = new DefaultHttpContext();
        context.Request.Path = "/api/v1/landlord/listings";
        using var bodyStream = new MemoryStream();
        context.Response.Body = bodyStream;

        var exception = new ListingDomainException("contactPhone", "Contact phone is invalid.");
        await _handler.TryHandleAsync(context, exception, CancellationToken.None);

        bodyStream.Position = 0;
        using var json = await JsonDocument.ParseAsync(bodyStream);

        Assert.Multiple(() =>
        {
            Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status400BadRequest));
            Assert.That(json.RootElement.GetProperty("errors").GetProperty("contactPhone")[0].GetString(),
                Is.EqualTo("Contact phone is invalid."));
        });
    }
}
