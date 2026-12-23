using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Moq;
using RoomToRentRadar.Adapters.Inbound.WebApi.Authorization;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Adapters.Inbound.WebApi.Controllers;
using RoomToRentRadar.Adapters.Inbound.WebApi.RateLimiting;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Inbound;

namespace RoomToRentRadar.Adapters.Tests.Inbound;

[TestFixture]
public sealed class RentalCostEstimatesControllerTests
{
    [Test]
    public void Controller_RequiresStudentOnlyAuthorizationPolicy()
    {
        var attributes = typeof(RentalCostEstimatesController)
            .GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true)
            .Cast<AuthorizeAttribute>();

        Assert.That(attributes.Select(a => a.Policy), Does.Contain(AuthorizationPolicies.StudentOnly));
    }

    [Test]
    public void Controller_AppliesRentalCostEstimatesRateLimitingPolicy()
    {
        var attributes = typeof(RentalCostEstimatesController)
            .GetCustomAttributes(typeof(EnableRateLimitingAttribute), inherit: true)
            .Cast<EnableRateLimitingAttribute>();

        Assert.That(attributes.Select(a => a.PolicyName), Does.Contain(RateLimitingPolicies.RentalCostEstimates));
    }

    [Test]
    public void Calculate_MissingUserIdClaim_ReturnsUnauthorizedWithoutCallingUseCase()
    {
        var calculateUseCase = new Mock<ICalculateRentalCostUseCase>(MockBehavior.Strict);
        var controller = CreateController(calculate: calculateUseCase.Object, userId: null);

        var result = controller.Calculate(new RentalCostCalculationRequest(MonthlyRent: 2_000_000m));

        Assert.That(result, Is.TypeOf<UnauthorizedObjectResult>());
        calculateUseCase.VerifyNoOtherCalls();
    }

    [Test]
    public async Task Create_AuthenticatedStudent_UsesClaimTenantIdAndReturnsCreatedAtAction()
    {
        var tenantId = Guid.NewGuid();
        var estimateId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        var createUseCase = new Mock<ICreateRentalCostEstimateUseCase>(MockBehavior.Strict);
        createUseCase
            .Setup(u => u.ExecuteAsync(
                tenantId,
                It.Is<CreateRentalCostEstimateCommand>(c => c.MonthlyRent == 2_500_000m),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RentalCostEstimateDto(
                estimateId, tenantId, "Room", null,
                2_500_000m, 0m, 0m, 0m, 0m, 0m, 2_500_000m, 0m, 0m,
                2_500_000m, 2_500_000m, now, now));

        var controller = CreateController(create: createUseCase.Object, userId: tenantId);

        var result = await controller.Create(
            new CreateRentalCostEstimateRequest(MonthlyRent: 2_500_000m, SecurityDeposit: 2_500_000m, Title: "Room"),
            CancellationToken.None);

        Assert.That(result, Is.TypeOf<CreatedAtActionResult>());
        var createdResult = (CreatedAtActionResult)result;
        Assert.That(createdResult.ActionName, Is.EqualTo(nameof(RentalCostEstimatesController.GetById)));
        createUseCase.VerifyAll();
    }

    private static RentalCostEstimatesController CreateController(
        ICalculateRentalCostUseCase? calculate = null,
        ICreateRentalCostEstimateUseCase? create = null,
        Guid? userId = null)
    {
        var controller = new RentalCostEstimatesController(
            calculate ?? Mock.Of<ICalculateRentalCostUseCase>(),
            create ?? Mock.Of<ICreateRentalCostEstimateUseCase>(),
            Mock.Of<IGetMyRentalCostEstimatesUseCase>(),
            Mock.Of<IGetRentalCostEstimateByIdUseCase>(),
            Mock.Of<IDeleteRentalCostEstimateUseCase>());

        var claims = userId is Guid id
            ? new[] { new Claim(ClaimTypes.NameIdentifier, id.ToString("D")) }
            : [];

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test"))
            }
        };

        return controller;
    }
}
