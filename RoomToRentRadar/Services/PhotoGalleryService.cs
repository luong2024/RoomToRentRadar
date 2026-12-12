using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Models;

namespace RoomToRentRadar.Services;

public sealed class PhotoGalleryService : IPhotoGalleryService
{
    private readonly IPhotoGalleryApiService _apiService;
    private readonly MockPhotoGalleryService _mockService;
    private readonly RadarApiEndpoint _apiEndpoint;
    private readonly ILogger<PhotoGalleryService> _logger;

    public PhotoGalleryService(
        IPhotoGalleryApiService apiService,
        MockPhotoGalleryService mockService,
        RadarApiEndpoint apiEndpoint,
        ILogger<PhotoGalleryService> logger)
    {
        _apiService = apiService;
        _mockService = mockService;
        _apiEndpoint = apiEndpoint;
        _logger = logger;
    }

    public async Task<IReadOnlyList<PhotoGalleryItemModel>> GetPhotosAsync(
        string listingId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var response = await _apiService.GetGalleryAsync(listingId, cancellationToken);
            var photos = response.Photos ?? [];

            return photos
                .OrderBy(p => p.Order)
                .Select(p => PhotoGalleryItemModel.FromDto(p, _apiEndpoint.BaseAddress.AbsoluteUri))
                .ToList();
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Backend T03.1 chưa khả dụng cho phòng {ListingId}, dùng dữ liệu ảnh mẫu.", listingId);
            return await _mockService.GetPhotosAsync(listingId, cancellationToken);
        }
    }
}
