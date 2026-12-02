using RoomToRentRadar.Api.Features.Auth;
using RoomToRentRadar.Shared.Auth;
using RoomToRentRadar.Shared.Profile;

namespace RoomToRentRadar.Api.Tests.Unit;

[TestFixture]
public sealed class ProfileDetailsValidatorTests
{
    [Test]
    public void TryCreate_WithStudentRequest_NormalizesFields()
    {
        var request = new UpdateUserProfileDetailsRequest(
            "  0901 234 567 ",
            new DateTime(2003, 5, 12, 23, 59, 0),
            " Nam ",
            "  Đại học Bách khoa  ",
            " Khoa học máy tính ",
            " Năm 3 ",
            " 3 – 5 triệu/tháng ",
            " Quận 10 ",
            " Phòng trọ ",
            new DateTime(2026, 12, 20, 8, 0, 0),
            " 6 tháng ",
            " 1 người ",
            " Không yêu cầu ",
            true,
            false,
            "  Giới thiệu  ",
            "Business ignored",
            "Address ignored");

        var success = ProfileDetailsValidator.TryCreate(
            request,
            UserRole.Student,
            out var command,
            out var problem);

        Assert.Multiple(() =>
        {
            Assert.That(success, Is.True);
            Assert.That(problem, Is.Null);
            Assert.That(command.Phone, Is.EqualTo("0901234567"));
            Assert.That(command.DateOfBirth, Is.EqualTo(new DateTime(2003, 5, 12)));
            Assert.That(command.Gender, Is.EqualTo("Nam"));
            Assert.That(command.University, Is.EqualTo("Đại học Bách khoa"));
            Assert.That(command.Major, Is.EqualTo("Khoa học máy tính"));
            Assert.That(command.AcademicYear, Is.EqualTo("Năm 3"));
            Assert.That(command.Budget, Is.EqualTo("3 – 5 triệu/tháng"));
            Assert.That(command.PreferredLocation, Is.EqualTo("Quận 10"));
            Assert.That(command.RoomType, Is.EqualTo("Phòng trọ"));
            Assert.That(command.MoveInDate, Is.EqualTo(new DateTime(2026, 12, 20)));
            Assert.That(command.RentalDuration, Is.EqualTo("6 tháng"));
            Assert.That(command.Occupants, Is.EqualTo("1 người"));
            Assert.That(command.GenderPreference, Is.EqualTo("Không yêu cầu"));
            Assert.That(command.HasPets, Is.True);
            Assert.That(command.IsSmoker, Is.False);
            Assert.That(command.Introduction, Is.EqualTo("Giới thiệu"));
            Assert.That(command.BusinessName, Is.Empty);
            Assert.That(command.ContactAddress, Is.Empty);
        });
    }

    [Test]
    public void TryCreate_WithLandlordRequest_KeepsBusinessFieldsOnly()
    {
        var request = new UpdateUserProfileDetailsRequest(
            "0901234567",
            new DateTime(2003, 5, 12),
            "Nam",
            "University ignored",
            "Major ignored",
            "Year ignored",
            "Budget ignored",
            "Location ignored",
            "Room type ignored",
            new DateTime(2026, 12, 20),
            "Duration ignored",
            "Occupants ignored",
            "Preference ignored",
            true,
            true,
            " Giới thiệu ",
            " Nhà trọ Bình An ",
            " 12 Nguyễn Trãi, Quận 5 ");

        var success = ProfileDetailsValidator.TryCreate(
            request,
            UserRole.Landlord,
            out var command,
            out var problem);

        Assert.Multiple(() =>
        {
            Assert.That(success, Is.True);
            Assert.That(problem, Is.Null);
            Assert.That(command.Phone, Is.EqualTo("0901234567"));
            Assert.That(command.BusinessName, Is.EqualTo("Nhà trọ Bình An"));
            Assert.That(command.ContactAddress, Is.EqualTo("12 Nguyễn Trãi, Quận 5"));
            Assert.That(command.Introduction, Is.EqualTo("Giới thiệu"));
            Assert.That(command.DateOfBirth, Is.Null);
            Assert.That(command.Gender, Is.Empty);
            Assert.That(command.University, Is.Empty);
            Assert.That(command.PreferredLocation, Is.Empty);
            Assert.That(command.MoveInDate, Is.Null);
            Assert.That(command.HasPets, Is.False);
            Assert.That(command.IsSmoker, Is.False);
        });
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("090123456")]
    [TestCase("1901234567")]
    [TestCase("09012345ab")]
    public void TryCreate_WithInvalidPhone_ReturnsPhoneProblem(string? phone)
    {
        var request = new UpdateUserProfileDetailsRequest(Phone: phone);

        var success = ProfileDetailsValidator.TryCreate(
            request,
            UserRole.Student,
            out _,
            out var problem);

        AssertInvalidField(success, problem, "phone");
    }

    [Test]
    public void TryCreate_WithFutureBirthDate_ReturnsBirthDateProblem()
    {
        var request = new UpdateUserProfileDetailsRequest(
            "0901234567",
            DateTime.Today.AddDays(1));

        var success = ProfileDetailsValidator.TryCreate(
            request,
            UserRole.Student,
            out _,
            out var problem);

        AssertInvalidField(success, problem, "date_of_birth");
    }

    [Test]
    public void TryCreate_WithUnknownGender_ReturnsGenderProblem()
    {
        var request = new UpdateUserProfileDetailsRequest("0901234567", Gender: "Không rõ");

        var success = ProfileDetailsValidator.TryCreate(
            request,
            UserRole.Student,
            out _,
            out var problem);

        AssertInvalidField(success, problem, "gender");
    }

    [Test]
    public void TryCreate_WithTooLongIntroduction_ReturnsIntroductionProblem()
    {
        var request = new UpdateUserProfileDetailsRequest(
            "0901234567",
            Introduction: new string('a', ProfileLimits.IntroductionMaxLength + 1));

        var success = ProfileDetailsValidator.TryCreate(
            request,
            UserRole.Student,
            out _,
            out var problem);

        AssertInvalidField(success, problem, "introduction");
    }

    [Test]
    public void TryCreate_WithTooLongUniversity_ReturnsUniversityProblem()
    {
        var request = new UpdateUserProfileDetailsRequest(
            "0901234567",
            University: new string('a', ProfileLimits.UniversityMaxLength + 1));

        var success = ProfileDetailsValidator.TryCreate(
            request,
            UserRole.Student,
            out _,
            out var problem);

        AssertInvalidField(success, problem, "university");
    }

    [Test]
    public void TryCreate_WithTooLongBusinessName_ReturnsBusinessNameProblem()
    {
        var request = new UpdateUserProfileDetailsRequest(
            "0901234567",
            BusinessName: new string('a', ProfileLimits.BusinessNameMaxLength + 1));

        var success = ProfileDetailsValidator.TryCreate(
            request,
            UserRole.Landlord,
            out _,
            out var problem);

        AssertInvalidField(success, problem, "business_name");
    }

    [Test]
    public void TryCreate_WithEmptyOptionalFields_SucceedsWithDefaults()
    {
        var request = new UpdateUserProfileDetailsRequest("0901234567");

        var success = ProfileDetailsValidator.TryCreate(
            request,
            UserRole.Student,
            out var command,
            out var problem);

        Assert.Multiple(() =>
        {
            Assert.That(success, Is.True);
            Assert.That(problem, Is.Null);
            Assert.That(command.Phone, Is.EqualTo("0901234567"));
            Assert.That(command.DateOfBirth, Is.Null);
            Assert.That(command.University, Is.Empty);
            Assert.That(command.Introduction, Is.Empty);
        });
    }

    private static void AssertInvalidField(bool success, Microsoft.AspNetCore.Mvc.ProblemDetails? problem, string field)
    {
        Assert.Multiple(() =>
        {
            Assert.That(success, Is.False);
            Assert.That(problem, Is.Not.Null);
            Assert.That(problem!.Extensions["code"], Is.EqualTo("invalid_profile_field"));
            Assert.That(problem.Extensions["field"], Is.EqualTo(field));
        });
    }
}
