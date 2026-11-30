namespace RoomToRentRadar.Services.Api;

/// <summary>
/// Aggregate client for callers that need several API areas. Prefer the
/// feature interfaces for the areas a caller actually uses.
/// </summary>
public interface IApiClient :
    IListingsApiClient,
    IAuthApiClient,
    ISavedSearchesApiClient,
    INotificationsApiClient
{
}
