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

    [Fact]
    public async Task DrawerNavigation_And_AiChatPrompt_AppendsUserAndBotReplies()
    {
        var vm = new SupportCenterViewModel(new MockSupportCenterService());

        vm.IsDrawerOpen.Should().BeFalse();
        vm.OpenDrawerCommand.Execute(null);
        vm.IsDrawerOpen.Should().BeTrue();
        vm.IsMenuView.Should().BeTrue();

        vm.OpenChatViewCommand.Execute(null);
        vm.IsChatView.Should().BeTrue();
        vm.CanGoBack.Should().BeTrue();
        vm.DrawerTitle.Should().Be("Chat bot AI");

        var initialCount = vm.ChatMessages.Count;
        await vm.SendQuickPromptCommand.ExecuteAsync("Tìm phòng dưới 2 triệu gần ICTU");

        vm.ChatMessages.Count.Should().Be(initialCount + 2);
        vm.ChatMessages[^2].IsUser.Should().BeTrue();
        vm.ChatMessages[^1].IsUser.Should().BeFalse();
        vm.ChatMessages[^1].Text.Should().NotBeNullOrWhiteSpace();

        vm.ShowMenuCommand.Execute(null);
        vm.IsMenuView.Should().BeTrue();

        vm.CloseDrawerCommand.Execute(null);
        vm.IsDrawerOpen.Should().BeFalse();
    }

    [Fact]
    public async Task SubmitFeedback_ValidatesEmailAndBody_BeforeSubmitting()
    {
        var vm = new SupportCenterViewModel(new MockSupportCenterService());
        vm.OpenDrawerCommand.Execute(null);
        vm.OpenFeedbackViewCommand.Execute(null);
        vm.IsFeedbackView.Should().BeTrue();

        vm.FeedbackEmail = "invalid-email";
        vm.FeedbackBody = "Quá ngắn";
        await vm.SubmitFeedbackCommand.ExecuteAsync(null);
        vm.HasFeedbackError.Should().BeTrue();
        vm.IsDrawerOpen.Should().BeTrue();

        vm.FeedbackEmail = "sinhvien@ictu.edu.vn";
        vm.FeedbackBody = "Mong bổ sung thêm lọc phòng có máy giặt gần cổng sau ICTU.";
        await vm.SubmitFeedbackCommand.ExecuteAsync(null);

        vm.HasFeedbackError.Should().BeFalse();
        vm.IsDrawerOpen.Should().BeFalse();
        vm.FeedbackEmail.Should().BeEmpty();
        vm.FeedbackBody.Should().BeEmpty();
        vm.HasToast.Should().BeTrue();
    }
}
