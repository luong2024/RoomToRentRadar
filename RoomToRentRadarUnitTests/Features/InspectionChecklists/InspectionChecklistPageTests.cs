using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Dispatching;
using Moq;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Models.InspectionChecklists;
using RoomToRentRadar.Services.InspectionChecklists;
using RoomToRentRadar.ViewModels.InspectionChecklists;
using RoomToRentRadar.Views.InspectionChecklists;

namespace RoomToRentRadarUnitTests.Features.InspectionChecklists;

[TestFixture]
[NonParallelizable]
public sealed class InspectionChecklistPageTests
{
    [Test]
    public async Task Back_WhileCleanReloadIsPending_ReturnsToPreviousPageAndCancelsRequest()
    {
        var previousApp = Application.Current;
        var dispatcher = new Mock<IDispatcher>();
        dispatcher.SetupGet(d => d.IsDispatchRequired).Returns(false);
        dispatcher.Setup(d => d.Dispatch(It.IsAny<Action>())).Returns<Action>(action => { action(); return true; });
        var provider = new Mock<IDispatcherProvider>();
        provider.Setup(p => p.GetForCurrentThread()).Returns(dispatcher.Object);
        DispatcherProvider.SetCurrent(provider.Object);
        InspectionChecklistViewModel? vm = null;
        var response = new TaskCompletionSource<InspectionChecklistDto>();
        var route = $"inspection-reload-test-{Guid.NewGuid():N}";
        try
        {
            var app = new TestApplication();
            Application.Current = app;
            var user = new AuthUser(Guid.NewGuid(), "student@test.com", "STUDENT", "LOCAL", true);
            var session = new Mock<IAuthSessionState>();
            session.SetupGet(s => s.IsAuthenticated).Returns(true);
            session.SetupGet(s => s.CurrentUser).Returns(user);
            session.SetupGet(s => s.SessionEpoch).Returns(1);
            session.Setup(s => s.EnsureInitializedAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
            var service = new Mock<IInspectionChecklistService>();
            var reads = 0;
            CancellationToken reloadToken = default;
            service.Setup(s => s.GetAsync("room-1", It.IsAny<(Guid UserId, long Epoch)>(), It.IsAny<CancellationToken>()))
                .Returns((string _, (Guid UserId, long Epoch) _, CancellationToken token) =>
                {
                    if (++reads == 1) return Task.FromException<InspectionChecklistDto>(new HttpRequestException("Offline"));
                    reloadToken = token;
                    return response.Task;
                });
            vm = new InspectionChecklistViewModel(service.Object, session.Object, Mock.Of<INavigationService>());
            vm.ApplyQueryAttributes(new Dictionary<string, object> { ["roomId"] = "room-1" });
            var page = new InspectionChecklistPage(vm);
            var previousPage = new ContentPage();
            var shell = new Shell();
            shell.Items.Add(new ShellContent { Route = "inspection-home", Content = previousPage });
            app.Root = shell;
            ((IApplication)app).CreateWindow(null!);
            Assert.That(Shell.Current, Is.SameAs(shell));
            Routing.RegisterRoute(route, new PageFactory(page));
            await shell.GoToAsync($"{route}?roomId=room-1", false).WaitAsync(TimeSpan.FromSeconds(5));
            if (!vm.IsCurrentOwner) ((IPageController)page).SendAppearing();
            Assert.That(vm.RoomId, Is.EqualTo("room-1"));
            if (reads == 0) await vm.ActivateAsync();
            Assert.That(reads, Is.EqualTo(1));
            Assert.That(vm.HasError, Is.True);
            Assert.That(vm.HasUnsavedChanges, Is.False);
            Assert.That(shell.CurrentPage, Is.SameAs(page));
            var reload = page.GetVisualTreeDescendants().OfType<Button>()
                .Single(button => button.AutomationId == "ReloadInspectionChecklist");

            ((IButtonController)reload).SendClicked();
            Assert.That(vm.IsLoading, Is.True);
            await shell.GoToAsync("..", false).WaitAsync(TimeSpan.FromSeconds(5));

            Assert.That(shell.CurrentPage, Is.SameAs(previousPage));
            Assert.That(reloadToken.IsCancellationRequested, Is.True);
            Assert.That(vm.HasUnsavedChanges, Is.False);
        }
        finally
        {
            vm?.Deactivate();
            response.TrySetResult(InspectionChecklistServiceTests.Checklist());
            Routing.UnRegisterRoute(route);
            Application.Current = previousApp;
            DispatcherProvider.SetCurrent(null);
        }
    }

    private sealed class PageFactory(Page page) : RouteFactory
    {
        public override Element GetOrCreate() => page;
        public override Element GetOrCreate(IServiceProvider services) => page;
    }

    private sealed class TestApplication : RoomToRentRadar.App
    {
        public Page Root { get; set; } = null!;
        protected override Window CreateWindow(IActivationState? activationState) => new(Root);
    }
}
