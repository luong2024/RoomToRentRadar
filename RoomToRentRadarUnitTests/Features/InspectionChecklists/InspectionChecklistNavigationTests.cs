using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Localization;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Infrastructure.Services;
using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Infrastructure.DependencyInjection;
using RoomToRentRadar.Models.RoomDetails;
using RoomToRentRadar.Services.RoomDetails;
using RoomToRentRadar.Services.RoomListings;
using RoomToRentRadar.Services.InspectionChecklists;
using RoomToRentRadar.ViewModels.InspectionChecklists;
using RoomToRentRadar.ViewModels.RoomDetails;
using RoomToRentRadar.Views.InspectionChecklists;

namespace RoomToRentRadarUnitTests.Features.InspectionChecklists;

[TestFixture]
public sealed class InspectionChecklistNavigationTests
{
    [Test]
    public void MobileRegistration_ResolvesChecklistStateWithTransientLifetime()
    {
        var services = new ServiceCollection();
        services.AddMobileInfrastructure().AddMobileFeatures();
        Assert.That(services.Single(s => s.ServiceType == typeof(InspectionChecklistPage)).Lifetime,
            Is.EqualTo(ServiceLifetime.Transient));
        services.AddSingleton(Mock.Of<IAuthSessionState>());
        services.AddSingleton(Mock.Of<IAuthenticationSessionService>());
        services.AddSingleton(Mock.Of<INavigationService>());
        services.AddSingleton(Mock.Of<IApiClient>());
        using var provider = services.BuildServiceProvider();
        Assert.That(provider.GetRequiredService<IInspectionChecklistService>(), Is.TypeOf<InspectionChecklistService>());
        var first = provider.GetRequiredService<InspectionChecklistViewModel>();
        var second = provider.GetRequiredService<InspectionChecklistViewModel>();
        Assert.That(first, Is.Not.SameAs(second));
    }

    [Test]
    public async Task RoomDetail_AnnouncesChecklistActionAndNavigatesWithEncodedRoomContext()
    {
        var session = new Mock<IAuthenticationSessionService>();
        session.SetupGet(s => s.IsAuthenticated).Returns(true);
        session.SetupGet(s => s.CurrentUser).Returns(new AuthUser(Guid.NewGuid(), "student@test.com", "student", "LOCAL", true));
        string? route = null;
        var vm = new RoomDetailViewModel(Mock.Of<IRoomDetailService>(), Mock.Of<IErrorHandler>(), session.Object,
            Mock.Of<IFavouritesCoordinator>(), Mock.Of<IFavouriteIdsReader>(),
            navigateAsync: value => { route = value; return Task.CompletedTask; });
        var notified = new List<string?>();
        vm.PropertyChanged += (_, e) => notified.Add(e.PropertyName);
        vm.Room = new RoomDetailModel { Id = "room A", Title = "Room & A" };
        Assert.That(vm.ShowInspectionChecklistAction, Is.True);
        Assert.That(notified, Does.Contain(nameof(vm.ShowInspectionChecklistAction)));
        await vm.OpenInspectionChecklistCommand.ExecuteAsync(null);
        Assert.That(route, Does.StartWith("inspection-checklist?roomId=room%20A&title=Room%20%26%20A"));
    }

    [TestCase("STUDENT", RouteAccessStatus.Allowed)]
    [TestCase("student", RouteAccessStatus.Allowed)]
    [TestCase("LANDLORD", RouteAccessStatus.AccessDeniedRoleMismatch)]
    [TestCase("ADMIN", RouteAccessStatus.AccessDeniedRoleMismatch)]
    [TestCase(null, RouteAccessStatus.RequiresAuthentication)]
    public void ChecklistRoute_EnforcesStudentRole(string? role, RouteAccessStatus expected)
    {
        var user = role is null ? null : new AuthUser(Guid.NewGuid(), "user@test.com", role, "LOCAL", true);
        var route = $"{AppRoutes.InspectionChecklist}?roomId=room%20A";
        var guard = new RouteGuardService();
        Assert.That(guard.EvaluateRouteAccess(route, user), Is.EqualTo(expected));
        if (expected == RouteAccessStatus.Allowed)
            Assert.That(guard.ResolvePostLoginRedirectRoute(route, user), Is.EqualTo(route));
    }

    [TestCase("en", "Locks", "1 of 4 checked")]
    [TestCase("vi", "Khóa cửa", "Đã kiểm tra 1/4 mục")]
    public void ChecklistStrings_LocalizeItemAndProgress(string language, string locks, string progress)
    {
        var resources = LocalizationResourceManager.Instance;
        var original = resources.CurrentCulture;
        try
        {
            resources.SetCulture(new CultureInfo(language));
            Assert.That(resources["Inspection_Item_locks"], Is.EqualTo(locks));
            Assert.That(string.Format(resources.CurrentCulture, resources["Inspection_Progress"], 1, 4), Is.EqualTo(progress));
            Assert.That(resources["Inspection_Conflict"], Does.Not.StartWith("Inspection_"));
        }
        finally { resources.SetCulture(original); }
    }
}
