using System.Globalization;
using NSubstitute;
using NUnit.Framework;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadarUnitTests.PageModels;

[TestFixture]
public class RoleSelectionPageModelTests
{
    private INavigationService _navigation = null!;

    [SetUp]
    public void SetUp()
    {
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));
        _navigation = Substitute.For<INavigationService>();
    }

    [TearDown]
    public void TearDown()
    {
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));
    }

    [Test]
    public void SelectStudentAndLandlordCommands_ToggleSelectionState()
    {
        var sut = new RoleSelectionPageModel(_navigation);

        Assert.Multiple(() =>
        {
            Assert.That(sut.SelectedRole, Is.EqualTo("Student"));
            Assert.That(sut.IsStudentSelected, Is.True);
            Assert.That(sut.IsLandlordSelected, Is.False);
        });

        sut.SelectLandlordCommand.Execute(null);
        Assert.Multiple(() =>
        {
            Assert.That(sut.SelectedRole, Is.EqualTo("Landlord"));
            Assert.That(sut.IsStudentSelected, Is.False);
            Assert.That(sut.IsLandlordSelected, Is.True);
        });

        sut.SelectStudentCommand.Execute(null);
        Assert.Multiple(() =>
        {
            Assert.That(sut.SelectedRole, Is.EqualTo("Student"));
            Assert.That(sut.IsStudentSelected, Is.True);
            Assert.That(sut.IsLandlordSelected, Is.False);
        });
    }

    [Test]
    public async Task ContinueCommand_NavigatesToRegisterWithSelectedRole()
    {
        var sut = new RoleSelectionPageModel(_navigation);
        sut.SelectLandlordCommand.Execute(null);

        await sut.ContinueCommand.ExecuteAsync(null);

        await _navigation.Received(1).GoToAsync(
            AppRoutes.Register,
            Arg.Is<IDictionary<string, object>>(p =>
                p.ContainsKey("role") && Equals(p["role"], "Landlord")));
    }

    [Test]
    public void CultureChange_UpdatesLocalizedRoleSelectionLabels()
    {
        var sut = new RoleSelectionPageModel(_navigation);
        var changed = new List<string?>();
        sut.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        Assert.That(sut.HeaderTitleText, Is.EqualTo("Choose Your Role"));

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));

        Assert.Multiple(() =>
        {
            Assert.That(sut.HeaderTitleText, Is.EqualTo("Chọn vai trò"));
            Assert.That(sut.StudentTitleText, Is.EqualTo("Sinh viên / Người thuê"));
            Assert.That(sut.LandlordTitleText, Is.EqualTo("Chủ trọ / Chủ nhà"));
            Assert.That(sut.ContinueText, Is.EqualTo("Tiếp tục với vai trò đã chọn"));
            Assert.That(changed, Does.Contain(nameof(RoleSelectionPageModel.HeaderTitleText)));
            Assert.That(changed, Does.Contain(nameof(RoleSelectionPageModel.ContinueText)));
        });
    }
}
