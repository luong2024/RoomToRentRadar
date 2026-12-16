using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadar.Application.Assistant;

public sealed class AiToolRegistry : IAiToolRegistry
{
    private static readonly IReadOnlySet<AssistantEffectiveRole> GuestAndStudent =
        new HashSet<AssistantEffectiveRole> { AssistantEffectiveRole.Guest, AssistantEffectiveRole.Student };

    private static readonly IReadOnlySet<AssistantEffectiveRole> LandlordOnly =
        new HashSet<AssistantEffectiveRole> { AssistantEffectiveRole.Landlord };

    private static readonly IReadOnlySet<AssistantEffectiveRole> AdminOnly =
        new HashSet<AssistantEffectiveRole> { AssistantEffectiveRole.Admin };

    private static readonly string[] RoomTypeEnum =
        ["BoardingRoom", "MiniApartment", "WholeHouse", "Dormitory"];

    private static readonly string[] SortEnum =
        ["distance", "price_asc", "price_desc", "newest"];

    private static readonly string[] TargetListingStatusEnum =
        ["Available", "Rented", "Unpublished"];

    private static readonly string[] StudentScreenEnum =
        ["map", "room_detail", "compare", "saved"];

    private static readonly string[] AdminScreenEnum =
        ["moderation_users", "moderation_reports", "admin_report", "admin_user"];

    private readonly IReadOnlyList<AiToolDescriptor> _tools;
    private readonly IReadOnlyDictionary<string, AiToolDescriptor> _byName;

    public AiToolRegistry()
    {
        _tools = BuildCatalog();
        _byName = _tools.ToDictionary(t => t.Name, StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyList<AiToolDescriptor> AllTools => _tools;

    public IReadOnlyList<AiToolDefinition> GetAllowedToolDefinitions(AiExecutionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return _tools
            .Where(t => IsAllowed(t, context))
            .Select(t => t.Definition)
            .ToArray();
    }

    public AiToolDescriptor EnsureToolAllowed(AiExecutionContext context, string toolName)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (string.IsNullOrWhiteSpace(toolName) ||
            !_byName.TryGetValue(toolName.Trim(), out var descriptor) ||
            !IsAllowed(descriptor, context))
        {
            throw new AiToolForbiddenException(
                $"Role '{context.EffectiveRole}' is not permitted to invoke tool '{toolName}'.");
        }

        return descriptor;
    }

    public IReadOnlyList<string> GetQuickPrompts(AiExecutionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var isEn = context.NormalizedLocale == "en";

        return context.EffectiveRole switch
        {
            AssistantEffectiveRole.Guest => isEn
                ? [
                    "Find rooms under 2,000,000 VND near ICTU",
                    "Open the interactive map near ICTU",
                    "Filter mini apartments under 2.5M VND"
                ]
                : [
                    "TÃ¬m phÃ²ng dÆ°á»›i 2 triá»‡u gáº§n ICTU",
                    "Má»Ÿ báº£n Ä‘á»“ phÃ²ng trá» gáº§n ICTU",
                    "Lá»c chung cÆ° mini dÆ°á»›i 2,5 triá»‡u"
                ],

            AssistantEffectiveRole.Student => isEn
                ? [
                    "Find rooms under 2,000,000 VND near ICTU",
                    "Compare the 2 cheapest rooms near ICTU",
                    "Open my saved rooms"
                ]
                : [
                    "TÃ¬m phÃ²ng dÆ°á»›i 2 triá»‡u gáº§n ICTU",
                    "So sÃ¡nh 2 phÃ²ng ráº» nháº¥t gáº§n ICTU",
                    "Má»Ÿ danh sÃ¡ch phÃ²ng Ä‘Ã£ lÆ°u"
                ],

            AssistantEffectiveRole.Landlord => isEn
                ? [
                    "Show my listings",
                    "Draft a room listing near ICTU",
                    "Draft house rules for a student room",
                    "Mark one of my rooms as Rented"
                ]
                : [
                    "Xem danh sÃ¡ch phÃ²ng cá»§a tÃ´i",
                    "Soáº¡n nhÃ¡p tin Ä‘Äƒng phÃ²ng gáº§n ICTU",
                    "Soáº¡n nhÃ¡p ná»™i quy phÃ²ng trá» sinh viÃªn",
                    "ÄÃ¡nh dáº¥u má»™t phÃ²ng cá»§a tÃ´i Ä‘Ã£ cho thuÃª"
                ],

            AssistantEffectiveRole.Admin => isEn
                ? [
                    "Summarize pending landlords and open reports",
                    "List pending landlord verifications",
                    "Show open abuse reports"
                ]
                : [
                    "TÃ³m táº¯t chá»§ trá» chá» duyá»‡t vÃ  bÃ¡o cÃ¡o Ä‘ang má»Ÿ",
                    "Xem danh sÃ¡ch chá»§ trá» chá» xÃ¡c minh",
                    "Xem cÃ¡c bÃ¡o cÃ¡o vi pháº¡m Ä‘ang má»Ÿ"
                ],

            _ => Array.Empty<string>()
        };
    }

    private static bool IsAllowed(AiToolDescriptor descriptor, AiExecutionContext context)
    {
        if (!descriptor.AllowedRoles.Contains(context.EffectiveRole))
        {
            return false;
        }

        if (descriptor.Kind == AssistantToolKind.ServerWrite && !context.IsAuthenticated)
        {
            return false;
        }

        return true;
    }

    private static IReadOnlyList<AiToolDescriptor> BuildCatalog() =>
    [
        new AiToolDescriptor(
            AiToolNames.SearchRooms,
            AssistantToolKind.ServerRead,
            GuestAndStudent,
            new AiToolDefinition(
                AiToolNames.SearchRooms,
                "Search available verified rooms by campus, price, area, room type, distance, and sort order.",
                [
                    new("campusId", "string", "Campus ID from valid campuses list (optional)."),
                    new("minRentVnd", "integer", "Minimum monthly rent in VND."),
                    new("maxRentVnd", "integer", "Maximum monthly rent in VND."),
                    new("minAreaM2", "number", "Minimum room area in square meters."),
                    new("maxAreaM2", "number", "Maximum room area in square meters."),
                    new("roomTypes", "array", "Room types to include.", ItemType: "string", EnumValues: RoomTypeEnum),
                    new("maxDistanceKm", "number", "Maximum distance to campus in km."),
                    new("sort", "string", "Sort order.", EnumValues: SortEnum)
                ])),

        new AiToolDescriptor(
            AiToolNames.GetRoomDetail,
            AssistantToolKind.ServerRead,
            GuestAndStudent,
            new AiToolDefinition(
                AiToolNames.GetRoomDetail,
                "Get full details of a specific room by its real roomId.",
                [
                    new("roomId", "string", "Real room ID obtained from search_rooms.", Required: true)
                ])),

        new AiToolDescriptor(
            AiToolNames.CompareRooms,
            AssistantToolKind.ServerRead,
            GuestAndStudent,
            new AiToolDefinition(
                AiToolNames.CompareRooms,
                "Compare 2 or 3 rooms side-by-side to explain rent, area, utilities, and distance value.",
                [
                    new("roomIds", "array", "2 to 3 real room IDs to compare.", Required: true, ItemType: "string")
                ])),

        new AiToolDescriptor(
            AiToolNames.PrefillSearchFilters,
            AssistantToolKind.ClientAction,
            GuestAndStudent,
            new AiToolDefinition(
                AiToolNames.PrefillSearchFilters,
                "Pre-fill the app's search filters and optionally open Explore, Map, or Filters screen.",
                [
                    new("campusId", "string", "Campus ID to select."),
                    new("minRentVnd", "integer", "Minimum monthly rent in VND."),
                    new("maxRentVnd", "integer", "Maximum monthly rent in VND."),
                    new("minAreaM2", "number", "Minimum area in m2."),
                    new("maxAreaM2", "number", "Maximum area in m2."),
                    new("roomTypes", "array", "Room types to select.", ItemType: "string", EnumValues: RoomTypeEnum),
                    new("maxDistanceKm", "number", "Maximum distance in km."),
                    new("sort", "string", "Sort order.", EnumValues: SortEnum),
                    new("targetScreen", "string", "Screen to open after applying filters.", EnumValues: ["explore", "map", "filters"])
                ])),

        new AiToolDescriptor(
            AiToolNames.NavigateStudentScreen,
            AssistantToolKind.ClientAction,
            GuestAndStudent,
            new AiToolDefinition(
                AiToolNames.NavigateStudentScreen,
                "Navigate to Map, Room Detail, Compare, or Saved screen (Saved requires Student sign-in).",
                [
                    new("screen", "string", "Destination screen.", Required: true, EnumValues: StudentScreenEnum),
                    new("roomId", "string", "Required when screen is room_detail."),
                    new("roomIds", "array", "Optional 2-3 room IDs when screen is compare.", ItemType: "string")
                ])),

        new AiToolDescriptor(
            AiToolNames.ListMyListings,
            AssistantToolKind.ServerRead,
            LandlordOnly,
            new AiToolDefinition(
                AiToolNames.ListMyListings,
                "List the signed-in landlord's own room listings.",
                [
                    new("status", "string", "Optional status filter.", EnumValues: ["Available", "Rented", "Unpublished", "Suspended"])
                ])),

        new AiToolDescriptor(
            AiToolNames.GetMyListing,
            AssistantToolKind.ServerRead,
            LandlordOnly,
            new AiToolDefinition(
                AiToolNames.GetMyListing,
                "Get full details and current status of one of the signed-in landlord's own listings.",
                [
                    new("roomId", "string", "Real room ID owned by the signed-in landlord.", Required: true)
                ])),

        new AiToolDescriptor(
            AiToolNames.NavigateMyListings,
            AssistantToolKind.ClientAction,
            LandlordOnly,
            new AiToolDefinition(
                AiToolNames.NavigateMyListings,
                "Navigate to the landlord's My Listings management screen.",
                [])),

        new AiToolDescriptor(
            AiToolNames.DraftListingInfo,
            AssistantToolKind.ClientAction,
            LandlordOnly,
            new AiToolDefinition(
                AiToolNames.DraftListingInfo,
                "Prepare a structured room listing draft and open ListingEditorPage pre-filled for review.",
                [
                    new("title", "string", "Concise Vietnamese/English listing title.", Required: true),
                    new("description", "string", "Clear room description highlighting amenities and nearby campus.", Required: true),
                    new("monthlyRentVnd", "integer", "Estimated monthly rent in VND."),
                    new("depositVnd", "integer", "Deposit amount in VND."),
                    new("areaM2", "number", "Room area in m2."),
                    new("roomType", "string", "Room type.", EnumValues: RoomTypeEnum)
                ])),

        new AiToolDescriptor(
            AiToolNames.DraftHouseRules,
            AssistantToolKind.ClientAction,
            LandlordOnly,
            new AiToolDefinition(
                AiToolNames.DraftHouseRules,
                "Prepare structured house rules draft and open HouseRulesEditorPage pre-filled for review.",
                [
                    new("roomId", "string", "Optional owned roomId if drafting rules for an existing listing."),
                    new("quietHours", "string", "Quiet hours window, e.g. 22:00 - 06:00."),
                    new("curfew", "string", "Gate curfew time, e.g. 23:00."),
                    new("guestPolicy", "string", "Guest policy.", EnumValues: ["Allowed", "DaytimeOnly", "NotAllowed"]),
                    new("cookingPolicy", "string", "Cooking policy.", EnumValues: ["Allowed", "ElectricOnly", "NotAllowed"]),
                    new("otherRules", "string", "Additional concise rules text.")
                ])),

        new AiToolDescriptor(
            AiToolNames.ChangeListingStatus,
            AssistantToolKind.ServerWrite,
            LandlordOnly,
            new AiToolDefinition(
                AiToolNames.ChangeListingStatus,
                "Propose changing one of the landlord's own listings to Available, Rented, or Unpublished (always requires user confirmation).",
                [
                    new("roomId", "string", "Real room ID owned by the signed-in landlord.", Required: true),
                    new("targetStatus", "string", "Desired target status.", Required: true, EnumValues: TargetListingStatusEnum)
                ]),
            RequiresConfirmation: true),

        new AiToolDescriptor(
            AiToolNames.GetAdminDashboardSummary,
            AssistantToolKind.ServerRead,
            AdminOnly,
            new AiToolDefinition(
                AiToolNames.GetAdminDashboardSummary,
                "Get real-time counts of users, pending landlords, active/suspended listings, open reports, and low-rated rooms.",
                [])),

        new AiToolDescriptor(
            AiToolNames.ListPendingLandlords,
            AssistantToolKind.ServerRead,
            AdminOnly,
            new AiToolDefinition(
                AiToolNames.ListPendingLandlords,
                "List landlords currently awaiting admin verification.",
                [
                    new("pageSize", "integer", "Maximum items to fetch (1..20).")
                ])),

        new AiToolDescriptor(
            AiToolNames.ListOpenReports,
            AssistantToolKind.ServerRead,
            AdminOnly,
            new AiToolDefinition(
                AiToolNames.ListOpenReports,
                "List open listing and user abuse reports awaiting admin review.",
                [
                    new("targetType", "string", "Optional filter by report target.", EnumValues: ["Listing", "User"]),
                    new("pageSize", "integer", "Maximum items to fetch (1..20).")
                ])),

        new AiToolDescriptor(
            AiToolNames.NavigateAdminScreen,
            AssistantToolKind.ClientAction,
            AdminOnly,
            new AiToolDefinition(
                AiToolNames.NavigateAdminScreen,
                "Navigate directly to Admin Moderation queues, a specific Report Detail, or a User Detail screen.",
                [
                    new("screen", "string", "Admin destination screen.", Required: true, EnumValues: AdminScreenEnum),
                    new("reportId", "string", "Required when screen is admin_report."),
                    new("userId", "string", "Required when screen is admin_user.")
                ]))
    ];
}
