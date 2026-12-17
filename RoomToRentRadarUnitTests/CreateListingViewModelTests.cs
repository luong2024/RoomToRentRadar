using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using RoomToRentRadar.Models.Contracts;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Services;
using RoomToRentRadar.Shared.Dtos;
using RoomToRentRadar.Utilities;

namespace RoomToRentRadarUnitTests;

[TestFixture]
public class CreateListingViewModelTests
{
    [Test]
    public void PhotoCounter_TracksAddingAndRemovingPanorama()
    {
        var vm = new CreateListingViewModel(new MockLandlordListingService());
        Assert.That(vm.PhotoCounterText, Is.EqualTo("0 / 3+ ảnh"));
        vm.TryAddPhoto("panorama.jpg", "image/jpeg", 1024, "/tmp/panorama.jpg", is360: true);
        Assert.That(vm.PhotoCounterText, Is.EqualTo("1 / 3+ ảnh"));
        Assert.That(vm.Photos[0].Is360, Is.True);
        vm.RemovePhotoCommand.Execute(vm.Photos[0]);
        Assert.That(vm.PhotoCounterText, Is.EqualTo("0 / 3+ ảnh"));
    }

    private sealed class RecordingLandlordListingService(bool isFromLiveApi = false) : ILandlordListingService
    {
        public CreateListingRequestContract? LastRequest { get; private set; }
        public int CallCount { get; private set; }

        public Task<CreateListingSubmitResult> SubmitListingAsync(
            CreateListingRequestContract request,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            LastRequest = request;

            var response = new CreateListingResponseContract
            {
                ListingId = "room-pending-2026-test",
                Status = "PendingReview",
                IsVerified = false,
                ModerationStatus = "PendingReview",
                SubmittedAt = DateTimeOffset.UtcNow,
                Message = "Tin đăng đã lưu trạng thái PendingReview."
            };

            return Task.FromResult(new CreateListingSubmitResult(response, isFromLiveApi));
        }
    }

    private static CreateListingViewModel CreateValidViewModel(ILandlordListingService? service = null)
    {
        var vm = new CreateListingViewModel(service ?? new MockLandlordListingService());
        vm.Title = "Phòng khép kín ban công thoáng cách ICTU 350m";
        vm.Description = "Phòng mới xây sạch đẹp, có điều hòa, nóng lạnh, khóa vân tay 24/7 và chỗ để xe riêng.";
        vm.RentText = "1800000";
        vm.DepositText = "1800000";
        vm.AreaText = "22.5";
        vm.Address = "Ngõ 23 Đường Z115, Quyết Thắng, Thái Nguyên";
        vm.LandlordName = "Cô Lan";
        vm.LandlordPhone = "0987654321";
        vm.AddSamplePhotosCommand.Execute(null);
        return vm;
    }

    [Test]
    public void ValidateForm_EmptyRequiredFields_ReturnsFalseAndSetsFieldErrors()
    {
        var vm = new CreateListingViewModel(new MockLandlordListingService());

        var isValid = vm.ValidateForm();

        Assert.Multiple(() =>
        {
            Assert.That(isValid, Is.False);
            Assert.That(vm.HasTitleError, Is.True);
            Assert.That(vm.HasDescriptionError, Is.True);
            Assert.That(vm.HasRentError, Is.True);
            Assert.That(vm.HasAreaError, Is.True);
            Assert.That(vm.HasAddressError, Is.True);
            Assert.That(vm.HasLandlordNameError, Is.True);
            Assert.That(vm.HasLandlordPhoneError, Is.True);
            Assert.That(vm.HasPhotosError, Is.True);
            Assert.That(vm.HasFormErrorSummary, Is.True);
        });
    }

    [Test]
    public void TryAddPhoto_NonJpgOrPngFormat_RejectsFileAndSetsError()
    {
        var vm = new CreateListingViewModel(new MockLandlordListingService());

        var (success, error) = vm.TryAddPhoto("phong_tro.gif", "image/gif", 500_000, "/tmp/phong_tro.gif");

        Assert.Multiple(() =>
        {
            Assert.That(success, Is.False);
            Assert.That(error, Does.Contain("JPG hoặc PNG"));
            Assert.That(vm.Photos, Is.Empty);
            Assert.That(vm.HasPhotosError, Is.True);
        });
    }

    [Test]
    public void TryAddPhoto_ExceedsTenMegabytes_RejectsFileAndSetsError()
    {
        var vm = new CreateListingViewModel(new MockLandlordListingService());
        long elevenMb = 11L * 1024L * 1024L;

        var (success, error) = vm.TryAddPhoto("anh_lon.jpg", "image/jpeg", elevenMb, "/tmp/anh_lon.jpg");

        Assert.Multiple(() =>
        {
            Assert.That(success, Is.False);
            Assert.That(error, Does.Contain("10 MB"));
            Assert.That(vm.Photos, Is.Empty);
            Assert.That(vm.HasPhotosError, Is.True);
        });
    }

    [Test]
    public void TryAddPhoto_ValidJpgAndPngWithinLimit_AddsAndRenumbersPhotos()
    {
        var vm = new CreateListingViewModel(new MockLandlordListingService());

        var r1 = vm.TryAddPhoto("anh1.jpg", "image/jpeg", 1_200_000, "/tmp/anh1.jpg");
        var r2 = vm.TryAddPhoto("anh2.png", "image/png", 2_400_000, "/tmp/anh2.png", is360: true);
        var r3 = vm.TryAddPhoto("anh3.jpeg", "image/jpeg", 900_000, "/tmp/anh3.jpeg");

        Assert.Multiple(() =>
        {
            Assert.That(r1.Success, Is.True);
            Assert.That(r2.Success, Is.True);
            Assert.That(r3.Success, Is.True);
            Assert.That(vm.Photos, Has.Count.EqualTo(3));
            Assert.That(vm.Photos[0].Order, Is.EqualTo(1));
            Assert.That(vm.Photos[1].Order, Is.EqualTo(2));
            Assert.That(vm.Photos[1].Is360, Is.True);
            Assert.That(vm.Photos[2].Order, Is.EqualTo(3));
            Assert.That(vm.PhotoCountSummaryText, Does.Contain("đạt tối thiểu 3 ảnh"));
        });
    }

    [Test]
    public async Task SubmitListingCommand_FewerThanThreePhotos_DoesNotSubmit()
    {
        var recorder = new RecordingLandlordListingService();
        var vm = CreateValidViewModel(recorder);
        vm.RemovePhotoCommand.Execute(vm.Photos[0]); // còn 2 ảnh

        await vm.SubmitListingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(recorder.CallCount, Is.EqualTo(0));
            Assert.That(vm.HasPhotosError, Is.True);
            Assert.That(vm.PhotosError, Does.Contain("tối thiểu 3 ảnh"));
            Assert.That(vm.IsSubmittedPendingReview, Is.False);
        });
    }

    [Test]
    public async Task SubmitListingCommand_InvalidLandlordPhone_DoesNotSubmit()
    {
        var recorder = new RecordingLandlordListingService();
        var vm = CreateValidViewModel(recorder);
        vm.LandlordPhone = "12345";

        await vm.SubmitListingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(recorder.CallCount, Is.EqualTo(0));
            Assert.That(vm.HasLandlordPhoneError, Is.True);
            Assert.That(vm.IsSubmittedPendingReview, Is.False);
        });
    }

    [Test]
    public void ToggleAmenityAndPhoto360AndRoomType_UpdateSelectionStates()
    {
        var vm = CreateValidViewModel();
        var airConditioner = vm.Amenities[3];
        var studioOption = vm.RoomTypeOptions[1];
        var firstPhoto = vm.Photos[0];

        vm.ToggleAmenityCommand.Execute(airConditioner);
        vm.SelectRoomTypeCommand.Execute(studioOption);
        vm.TogglePhoto360Command.Execute(firstPhoto);

        Assert.Multiple(() =>
        {
            Assert.That(airConditioner.IsSelected, Is.True);
            Assert.That(vm.SelectedRoomType, Is.EqualTo("Studio"));
            Assert.That(studioOption.IsSelected, Is.True);
            Assert.That(firstPhoto.Is360, Is.True);
        });
    }

    [Test]
    public async Task SubmitListingCommand_ValidForm_SubmitsAsPendingReviewUnverified()
    {
        var recorder = new RecordingLandlordListingService(isFromLiveApi: true);
        var vm = CreateValidViewModel(recorder);

        await vm.SubmitListingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(recorder.CallCount, Is.EqualTo(1));
            Assert.That(recorder.LastRequest, Is.Not.Null);
            Assert.That(recorder.LastRequest!.Photos, Has.Count.EqualTo(3));
            Assert.That(recorder.LastRequest.Rent, Is.EqualTo(1_800_000m));
            Assert.That(recorder.LastRequest.Area, Is.EqualTo(22.5));
            Assert.That(vm.IsSubmittedPendingReview, Is.True);
            Assert.That(vm.SubmittedStatus, Is.EqualTo("PendingReview"));
            Assert.That(vm.SubmittedIsVerified, Is.False);
            Assert.That(vm.SubmittedListingId, Is.EqualTo("room-pending-2026-test"));
            Assert.That(vm.IsFromLiveApi, Is.True);
            Assert.That(vm.HasFormErrorSummary, Is.False);
        });
    }

    [Test]
    public async Task SubmitListingCommand_DefaultMockService_AutoApprovesAndPublishesOffline()
    {
        var vm = CreateValidViewModel(new MockLandlordListingService());

        await vm.SubmitListingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsSubmittedPendingReview, Is.True);
            Assert.That(vm.IsModerationBlocked, Is.False);
            Assert.That(vm.SubmittedStatus, Is.EqualTo("Published"));
            Assert.That(vm.SubmittedIsVerified, Is.True);
            Assert.That(vm.SubmittedListingId, Does.StartWith("room-pub-"));
            Assert.That(vm.IsFromLiveApi, Is.False);
        });
    }

    [Test]
    public async Task ResetFormCommand_AfterSubmission_ClearsInputsPhotosAndPendingBadge()
    {
        var vm = CreateValidViewModel(new MockLandlordListingService());
        await vm.SubmitListingCommand.ExecuteAsync(null);

        vm.ResetFormCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsSubmittedPendingReview, Is.False);
            Assert.That(vm.SubmittedListingId, Is.Empty);
            Assert.That(vm.Title, Is.Empty);
            Assert.That(vm.RentText, Is.Empty);
            Assert.That(vm.Photos, Is.Empty);
            Assert.That(vm.HasFormErrorSummary, Is.False);
        });
    }

    [Test]
    public void CreateListingViewModel_NullService_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => new CreateListingViewModel(null!));
    }

    [Test]
    public async Task BuildMultipartContentAsync_ValidRequest_IncludesBackendDtoFieldsAndPngPhotos()
    {
        var request = new CreateListingRequestContract
        {
            CampusId = "ictu-main",
            Title = "Phòng khép kín ban công thoáng cách ICTU 350m",
            Description = "Phòng mới xây sạch đẹp, có điều hòa, nóng lạnh, khóa vân tay 24/7.",
            Rent = 1_800_000m,
            Deposit = 1_800_000m,
            Area = 22.5,
            RoomType = "Studio",
            Address = "Ngõ 23 Đường Z115, Quyết Thắng, Thái Nguyên",
            Latitude = 21.5850,
            Longitude = 105.8066,
            LandlordName = "Cô Lan",
            LandlordPhone = "0987654321",
            Amenities = ["Wifi", "PrivateWC"],
            HouseRules = new CreateListingHouseRulesPayload
            {
                QuietHours = "23:00 - 05:30",
                GuestPolicy = "Báo trước chủ trọ",
                CookingRules = "Bếp từ",
                ParkingRules = "Tầng 1"
            },
            Photos =
            [
                new CreateListingPhotoPayload { FileName = "p1.jpg", ContentType = "image/jpeg", Is360 = false, Order = 1 },
                new CreateListingPhotoPayload { FileName = "p2.png", ContentType = "image/png", Is360 = false, Order = 2 },
                new CreateListingPhotoPayload { FileName = "p3_360.jpg", ContentType = "image/jpeg", Is360 = true, Order = 3 }
            ]
        };

        using var multipart = await CreateListingMultipartBuilder.BuildAsync(request);
        var parts = multipart.ToList();
        var fieldMap = new Dictionary<string, List<string>>();
        var photoParts = new List<(string? FileName, byte[] Bytes)>();

        foreach (var part in parts)
        {
            var name = part.Headers.ContentDisposition?.Name?.Trim('"') ?? string.Empty;
            var fileName = part.Headers.ContentDisposition?.FileName?.Trim('"');
            if (!string.IsNullOrEmpty(fileName))
            {
                photoParts.Add((fileName, await part.ReadAsByteArrayAsync()));
            }
            else
            {
                if (!fieldMap.TryGetValue(name, out var values))
                {
                    values = [];
                    fieldMap[name] = values;
                }
                values.Add(await part.ReadAsStringAsync());
            }
        }

        Assert.Multiple(() =>
        {
            Assert.That(fieldMap["contactName"].Single(), Is.EqualTo("Cô Lan"));
            Assert.That(fieldMap["contactPhone"].Single(), Is.EqualTo("0987654321"));
            Assert.That(fieldMap["latitude"].Single(), Is.EqualTo("21.585"));
            Assert.That(fieldMap["longitude"].Single(), Is.EqualTo("105.8066"));
            Assert.That(fieldMap["quietHours"].Single(), Is.EqualTo("23:00 - 05:30"));
            Assert.That(fieldMap["is360"], Is.EqualTo(new[] { "false", "false", "true" }));
            Assert.That(photoParts, Has.Count.EqualTo(3));
            Assert.That(photoParts.All(p => p.Bytes.Length > 8 && p.Bytes[0] == 0x89 && p.Bytes[1] == 0x50 && p.Bytes[2] == 0x4E && p.Bytes[3] == 0x47), Is.True);
        });
    }

    [Test]
    public void CreateListingResponseContract_DeserializesBackendLandlordListingDtoJson()
    {
        const string backendJson = """
        {
          "id": "room-12345",
          "status": "PendingReview",
          "statusLabel": "Đang chờ duyệt (Pending Review)",
          "moderationStatus": "PendingReview",
          "isVerified": false,
          "createdAt": "2026-11-30T02:00:00Z"
        }
        """;

        var contract = JsonSerializer.Deserialize<CreateListingResponseContract>(backendJson);

        Assert.Multiple(() =>
        {
            Assert.That(contract, Is.Not.Null);
            Assert.That(contract!.ListingId, Is.EqualTo("room-12345"));
            Assert.That(contract.Id, Is.EqualTo("room-12345"));
            Assert.That(contract.Status, Is.EqualTo("PendingReview"));
            Assert.That(contract.IsVerified, Is.False);
            Assert.That(contract.Message, Is.EqualTo("Đang chờ duyệt (Pending Review)"));
        });
    }

    [Test]
    public void RoomPhotoFallbackProvider_RelativeMediaUrl_PrependsBackendBaseUrl()
    {
        var resolved = RoomPhotoFallbackProvider.ResolveRoomPhotoUrl("room-2026-001", "/media/listings/room-2026-001/photo.jpg");

        Assert.That(resolved, Is.EqualTo("http://localhost:5000/media/listings/room-2026-001/photo.jpg"));
    }

    [Test]
    public void CreateListingValidator_LimitsMatchBackendListingCreationRules()
    {
        Assert.Multiple(() =>
        {
            Assert.That(CreateListingValidator.MaxPhotos, Is.EqualTo(ListingCreationRules.MaxPhotosPerRequest));
            Assert.That(CreateListingValidator.MaxTitleLength, Is.EqualTo(ListingCreationRules.TitleMaxLength));
            Assert.That(CreateListingValidator.MaxDescriptionLength, Is.EqualTo(ListingCreationRules.DescriptionMaxLength));
        });
    }

    [Test]
    public async Task BuildMultipartContentAsync_ClosedRoomType_NormalizesToKhepKin()
    {
        var request = new CreateListingRequestContract
        {
            Title = "Phòng khép kín ban công thoáng cách ICTU 350m",
            Description = "Phòng mới xây sạch đẹp, có điều hòa, nóng lạnh, khóa vân tay 24/7.",
            Rent = 1_650_000m,
            Deposit = 1_650_000m,
            Area = 21,
            RoomType = "Phòng khép kín",
            Address = "Ngõ 23 Đường Z115, Quyết Thắng, Thái Nguyên",
            LandlordName = "Cô Lan",
            LandlordPhone = "0987654321",
            Photos =
            [
                new CreateListingPhotoPayload { FileName = "p1.jpg", ContentType = "image/jpeg", Order = 1 },
                new CreateListingPhotoPayload { FileName = "p2.jpg", ContentType = "image/jpeg", Order = 2 },
                new CreateListingPhotoPayload { FileName = "p3.jpg", ContentType = "image/jpeg", Order = 3 }
            ]
        };

        using var multipart = await CreateListingMultipartBuilder.BuildAsync(request);
        var roomTypePart = multipart.First(p => p.Headers.ContentDisposition?.Name?.Trim('"') == "roomType");
        var roomTypeValue = await roomTypePart.ReadAsStringAsync();

        Assert.That(roomTypeValue, Is.EqualTo("Khép kín"));
    }

    [Test]
    public void RoomDetailMapper_BuildRoomPhotos_UsesRelativeBackendMediaUrlsWhenPresent()
    {
        var photos = new List<PhotoContract>
        {
            new() { Url = "/media/listings/r1/1.jpg", Order = 1 },
            new() { Url = "/media/listings/r1/2.jpg", Order = 2 }
        };

        var (heroUrl, gallery) = RoomDetailMapper.BuildRoomPhotos("r1", photos);

        Assert.Multiple(() =>
        {
            Assert.That(heroUrl, Is.EqualTo("http://localhost:5000/media/listings/r1/1.jpg"));
            Assert.That(gallery[0].ImageUrl, Is.EqualTo("http://localhost:5000/media/listings/r1/1.jpg"));
            Assert.That(gallery[1].ImageUrl, Is.EqualTo("http://localhost:5000/media/listings/r1/2.jpg"));
        });
    }
}
