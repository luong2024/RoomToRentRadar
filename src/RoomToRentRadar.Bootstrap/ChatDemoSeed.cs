using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.Validators;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;
using RoomStatus = RoomToRentRadar.Domain.Entities.RoomStatus;

namespace RoomToRentRadar.Bootstrap;

internal static class ChatDemoSeed
{
    private const string RoomId = "room-chat-demo-ictu";

    public static async Task RunAsync(IServiceProvider services, string password, CancellationToken cancellationToken)
    {
        PasswordPolicyValidator.Validate(password);
        var users = services.GetRequiredService<IUserRepository>();
        var unitOfWork = services.GetRequiredService<IUnitOfWork>();
        var hasher = services.GetRequiredService<IPasswordHasher>();
        var now = services.GetRequiredService<TimeProvider>().GetUtcNow();

        async Task<User> EnsureUserAsync(string address, UserRole role)
        {
            var email = EmailAddress.Create(address);
            var user = await users.GetByEmailAsync(email, cancellationToken);
            if (user is not null)
            {
                if (user.Role != role || !user.IsVerified || !user.IsActive)
                {
                    throw new InvalidOperationException($"The existing demo account {email.Value} has unexpected settings.");
                }

                return user;
            }

            user = User.RegisterLocalUser(email, hasher.HashPassword(password), role, now);
            user.MarkAsVerified(now);
            await users.AddAsync(user, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return user;
        }

        var landlord = await EnsureUserAsync("chat-landlord@roomtorentradar.test", UserRole.Landlord);
        await EnsureUserAsync("chat-student@roomtorentradar.test", UserRole.Student);

        var rooms = services.GetRequiredService<IRoomRepository>();
        var room = await rooms.GetByIdAsync(RoomId, cancellationToken);
        if (room is null)
        {
            room = await rooms.CreateAsync(new Room
            {
                Id = RoomId,
                CampusId = "campus-ictu",
                Title = "Chat Demo - ICTU private room",
                Description = "Sample listing for testing student and landlord messages.",
                Address = "Z115, Quyet Thang, Thai Nguyen",
                Price = 1600000,
                Area = 20,
                RoomType = "Private room",
                Status = RoomStatus.Available,
                IsPublished = true,
                LandlordId = landlord.Id,
                LandlordPhone = "+12025550142",
                Latitude = 21.5865,
                Longitude = 105.8080,
                CreatedAt = now.UtcDateTime
            }, cancellationToken);
        }

        if (room.LandlordId != landlord.Id || !room.IsDisplayable)
        {
            throw new InvalidOperationException("The existing chat demo listing has unexpected settings.");
        }

        var visibility = services.GetRequiredService<IRoomListingVisibilityWriter>();
        var campuses = await visibility.PublishAsync(room, room.PendingSyncId, cancellationToken);
        var cache = services.GetRequiredService<IRoomListingCacheInvalidator>();
        foreach (var campus in campuses)
        {
            await cache.InvalidateCampusAsync(campus, cancellationToken);
        }
        await visibility.CompletePublicationSyncAsync(room.Id, room.PendingSyncId, cancellationToken);
    }
}
