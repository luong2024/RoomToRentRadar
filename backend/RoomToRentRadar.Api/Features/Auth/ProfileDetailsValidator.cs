using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Ports.Models.Auth;
using RoomToRentRadar.Shared.Auth;
using RoomToRentRadar.Shared.Profile;

namespace RoomToRentRadar.Api.Features.Auth;

public static class ProfileDetailsValidator
{
    public static bool TryCreate(
        UpdateUserProfileDetailsRequest request,
        UserRole role,
        out UpdateProfileDetailsCommand command,
        out ProblemDetails? problem)
    {
        command = null!;
        problem = null;

        if (!ProfileLimits.IsPhoneValid(request.Phone))
        {
            problem = AuthProblemFactory.InvalidProfileFieldProblem(
                "phone",
                "phone is required and must be a 10-digit number starting with 0.");
            return false;
        }

        if (!TryNormalize(request.Gender, ProfileLimits.GenderMaxLength, "gender", out var gender, out problem))
        {
            return false;
        }

        if (!ProfileLimits.IsGenderValid(gender))
        {
            problem = AuthProblemFactory.InvalidProfileFieldProblem(
                "gender",
                $"gender must be one of: {string.Join(", ", ProfileLimits.GenderOptions)}, or empty.");
            return false;
        }

        if (!TryNormalize(request.Introduction, ProfileLimits.IntroductionMaxLength, "introduction", out var introduction, out problem))
        {
            return false;
        }

        DateTime? dateOfBirth = null;
        if (request.DateOfBirth is { } birthDate)
        {
            if (!ProfileLimits.IsBirthDateValid(birthDate))
            {
                problem = AuthProblemFactory.InvalidProfileFieldProblem(
                    "date_of_birth",
                    "date_of_birth must be a past date.");
                return false;
            }

            dateOfBirth = birthDate.Date;
        }

        if (role == UserRole.Landlord)
        {
            if (!TryNormalize(request.BusinessName, ProfileLimits.BusinessNameMaxLength, "business_name", out var businessName, out problem)
                || !TryNormalize(request.ContactAddress, ProfileLimits.ContactAddressMaxLength, "contact_address", out var contactAddress, out problem))
            {
                return false;
            }

            command = new UpdateProfileDetailsCommand(
                ProfileLimits.NormalizePhone(request.Phone),
                null,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                null,
                string.Empty,
                string.Empty,
                string.Empty,
                false,
                false,
                introduction,
                businessName,
                contactAddress);
            return true;
        }

        if (!TryNormalize(request.University, ProfileLimits.UniversityMaxLength, "university", out var university, out problem)
            || !TryNormalize(request.Major, ProfileLimits.MajorMaxLength, "major", out var major, out problem)
            || !TryNormalize(request.AcademicYear, ProfileLimits.AcademicYearMaxLength, "academic_year", out var academicYear, out problem)
            || !TryNormalize(request.Budget, ProfileLimits.BudgetMaxLength, "budget", out var budget, out problem)
            || !TryNormalize(request.PreferredLocation, ProfileLimits.PreferredLocationMaxLength, "preferred_location", out var preferredLocation, out problem)
            || !TryNormalize(request.RoomType, ProfileLimits.RoomTypeMaxLength, "room_type", out var roomType, out problem)
            || !TryNormalize(request.RentalDuration, ProfileLimits.RentalDurationMaxLength, "rental_duration", out var rentalDuration, out problem)
            || !TryNormalize(request.Occupants, ProfileLimits.OccupantsMaxLength, "occupants", out var occupants, out problem)
            || !TryNormalize(request.GenderPreference, ProfileLimits.GenderPreferenceMaxLength, "gender_preference", out var genderPreference, out problem))
        {
            return false;
        }

        command = new UpdateProfileDetailsCommand(
            ProfileLimits.NormalizePhone(request.Phone),
            dateOfBirth,
            gender,
            university,
            major,
            academicYear,
            budget,
            preferredLocation,
            roomType,
            request.MoveInDate?.Date,
            rentalDuration,
            occupants,
            genderPreference,
            request.HasPets,
            request.IsSmoker,
            introduction,
            string.Empty,
            string.Empty);
        return true;
    }

    private static bool TryNormalize(
        string? value,
        int maxLength,
        string field,
        out string normalized,
        out ProblemDetails? problem)
    {
        normalized = value?.Trim() ?? string.Empty;
        problem = normalized.Length > maxLength
            ? AuthProblemFactory.InvalidProfileFieldProblem(
                field,
                $"{field} must contain at most {maxLength} characters.")
            : null;
        return problem is null;
    }
}
