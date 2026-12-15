using System.Net;
using System.Text;
using Moq;
using NUnit.Framework;
using RoomToRentRadar.Models.MapSearch;
using RoomToRentRadar.Models.RoomListings;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.RoomListings;
using RoomToRentRadar.Infrastructure.Api;

namespace RoomToRentRadarUnitTests;

[TestFixture]
public class CreateListingServiceTests
{
    private Mock<IApiClient> _mockApiClient = null!;
    private CreateListingService _service = null!;

    [SetUp]
    public void SetUp()
    {
        _mockApiClient = new Mock<IApiClient>();
        _service = new CreateListingService(_mockApiClient.Object);
    }

    [Test]
    public void Constructor_NullApiClient_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => new CreateListingService(null!));
    }

    [Test]
    public void CreateListingAsync_NullRequest_ThrowsArgumentNullException()
    {
        Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await _service.CreateListingAsync(null!));
    }

    [Test]
    public async Task CreateListingAsync_Success_WhenApiReturnsListingId()
    {
        var request = CreateSampleRequest();

        _mockApiClient
            .Setup(a => a.PostMultipartAsync<CreateListingApiResponse>(
                "api/v1/landlord/listings",
                It.IsAny<MultipartFormDataContent>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CreateListingApiResponse
            {
                ListingId = "real-listing-id-001",
                Status = "Success"
            });

        var result = await _service.CreateListingAsync(request);

        Assert.That(result.IsSuccess, Is.True);
        Assert.That(result.ListingId, Is.EqualTo("real-listing-id-001"));
        Assert.That(result.ErrorMessage, Is.Null);
    }

    [Test]
    public async Task CreateListingAsync_Success_WhenApiReturnsIdPropertyFallback()
    {
        var request = CreateSampleRequest();

        _mockApiClient
            .Setup(a => a.PostMultipartAsync<CreateListingApiResponse>(
                "api/v1/landlord/listings",
                It.IsAny<MultipartFormDataContent>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CreateListingApiResponse
            {
                Id = "backend-guid-7788",
                Status = "Created"
            });

        var result = await _service.CreateListingAsync(request);

        Assert.That(result.IsSuccess, Is.True);
        Assert.That(result.ListingId, Is.EqualTo("backend-guid-7788"));
    }

    [Test]
    public async Task CreateListingAsync_ReturnsFailure_WhenApiResponseIsNull()
    {
        var request = CreateSampleRequest();

        _mockApiClient
            .Setup(a => a.PostMultipartAsync<CreateListingApiResponse>(
                "api/v1/landlord/listings",
                It.IsAny<MultipartFormDataContent>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((CreateListingApiResponse?)null);

        var result = await _service.CreateListingAsync(request);

        Assert.That(result.IsSuccess, Is.False);
        Assert.That(result.ListingId, Is.Null);
        Assert.That(result.ErrorMessage, Is.EqualTo(AppResources.GetString("ListingSubmit_Unconfirmed")));
    }

    [Test]
    public async Task CreateListingAsync_ReturnsFailure_WhenApiResponseHasEmptyListingId()
    {
        var request = CreateSampleRequest();

        _mockApiClient
            .Setup(a => a.PostMultipartAsync<CreateListingApiResponse>(
                "api/v1/landlord/listings",
                It.IsAny<MultipartFormDataContent>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CreateListingApiResponse
            {
                ListingId = "   ",
                Id = null,
                Message = "Database error persisting listing"
            });

        var result = await _service.CreateListingAsync(request);

        Assert.That(result.IsSuccess, Is.False);
        Assert.That(result.ListingId, Is.Null);
        Assert.That(result.ErrorMessage, Is.EqualTo(AppResources.GetString("ListingSubmit_Unconfirmed")));
    }

    [Test]
    public async Task CreateListingAsync_ReturnsFailure_WhenHttp404NotFoundOccurs()
    {
        var request = CreateSampleRequest();

        _mockApiClient
            .Setup(a => a.PostMultipartAsync<CreateListingApiResponse>(
                "api/v1/landlord/listings",
                It.IsAny<MultipartFormDataContent>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("Not Found", null, HttpStatusCode.NotFound));

        var result = await _service.CreateListingAsync(request);

        Assert.That(result.IsSuccess, Is.False);
        Assert.That(result.ListingId, Is.Null);
        Assert.That(result.ErrorMessage, Does.Contain("404 Not Found"));
    }

    [Test]
    public async Task CreateListingAsync_ReturnsFailure_WhenGenericHttpErrorOccurs()
    {
        var request = CreateSampleRequest();

        _mockApiClient
            .Setup(a => a.PostMultipartAsync<CreateListingApiResponse>(
                "api/v1/landlord/listings",
                It.IsAny<MultipartFormDataContent>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("Internal Server Error", null, HttpStatusCode.InternalServerError));

        var result = await _service.CreateListingAsync(request);

        Assert.That(result.IsSuccess, Is.False);
        Assert.That(result.ListingId, Is.Null);
        Assert.That(result.ErrorMessage, Does.Contain("500"));
    }

    [Test]
    public async Task CreateListingAsync_ReturnsFailure_WhenGeneralExceptionOccurs()
    {
        var request = CreateSampleRequest();

        _mockApiClient
            .Setup(a => a.PostMultipartAsync<CreateListingApiResponse>(
                "api/v1/landlord/listings",
                It.IsAny<MultipartFormDataContent>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Network connection lost"));

        var result = await _service.CreateListingAsync(request);

        Assert.That(result.IsSuccess, Is.False);
        Assert.That(result.ListingId, Is.Null);
        Assert.That(result.ErrorMessage, Is.EqualTo(AppResources.GetString("ListingSubmit_Unconfirmed")));
    }

    [Test]
    public void CreateListingAsync_ThrowsOperationCanceledException_WhenCancellationTokenCancelled()
    {
        var request = CreateSampleRequest();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.ThrowsAsync<OperationCanceledException>(async () =>
            await _service.CreateListingAsync(request, cts.Token));
    }

    [Test]
    public void ListingPhotoItem_OpenReadStreamAsync_ThrowsFileNotFoundException_WhenFileDoesNotExist()
    {
        var photo = new ListingPhotoItem
        {
            FilePath = "C:/non_existent_folder/missing_photo.jpg",
            FileName = "missing_photo.jpg"
        };

        Assert.ThrowsAsync<FileNotFoundException>(async () =>
            await photo.OpenReadStreamAsync());
    }

    [Test]
    public void ListingPhotoItem_OpenReadStreamAsync_ThrowsInvalidOperationException_WhenStreamOpenerReturnsNull()
    {
        var photo = new ListingPhotoItem
        {
            FilePath = "memory.jpg",
            FileName = "memory.jpg",
            StreamOpener = () => Task.FromResult<Stream>(null!)
        };

        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await photo.OpenReadStreamAsync());
    }

    [Test]
    public async Task CreateListingAsync_ReturnsFailure_WhenPhotoStreamIsEmpty()
    {
        var emptyPhoto = new ListingPhotoItem
        {
            FilePath = "empty.jpg",
            FileName = "empty.jpg",
            ContentBytes = Array.Empty<byte>()
        };

        var request = new CreateListingRequest(
            Title: "Phòng trọ test",
            Address: "Địa chỉ test",
            MonthlyRentVnd: 1500000m,
            DepositVnd: 1000000m,
            AreaM2: 20,
            RoomType: "BoardingRoom",
            Description: null,
            Photos: new[] { emptyPhoto });

        var result = await _service.CreateListingAsync(request);

        Assert.That(result.IsSuccess, Is.False);
        Assert.That(result.ErrorMessage, Is.EqualTo(AppResources.GetString("ListingSubmit_InvalidPhoto")));
    }

    [Test]
    public async Task CreateListingAsync_ReturnsFailure_WhenPhotoFileNotFound()
    {
        var missingPhoto = new ListingPhotoItem
        {
            FilePath = "C:/non/existent/missing_file_123.jpg",
            FileName = "missing_file_123.jpg"
        };

        var request = new CreateListingRequest(
            Title: "Phòng trọ test",
            Address: "Địa chỉ test",
            MonthlyRentVnd: 1500000m,
            DepositVnd: 1000000m,
            AreaM2: 20,
            RoomType: "BoardingRoom",
            Description: null,
            Photos: new[] { missingPhoto });

        var result = await _service.CreateListingAsync(request);

        Assert.That(result.IsSuccess, Is.False);
        Assert.That(result.ErrorMessage, Is.EqualTo(AppResources.GetString("ListingSubmit_MissingPhoto")));
    }

    [Test]
    public async Task CreateListingAsync_ConstructsMultipartFormDataWithActualPhotoStreams()
    {
        var photoBytes1 = Encoding.UTF8.GetBytes("fake-jpeg-data-1");
        var photoBytes2 = Encoding.UTF8.GetBytes("fake-png-data-2");

        var photos = new List<ListingPhotoItem>
        {
            new()
            {
                FilePath = "photo1.jpg",
                FileName = "photo1.jpg",
                FileSizeBytes = photoBytes1.Length,
                ContentType = "image/jpeg",
                ContentBytes = photoBytes1
            },
            new()
            {
                FilePath = "photo2.png",
                FileName = "photo2.png",
                FileSizeBytes = photoBytes2.Length,
                ContentType = "image/png",
                ContentBytes = photoBytes2
            }
        };

        var request = new CreateListingRequest(
            Title: "Phòng trọ cao cấp gần ĐH Sư Phạm",
            Address: "Số 10 Lương Ngọc Quyến, TP. Thái Nguyên",
            MonthlyRentVnd: 2500000m,
            DepositVnd: 2000000m,
            AreaM2: 30.5,
            RoomType: "Apartment",
            Description: "Phòng mới xây khép kín, an ninh tốt.",
            Photos: photos,
            PhotoUrls: new[] { "https://cdn.example.com/existing.jpg" });

        var capturedPartNames = new List<string>();
        var capturedPhotoFileNames = new List<string>();
        var capturedPhotoContentTypes = new List<string>();
        var capturedPhotoBytes = new List<byte[]>();

        _mockApiClient
            .Setup(a => a.PostMultipartAsync<CreateListingApiResponse>(
                "api/v1/landlord/listings",
                It.IsAny<MultipartFormDataContent>(),
                It.IsAny<CancellationToken>()))
            .Callback<string, MultipartFormDataContent, CancellationToken>(async (_, content, _) =>
            {
                foreach (var part in content)
                {
                    var name = part.Headers.ContentDisposition?.Name?.Trim('"') ?? string.Empty;
                    capturedPartNames.Add(name);

                    if (name == "photos")
                    {
                        var fileName = part.Headers.ContentDisposition?.FileName?.Trim('"') ?? string.Empty;
                        capturedPhotoFileNames.Add(fileName);
                        capturedPhotoContentTypes.Add(part.Headers.ContentType?.MediaType ?? string.Empty);
                        var bytes = await part.ReadAsByteArrayAsync();
                        capturedPhotoBytes.Add(bytes);
                    }
                }
            })
            .ReturnsAsync(new CreateListingApiResponse { ListingId = "listing-uploaded-999" });

        var result = await _service.CreateListingAsync(request);

        Assert.That(result.IsSuccess, Is.True);
        Assert.That(result.ListingId, Is.EqualTo("listing-uploaded-999"));

        Assert.That(capturedPartNames, Does.Contain("title"));
        Assert.That(capturedPartNames, Does.Contain("address"));
        Assert.That(capturedPartNames, Does.Contain("monthlyRentVnd"));
        Assert.That(capturedPartNames, Does.Contain("depositVnd"));
        Assert.That(capturedPartNames, Does.Contain("areaM2"));
        Assert.That(capturedPartNames, Does.Contain("roomType"));
        Assert.That(capturedPartNames, Does.Contain("description"));
        Assert.That(capturedPartNames, Does.Contain("photoUrls"));
        Assert.That(capturedPartNames, Has.None.EqualTo("latitude").And.None.EqualTo("longitude"));

        Assert.That(capturedPhotoFileNames, Is.EquivalentTo(new[] { "photo1.jpg", "photo2.png" }));
        Assert.That(capturedPhotoContentTypes, Is.EquivalentTo(new[] { "image/jpeg", "image/png" }));
        Assert.That(capturedPhotoBytes[0], Is.EqualTo(photoBytes1));
        Assert.That(capturedPhotoBytes[1], Is.EqualTo(photoBytes2));
    }

    [TestCase(21.5855, 105.8075, "21.5855", "105.8075", TestName = "CreateListing_PostsAsymmetricCoordinatePartsWithInvariantDecimals")]
    [TestCase(1e-30, -1e-25, "1E-30", "-1E-25", TestName = "CreateListing_PostsTinyCoordinatesWithoutRounding")]
    [TestCase(90, -180, "90", "-180", TestName = "CreateListing_PostsWgs84BoundaryCoordinates")]
    [TestCase(0, 0, "0", "0", TestName = "CreateListing_PostsZeroAsARealLocation")]
    [SetCulture("vi-VN")]
    public async Task CreateListing_PostsOptionalCoordinatesAsOneInvariantPair(
        double latitude, double longitude, string expectedLatitude, string expectedLongitude)
    {
        var photoBytes = new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 };
        var request = CreateSampleRequest() with
        {
            Location = new GeoCoordinate(latitude, longitude),
            Photos =
            [
                new ListingPhotoItem
                {
                    FilePath = "room.jpg", FileName = "room.jpg", ContentType = "image/jpeg",
                    ContentBytes = photoBytes
                }
            ]
        };
        var latitudes = new List<string>();
        var longitudes = new List<string>();
        byte[]? transmittedPhoto = null;

        _mockApiClient.Setup(client => client.PostMultipartAsync<CreateListingApiResponse>(
                "api/v1/landlord/listings", It.IsAny<MultipartFormDataContent>(), It.IsAny<CancellationToken>()))
            .Returns(async (string _, MultipartFormDataContent multipart, CancellationToken token) =>
            {
                foreach (var field in multipart)
                {
                    switch (field.Headers.ContentDisposition?.Name?.Trim('"'))
                    {
                        case "latitude":
                            latitudes.Add(await field.ReadAsStringAsync(token));
                            break;
                        case "longitude":
                            longitudes.Add(await field.ReadAsStringAsync(token));
                            break;
                        case "photos":
                            transmittedPhoto = await field.ReadAsByteArrayAsync(token);
                            break;
                    }
                }

                return new CreateListingApiResponse { ListingId = "created", Latitude = latitude, Longitude = longitude };
            });

        var result = await _service.CreateListingAsync(request);

        Assert.Multiple(() =>
        {
            Assert.That(latitudes, Is.EqualTo(new[] { expectedLatitude }));
            Assert.That(longitudes, Is.EqualTo(new[] { expectedLongitude }));
            Assert.That(transmittedPhoto, Is.EqualTo(photoBytes));
            Assert.That(result.PersistedLocation, Is.EqualTo(request.Location));
        });
    }

    [Test]
    public async Task CreateListing_InvalidCoordinatesAreRejectedBeforeAnyPost()
    {
        var request = CreateSampleRequest() with { Location = new GeoCoordinate(double.NaN, 105) };

        var result = await _service.CreateListingAsync(request);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.HasLocationError, Is.True);
        });
        _mockApiClient.VerifyNoOtherCalls();
    }

    [TestCase(null, 105.0, TestName = "CreateListing_PartialSuccessPairReportsLocationWarning")]
    [TestCase(21.0, 181.0, TestName = "CreateListing_OutOfRangeSuccessPairReportsLocationWarning")]
    [TestCase(null, null, TestName = "CreateListing_MissingSuccessPairWarnsWhenLocationWasSent")]
    public async Task CreateListing_InvalidResponseCoordinatesDoNotOverrideSelection(double? latitude, double? longitude)
    {
        _mockApiClient.Setup(client => client.PostMultipartAsync<CreateListingApiResponse>(
                It.IsAny<string>(), It.IsAny<MultipartFormDataContent>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CreateListingApiResponse { ListingId = "created", Latitude = latitude, Longitude = longitude });
        var request = CreateSampleRequest() with { Location = new GeoCoordinate(21, 105) };

        var result = await _service.CreateListingAsync(request);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(result.ListingId, Is.EqualTo("created"));
            Assert.That(result.PersistedLocation, Is.Null);
            Assert.That(result.HasLocationResponseWarning, Is.True);
        });
    }

    [Test]
    public async Task CreateListing_MultipartProblemDetailsMapsCoordinateErrorWithoutExposingRawDetails()
    {
        using var http = CreateHttpClient(HttpStatusCode.BadRequest,
            """{"detail":"internal response detail","errors":{"coordinates":["internal coordinate detail"]}}""");
        var service = new CreateListingService(new ApiClient(http));

        var result = await service.CreateListingAsync(
            CreateSampleRequest() with { Location = new GeoCoordinate(21, 105) });

        Assert.Multiple(() =>
        {
            Assert.That(result.HasLocationError, Is.True);
            Assert.That(result.ErrorMessage, Is.EqualTo(AppResources.GetString("ListingSubmit_InvalidLocation")));
            Assert.That(result.ErrorMessage, Does.Not.Contain("internal"));
        });
    }

    [Test]
    public void ApiClient_JsonPostStillThrowsOrdinaryHttpExceptionForProblemDetails()
    {
        using var http = CreateHttpClient(HttpStatusCode.BadRequest, """{"errors":{"email":["invalid"]}}""");
        var apiClient = new ApiClient(http);

        var exception = Assert.ThrowsAsync<HttpRequestException>(async () =>
            await apiClient.PostAsync<object, object>("api/v1/auth/login", new { email = "fixture@example.test" }));

        Assert.That(exception!.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public void ApiClient_MultipartWithMalformedProblemKeepsBadRequestStatus()
    {
        using var http = CreateHttpClient(HttpStatusCode.BadRequest, "{");
        using var form = new MultipartFormDataContent();
        var apiClient = new ApiClient(http);

        var exception = Assert.ThrowsAsync<HttpRequestException>(async () =>
            await apiClient.PostMultipartAsync<CreateListingApiResponse>("api/v1/landlord/listings", form));

        Assert.That(exception!.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task CreateListing_HttpTimeoutReportsUnknownOutcomeWithoutRetryingPost()
    {
        _mockApiClient.Setup(client => client.PostMultipartAsync<CreateListingApiResponse>(
                It.IsAny<string>(), It.IsAny<MultipartFormDataContent>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TaskCanceledException("Transport timeout details."));

        var result = await _service.CreateListingAsync(CreateSampleRequest());

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.ErrorMessage, Is.EqualTo(AppResources.GetString("ListingSubmit_Unconfirmed")));
        });
        _mockApiClient.Verify(client => client.PostMultipartAsync<CreateListingApiResponse>(
            It.IsAny<string>(), It.IsAny<MultipartFormDataContent>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestCase("room.png", "", "image/png", TestName = "CreateListing_PngWithEmptyContentType_InfersImagePng")]
    [TestCase("room.png", null, "image/png", TestName = "CreateListing_PngWithNullContentType_InfersImagePng")]
    [TestCase("room.png", "application/octet-stream", "image/png", TestName = "CreateListing_PngWithOctetStream_InfersImagePng")]
    [TestCase("room.jpg", "image/jpg; charset=utf-8", "image/jpeg", TestName = "CreateListing_JpgAlias_NormalizesToImageJpeg")]
    public async Task CreateListingAsync_PhotoContentType_ResolvesCanonicalImageMimeType(
        string fileName,
        string? rawContentType,
        string expectedContentType)
    {
        var photoBytes = new byte[] { 0x89, 0x50, 0x4E, 0x47 };
        var request = CreateSampleRequest() with
        {
            Photos =
            [
                new ListingPhotoItem
                {
                    FilePath = fileName,
                    FileName = fileName,
                    FileSizeBytes = photoBytes.Length,
                    ContentType = rawContentType!,
                    ContentBytes = photoBytes
                }
            ]
        };

        string? capturedContentType = null;
        _mockApiClient
            .Setup(client => client.PostMultipartAsync<CreateListingApiResponse>(
                "api/v1/landlord/listings",
                It.IsAny<MultipartFormDataContent>(),
                It.IsAny<CancellationToken>()))
            .Returns(async (string _, MultipartFormDataContent multipart, CancellationToken _) =>
            {
                var photoPart = multipart.Single(p => p.Headers.ContentDisposition?.Name?.Trim('"') == "photos");
                capturedContentType = photoPart.Headers.ContentType?.MediaType;
                await Task.CompletedTask;
                return new CreateListingApiResponse { ListingId = "listing-mime-1" };
            });

        var result = await _service.CreateListingAsync(request);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(capturedContentType, Is.EqualTo(expectedContentType));
        });
    }

    [Test]
    public void ApiClient_DefaultTimeouts_GiveMultipartUploadsMoreTimeThanJsonRequests()
    {
        Assert.That(ApiClient.DefaultRequestTimeout, Is.EqualTo(TimeSpan.FromSeconds(15)));
        Assert.That(ApiClient.DefaultMultipartTimeout, Is.GreaterThan(ApiClient.DefaultRequestTimeout));
    }

    [TestCase("GET")]
    [TestCase("POST")]
    [TestCase("PUT")]
    [TestCase("DELETE")]
    public async Task ApiClient_StandardRequests_ApplyStandardRequestTimeout(string method)
    {
        var handler = new DelayedResponseHandler(TimeSpan.FromSeconds(5));
        using var http = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://listing.example.test/"),
            Timeout = TimeSpan.FromSeconds(10)
        };
        var apiClient = new ApiClient(
            http,
            requestTimeout: TimeSpan.FromMilliseconds(60),
            multipartTimeout: TimeSpan.FromSeconds(5));

        var ex = Assert.CatchAsync<OperationCanceledException>(async () =>
        {
            switch (method)
            {
                case "GET":
                    await apiClient.GetAsync<CreateListingApiResponse>("api/v1/rooms");
                    break;
                case "POST":
                    await apiClient.PostAsync<object, CreateListingApiResponse>("api/v1/rooms", new { name = "test" });
                    break;
                case "PUT":
                    await apiClient.PutAsync<object, CreateListingApiResponse>("api/v1/rooms/1", new { name = "test" });
                    break;
                case "DELETE":
                    await apiClient.DeleteAsync("api/v1/rooms/1");
                    break;
            }
        });

        Assert.Multiple(() =>
        {
            Assert.That(ex, Is.Not.Null);
            Assert.That(handler.CallCount, Is.EqualTo(1));
            Assert.That(handler.ObservedCancellation, Is.True);
        });
    }

    [Test]
    public async Task ApiClient_PostMultipartAsync_UsesMultipartTimeoutAndDoesNotCancelAtStandardTimeout()
    {
        var handler = new DelayedResponseHandler(
            TimeSpan.FromMilliseconds(160),
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"listingId":"multipart-ok"}""", Encoding.UTF8, "application/json")
            });
        using var http = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://listing.example.test/"),
            Timeout = TimeSpan.FromSeconds(10)
        };
        var apiClient = new ApiClient(
            http,
            requestTimeout: TimeSpan.FromMilliseconds(40),
            multipartTimeout: TimeSpan.FromSeconds(2));
        using var form = new MultipartFormDataContent();

        var result = await apiClient.PostMultipartAsync<CreateListingApiResponse>("api/v1/landlord/listings", form);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.Not.Null);
            Assert.That(result!.ListingId, Is.EqualTo("multipart-ok"));
            Assert.That(handler.CallCount, Is.EqualTo(1));
            Assert.That(handler.ObservedCancellation, Is.False);
        });
    }

    [Test]
    public void ApiClient_PostMultipartAsync_CancelsWhenMultipartTimeoutElapses()
    {
        var handler = new DelayedResponseHandler(TimeSpan.FromSeconds(5));
        using var http = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://listing.example.test/"),
            Timeout = TimeSpan.FromSeconds(10)
        };
        var apiClient = new ApiClient(
            http,
            requestTimeout: TimeSpan.FromMilliseconds(25),
            multipartTimeout: TimeSpan.FromMilliseconds(80));
        using var form = new MultipartFormDataContent();

        Assert.CatchAsync<OperationCanceledException>(async () =>
            await apiClient.PostMultipartAsync<CreateListingApiResponse>("api/v1/landlord/listings", form));

        Assert.Multiple(() =>
        {
            Assert.That(handler.CallCount, Is.EqualTo(1));
            Assert.That(handler.ObservedCancellation, Is.True);
        });
    }

    [TestCase("GET")]
    [TestCase("POST")]
    [TestCase("PUT")]
    [TestCase("DELETE")]
    [TestCase("MULTIPART")]
    public async Task ApiClient_CallerCancellation_PropagatesToHttpHandler(string method)
    {
        var handler = new DelayedResponseHandler(TimeSpan.FromSeconds(10));
        using var http = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://listing.example.test/"),
            Timeout = TimeSpan.FromSeconds(10)
        };
        var apiClient = new ApiClient(
            http,
            requestTimeout: TimeSpan.FromSeconds(5),
            multipartTimeout: TimeSpan.FromSeconds(5));
        using var callerCts = new CancellationTokenSource();
        using var form = new MultipartFormDataContent();

        var callTask = method switch
        {
            "GET" => apiClient.GetAsync<CreateListingApiResponse>("api/v1/rooms", callerCts.Token),
            "POST" => apiClient.PostAsync<object, CreateListingApiResponse>("api/v1/rooms", new { name = "test" }, callerCts.Token),
            "PUT" => apiClient.PutAsync<object, CreateListingApiResponse>("api/v1/rooms/1", new { name = "test" }, callerCts.Token),
            "DELETE" => DeleteAsResponseAsync(apiClient, callerCts.Token),
            _ => apiClient.PostMultipartAsync<CreateListingApiResponse>("api/v1/landlord/listings", form, callerCts.Token)
        };

        await handler.RequestStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        callerCts.Cancel();

        Assert.CatchAsync<OperationCanceledException>(async () => await callTask);
        Assert.That(handler.ObservedToken.IsCancellationRequested, Is.True);
    }

    [TestCase("GET")]
    [TestCase("MULTIPART")]
    public void ApiClient_HttpClientTimeoutShorterThanConfiguredTimeout_EnforcesHttpClientTimeout(string method)
    {
        var handler = new DelayedResponseHandler(TimeSpan.FromSeconds(5));
        using var http = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://listing.example.test/"),
            Timeout = TimeSpan.FromMilliseconds(60)
        };
        var apiClient = new ApiClient(
            http,
            requestTimeout: TimeSpan.FromSeconds(5),
            multipartTimeout: TimeSpan.FromSeconds(5));
        using var form = new MultipartFormDataContent();

        Assert.CatchAsync<OperationCanceledException>(async () =>
        {
            if (method == "GET")
            {
                await apiClient.GetAsync<CreateListingApiResponse>("api/v1/rooms");
            }
            else
            {
                await apiClient.PostMultipartAsync<CreateListingApiResponse>("api/v1/landlord/listings", form);
            }
        });

        Assert.Multiple(() =>
        {
            Assert.That(handler.CallCount, Is.EqualTo(1));
            Assert.That(handler.ObservedCancellation, Is.True);
        });
    }

    [Test]
    public async Task CreateListingService_RealApiClientTimeout_ReportsUnconfirmedWithoutRetrying()
    {
        var handler = new DelayedResponseHandler(TimeSpan.FromSeconds(5));
        using var http = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://listing.example.test/"),
            Timeout = TimeSpan.FromSeconds(10)
        };
        var apiClient = new ApiClient(
            http,
            requestTimeout: TimeSpan.FromMilliseconds(40),
            multipartTimeout: TimeSpan.FromMilliseconds(60));
        var service = new CreateListingService(apiClient);

        var result = await service.CreateListingAsync(CreateSampleRequest());

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.ErrorMessage, Is.EqualTo(AppResources.GetString("ListingSubmit_Unconfirmed")));
            Assert.That(handler.CallCount, Is.EqualTo(1));
            Assert.That(handler.ObservedCancellation, Is.True);
        });
    }

    [Test]
    public async Task CreateListingAsync_WithIdempotencyKey_SendsIdempotencyKeyHeaderToBackend()
    {
        string? seenIdempotencyKey = null;
        var handler = new CapturingResponseHandler(req =>
        {
            if (req.Headers.TryGetValues("Idempotency-Key", out var values))
            {
                seenIdempotencyKey = values.FirstOrDefault();
            }

            return new HttpResponseMessage(HttpStatusCode.Created)
            {
                Content = new StringContent("""{"listingId":"listing-idem-1","isPublished":false}""", Encoding.UTF8, "application/json")
            };
        });
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://listing.example.test/") };
        var service = new CreateListingService(new ApiClient(http));

        var result = await service.CreateListingAsync(
            CreateSampleRequest() with { IdempotencyKey = "draft-key-001", PublishImmediately = false });

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(result.ListingId, Is.EqualTo("listing-idem-1"));
            Assert.That(seenIdempotencyKey, Is.EqualTo("draft-key-001"));
        });
    }

    private sealed class CapturingResponseHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }

    private static async Task<CreateListingApiResponse?> DeleteAsResponseAsync(ApiClient client, CancellationToken token)
    {
        await client.DeleteAsync("api/v1/rooms/1", token);
        return null;
    }

    private sealed class DelayedResponseHandler(TimeSpan delay, HttpResponseMessage? responseToReturn = null) : HttpMessageHandler
    {
        public int CallCount { get; private set; }
        public bool ObservedCancellation { get; private set; }
        public CancellationToken ObservedToken { get; private set; }
        public TaskCompletionSource RequestStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            ObservedToken = cancellationToken;
            RequestStarted.TrySetResult();

            try
            {
                await Task.Delay(delay, cancellationToken);
                return responseToReturn ?? new HttpResponseMessage(HttpStatusCode.OK);
            }
            catch (OperationCanceledException)
            {
                ObservedCancellation = true;
                throw;
            }
        }
    }

    private static HttpClient CreateHttpClient(HttpStatusCode status, string payload) =>
        new(new ResponseHandler(status, payload)) { BaseAddress = new Uri("https://listing.example.test/") };

    private sealed class ResponseHandler(HttpStatusCode status, string payload) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/problem+json")
            });
    }

    private static CreateListingRequest CreateSampleRequest()
    {
        return new CreateListingRequest(
            Title: "Phòng trọ sinh viên gần cổng trường",
            Address: "Đường Z115, Thái Nguyên",
            MonthlyRentVnd: 1500000m,
            DepositVnd: 1000000m,
            AreaM2: 20,
            RoomType: "BoardingRoom",
            Description: "Đầy đủ tiện nghi",
            Photos: Array.Empty<ListingPhotoItem>());
    }
}
