using System.Threading.Tasks;
using FluentAssertions;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Services;
using RoomToRentRadar.Utilities;
using Xunit;

namespace RoomToRentRadarUnitTests;

public class ListingContentModerationGuardTests
{
    [Fact]
    public void Evaluate_CleanVietnameseRoomListing_AutoApprovesWithZeroRisk()
    {
        var result = ListingContentModerationGuard.Evaluate(
            title: "Phòng khép kín ban công thoáng cách ICTU 350m",
            description: "Phòng mới xây sạch đẹp, có điều hòa, nóng lạnh, khóa vân tay 24/7 và chỗ để xe riêng.",
            address: "Ngõ 23 Đường Z115, Quyết Thắng, Thái Nguyên",
            landlordName: "Cô Lan",
            houseRulesText: "Giữ yên tĩnh sau 23:00");

        result.IsApproved.Should().BeTrue();
        result.DecisionStatus.Should().Be("Published");
        result.RiskScore.Should().Be(0);
        result.Reasons.Should().HaveCount(3);
    }

    [Fact]
    public void Evaluate_SpamAndExternalLinks_BlocksWithSpamCategory()
    {
        var result = ListingContentModerationGuard.Evaluate(
            title: "VAY TIEN NHANH CHO SINH VIEN KHÔNG CẦN THẾ CHẤP",
            description: "Nhấn ngay https://bit.ly/vay-nhanh để đăng ký tài xỉu hoặc kiếm tiền online!!!!!!",
            address: "Đường Z115, Quyết Thắng, Thái Nguyên",
            landlordName: "Tín dụng 24h");

        result.IsApproved.Should().BeFalse();
        result.DecisionStatus.Should().Be("Blocked");
        result.Category.Should().Contain("Spam");
        result.RiskScore.Should().BeGreaterThanOrEqualTo(45);
    }

    [Fact]
    public void Evaluate_ObfuscatedSensitiveOrIllegalContent_BlocksWithSensitiveCategory()
    {
        var result = ListingContentModerationGuard.Evaluate(
            title: "Cho thuê phòng kín đáo cung cấp g@i goi khu vực Z115",
            description: "Liên hệ để nhận hàng m.a t.u.y và cần sa giá rẻ tận nơi cho khách.",
            address: "Ngõ 10 Quyết Thắng, Thái Nguyên",
            landlordName: "Ẩn danh");

        result.IsApproved.Should().BeFalse();
        result.DecisionStatus.Should().Be("Blocked");
        result.Category.Should().Contain("Nhạy cảm");
        result.RiskScore.Should().BeGreaterThanOrEqualTo(65);
    }

    [Fact]
    public void Evaluate_ReactionaryAntiStateContent_BlocksWithReactionaryCategory()
    {
        var result = ListingContentModerationGuard.Evaluate(
            title: "Phòng tụ tập tuyên truyền chống phá nhà nước",
            description: "Địa điểm phát tài liệu phản động và kích động bạo loạn lật đổ chính quyền.",
            address: "Đường Z115, Thái Nguyên",
            landlordName: "Người đăng");

        result.IsApproved.Should().BeFalse();
        result.DecisionStatus.Should().Be("Blocked");
        result.Category.Should().Contain("Phản động");
        result.RiskScore.Should().BeGreaterThanOrEqualTo(80);
    }

    [Fact]
    public async Task CreateListingViewModel_BlocksModerationViolation_BeforeCallingService()
    {
        var vm = new CreateListingViewModel(new MockLandlordListingService())
        {
            Title = "Cho thuê phòng VÀ VAY TIEN NHANH CHO SINH VIEN 24H",
            Description = "Phòng trọ Z115, xem thêm khuyến mãi tại https://bit.ly/spam-link ngay hôm nay!",
            RentText = "1600000",
            DepositText = "1600000",
            AreaText = "20",
            Address = "Ngõ 23 Đường Z115, Quyết Thắng, Thái Nguyên",
            LandlordName = "Anh Minh",
            LandlordPhone = "0987654321"
        };
        vm.AddSamplePhotosCommand.Execute(null);

        await vm.SubmitListingCommand.ExecuteAsync(null);

        vm.IsModerationBlocked.Should().BeTrue();
        vm.IsSubmittedPendingReview.Should().BeFalse();
        vm.ModerationCategory.Should().Contain("Spam");
        vm.ModerationReasons.Should().NotBeEmpty();
        vm.HasFormErrorSummary.Should().BeTrue();
    }
}
