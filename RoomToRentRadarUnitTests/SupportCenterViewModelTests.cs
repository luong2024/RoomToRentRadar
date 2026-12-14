using FluentAssertions;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Services;
using Xunit;

namespace RoomToRentRadarUnitTests;

public class SupportCenterViewModelTests
{
    [Fact]
    public async Task SupportDrawer_OpenCloseAndMenuActions_UpdatesStateAndToasts()
    {
        var vm = new SupportCenterViewModel(new MockSupportCenterService());

        vm.IsDrawerOpen.Should().BeFalse();
        vm.OpenDrawerCommand.Execute(null);
        vm.IsDrawerOpen.Should().BeTrue();
        vm.DrawerTitle.Should().Be("Trung tâm hỗ trợ");

        vm.CallHotlineCommand.Execute(null);
        vm.HasToast.Should().BeTrue();
        vm.ToastMessage.Should().Contain(SupportCenterViewModel.SupportHotline);

        vm.CopyHotlinePhoneCommand.Execute(null);
        vm.ToastMessage.Should().Contain(SupportCenterViewModel.SupportPhone);

        await vm.ShowFaqCommand.ExecuteAsync(null);
        vm.ToastMessage.Should().Contain("FAQ");

        vm.ReportIssueCommand.Execute(null);
        vm.ToastMessage.Should().Contain("Group 3");

        vm.CloseDrawerCommand.Execute(null);
        vm.IsDrawerOpen.Should().BeFalse();
    }
}
