using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Shared.Profile;

namespace RoomToRentRadar.SqliteDataAccess.Configurations;

public sealed class UserProfileConfiguration : IEntityTypeConfiguration<UserProfile>
{
    public void Configure(EntityTypeBuilder<UserProfile> builder)
    {
        builder.ToTable("user_profiles", table =>
        {
            table.HasCheckConstraint(
                "ck_user_profiles_gender",
                "gender IN ('', "
                + string.Join(", ", ProfileLimits.GenderOptions.Select(value => $"'{value}'"))
                + ")");
        });

        builder.HasKey(x => x.UserId);
        builder.Property(x => x.UserId).HasColumnName("user_id").ValueGeneratedNever();
        builder.Property(x => x.Phone).HasColumnName("phone").HasMaxLength(ProfileLimits.PhoneMaxLength).IsRequired();
        builder.Property(x => x.DateOfBirth).HasColumnName("date_of_birth");
        builder.Property(x => x.Gender).HasColumnName("gender").HasMaxLength(ProfileLimits.GenderMaxLength).IsRequired();
        builder.Property(x => x.University)
            .HasColumnName("university")
            .HasMaxLength(ProfileLimits.UniversityMaxLength)
            .IsRequired();
        builder.Property(x => x.Major).HasColumnName("major").HasMaxLength(ProfileLimits.MajorMaxLength).IsRequired();
        builder.Property(x => x.AcademicYear)
            .HasColumnName("academic_year")
            .HasMaxLength(ProfileLimits.AcademicYearMaxLength)
            .IsRequired();
        builder.Property(x => x.Budget).HasColumnName("budget").HasMaxLength(ProfileLimits.BudgetMaxLength).IsRequired();
        builder.Property(x => x.PreferredLocation)
            .HasColumnName("preferred_location")
            .HasMaxLength(ProfileLimits.PreferredLocationMaxLength)
            .IsRequired();
        builder.Property(x => x.RoomType).HasColumnName("room_type").HasMaxLength(ProfileLimits.RoomTypeMaxLength).IsRequired();
        builder.Property(x => x.MoveInDate).HasColumnName("move_in_date");
        builder.Property(x => x.RentalDuration)
            .HasColumnName("rental_duration")
            .HasMaxLength(ProfileLimits.RentalDurationMaxLength)
            .IsRequired();
        builder.Property(x => x.Occupants).HasColumnName("occupants").HasMaxLength(ProfileLimits.OccupantsMaxLength).IsRequired();
        builder.Property(x => x.GenderPreference)
            .HasColumnName("gender_preference")
            .HasMaxLength(ProfileLimits.GenderPreferenceMaxLength)
            .IsRequired();
        builder.Property(x => x.HasPets).HasColumnName("has_pets");
        builder.Property(x => x.IsSmoker).HasColumnName("is_smoker");
        builder.Property(x => x.Introduction)
            .HasColumnName("introduction")
            .HasMaxLength(ProfileLimits.IntroductionMaxLength)
            .IsRequired();
        builder.Property(x => x.BusinessName)
            .HasColumnName("business_name")
            .HasMaxLength(ProfileLimits.BusinessNameMaxLength)
            .IsRequired();
        builder.Property(x => x.ContactAddress)
            .HasColumnName("contact_address")
            .HasMaxLength(ProfileLimits.ContactAddressMaxLength)
            .IsRequired();
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
