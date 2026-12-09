using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Services;

namespace RoomToRentRadar.Api.Models;

public sealed class PublishListingForm
{
    public const int MinPhotos = 3;
    public const int MaxPhotos = PhotoGalleryLimits.MaxPhotosPerRoom;

    [Required, StringLength(200, MinimumLength = 5)]
    public string Title { get; init; } = string.Empty;

    [Required, StringLength(300)]
    public string Address { get; init; } = string.Empty;

    [StringLength(100)]
    public string? Ward { get; init; }

    [Range(100_000, 100_000_000), ModelBinder(BinderType = typeof(InvariantFormNumberBinder))]
    public decimal MonthlyRent { get; init; }

    [Required, Range(0, 100_000_000), ModelBinder(BinderType = typeof(InvariantFormNumberBinder))]
    public decimal? Deposit { get; init; }

    [Range(5, 500), ModelBinder(BinderType = typeof(InvariantFormNumberBinder))]
    public double Area { get; init; }

    [Required, StringLength(100)]
    public string RoomType { get; init; } = string.Empty;

    [StringLength(2000)]
    public string? Description { get; init; }

    [StringLength(400)]
    public string? Amenities { get; init; }

    [StringLength(120)]
    public string? Electricity { get; init; }

    [StringLength(120)]
    public string? Water { get; init; }

    [Required, Range(-90, 90), ModelBinder(BinderType = typeof(InvariantFormNumberBinder))]
    public double? Latitude { get; init; }

    [Required, Range(-180, 180), ModelBinder(BinderType = typeof(InvariantFormNumberBinder))]
    public double? Longitude { get; init; }

    public Guid RequestId { get; init; }
    [StringLength(100)]
    public string? Version { get; init; }
    public List<string> Labels { get; init; } = [];
    public List<IFormFile> Photos { get; init; } = [];
}

public sealed record PublishRoomResponse(int Id, string Status);
public sealed record ChangeMapListingStatusRequest(
    [Required] string Status, [Required, StringLength(100)] string Version, [StringLength(1000)] string? Note);

public sealed record ManagedRoomResponse(
    int Id, string Title, string Address, string Ward, decimal MonthlyRent, decimal Deposit, double Area,
    string RoomType, string Description, string Amenities, double Latitude, double Longitude,
    string Electricity, string Water, string Status, string Version, string ModerationNote,
    string LandlordName, IReadOnlyList<string> Photos);
