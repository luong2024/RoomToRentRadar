using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Application.Tests;

public class CampusLocationResolverTests
{
    [TestCase(null)]
    [TestCase(5d)]
    public async Task Resolve_CampusProvidesOriginAndPreservesRadius(double? radius)
    {
        var repository = new CampusRepository();
        using var cancellation = new CancellationTokenSource();
        var result = await new CampusLocationResolver(repository).ResolveAsync(
            new SearchRoomsQuery { CampusId = "campus", RadiusInKm = radius }, cancellation.Token);
        Assert.Multiple(() =>
        {
            Assert.That(result.Latitude, Is.EqualTo(21));
            Assert.That(result.Longitude, Is.EqualTo(105));
            Assert.That(result.RadiusInKm, Is.EqualTo(radius));
            Assert.That(repository.LastToken, Is.EqualTo(cancellation.Token));
        });
    }

    [TestCase(null)]
    [TestCase("campus")]
    public async Task Resolve_ExplicitOriginTakesPrecedence(string? campusId)
    {
        var repository = new CampusRepository();
        var query = new SearchRoomsQuery { CampusId = campusId, Latitude = 10, Longitude = 106, RadiusInKm = 3 };
        var result = await new CampusLocationResolver(repository).ResolveAsync(query);
        Assert.That(result, Is.EqualTo(query));
        Assert.That(repository.Calls, Is.EqualTo(campusId is null ? 0 : 1));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Resolve_UnknownCampusFailsEvenWithExplicitOrigin(bool explicitOrigin)
    {
        var query = new SearchRoomsQuery
        {
            CampusId = "missing",
            Latitude = explicitOrigin ? 10 : null,
            Longitude = explicitOrigin ? 106 : null
        };
        Assert.ThrowsAsync<CampusNotFoundException>(() => new CampusLocationResolver(new CampusRepository()).ResolveAsync(query));
    }

    [Test]
    public async Task Resolve_NoCampusOrOriginLeavesDistanceOptional()
    {
        var result = await new CampusLocationResolver(new CampusRepository()).ResolveAsync(new SearchRoomsQuery());
        Assert.That(result.Latitude, Is.Null);
        Assert.That(result.Longitude, Is.Null);
        Assert.That(result.RadiusInKm, Is.Null);
    }

    [Test]
    public async Task Resolve_OptionalRepositoryPreservesExistingDirectCallerBehavior()
    {
        var query = new SearchRoomsQuery { CampusId = "campus" };
        Assert.That(await new CampusLocationResolver().ResolveAsync(query), Is.EqualTo(query));
    }

    private sealed class CampusRepository : ICampusRepository
    {
        public int Calls { get; private set; }
        public CancellationToken LastToken { get; private set; }

        public Task<Campus?> GetByIdAsync(string campusId, CancellationToken cancellationToken = default)
        {
            Calls++;
            LastToken = cancellationToken;
            return Task.FromResult<Campus?>(campusId == "campus"
                ? new Campus("campus", "Campus", "C", new GeoLocation(21, 105), "Address")
                : null);
        }

        public Task AddAsync(Campus campus, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
