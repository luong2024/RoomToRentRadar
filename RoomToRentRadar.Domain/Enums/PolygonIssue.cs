namespace RoomToRentRadar.Domain.Enums;

/// <summary>
/// Why a drawn area is not a valid search polygon (BR-SRCH-07, UC-06 E1). The client can map each
/// value to its own localized message before calling the API.
/// </summary>
public enum PolygonIssue
{
    VertexCount = 1,
    DuplicateVertex = 2,
    SelfIntersecting = 3,
    AreaOutOfRange = 4
}
