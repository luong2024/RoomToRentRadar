using NSubstitute;
using RoomToRentRadar.Application.UseCases.SavedSearches;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Rooms;
using RoomToRentRadar.Ports.Contracts.Requests.SavedSearches;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Application.SavedSearches;

[TestFixture]
public class SavedSearchUseCasesTests
{
    private static readonly DateTime FixedNow = new(2026, 11, 20, 8, 0, 0, DateTimeKind.Utc);
    private ISavedSearchRepository _repository = null!;
    private ICampusRepository _campusRepository = null!;
    private IClock _clock = null!;

    [SetUp]
    public void SetUp()
    {
        _repository = Substitute.For<ISavedSearchRepository>();
        _campusRepository = Substitute.For<ICampusRepository>();
        _clock = Substitute.For<IClock>();
        _clock.UtcNow.Returns(FixedNow);
        _campusRepository.GetByIdAsync("ICTU", Arg.Any<CancellationToken>())
            .Returns(new Campus("ICTU", "ICTU", "ICTU", 21.5851, 105.8066, true, 1));
    }

    private static SearchCriteriaDto ValidCriteriaDto(IReadOnlyList<GeoPointDto>? polygon = null, string sort = "distance") =>
        new("ICTU", 1_000_000, 2_500_000, 15, 30, new[] { RoomType.BoardingRoom }, 2.0, sort, polygon);

    private static SavedSearch SampleSavedSearch(string id = "ss-1", string userId = "user-1") =>
        SavedSearch.Create(
            id,
            userId,
            "Near ICTU",
            new SavedSearchCriteria("ICTU", 1_000_000, 2_500_000, 15, 30, new[] { RoomType.BoardingRoom }, 2.0, "distance", null),
            AlertState.Active,
            FixedNow);

    [Test]
    public async Task Create_ValidRequest_PersistsAndReturnsDto()
    {
        _repository.CountByUserIdAsync("user-1", Arg.Any<CancellationToken>()).Returns(2);
        _repository.ExistsByNameAsync("user-1", "Near ICTU", null, Arg.Any<CancellationToken>()).Returns(false);

        var useCase = new CreateSavedSearchUseCase(_repository, _campusRepository, _clock);
        var dto = await useCase.ExecuteAsync(
            "user-1",
            new CreateSavedSearchRequest("  Near ICTU  ", ValidCriteriaDto(), AlertState.Active));

        Assert.Multiple(() =>
        {
            Assert.That(dto.Id, Is.Not.Empty);
            Assert.That(dto.Name, Is.EqualTo("Near ICTU"));
            Assert.That(dto.AlertState, Is.EqualTo(AlertState.Active));
            Assert.That(dto.Criteria.CampusId, Is.EqualTo("ICTU"));
        });
        await _repository.Received(1).AddAsync(Arg.Is<SavedSearch>(s => s.UserId == "user-1" && s.Name == "Near ICTU"), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Create_AtTenSavedSearches_ThrowsLimitExceeded()
    {
        _repository.CountByUserIdAsync("user-1", Arg.Any<CancellationToken>()).Returns(10);

        var useCase = new CreateSavedSearchUseCase(_repository, _campusRepository, _clock);
        await Assert.ThatAsync(
            async () => await useCase.ExecuteAsync("user-1", new CreateSavedSearchRequest("11th", ValidCriteriaDto(), AlertState.Off)),
            Throws.TypeOf<LimitExceededException>()
                .With.Property(nameof(LimitExceededException.ErrorCode)).EqualTo(ProblemCodes.LimitExceeded));
    }

    [Test]
    public async Task Create_DuplicateName_ThrowsConcurrencyConflict()
    {
        _repository.CountByUserIdAsync("user-1", Arg.Any<CancellationToken>()).Returns(1);
        _repository.ExistsByNameAsync("user-1", "Near ICTU", null, Arg.Any<CancellationToken>()).Returns(true);

        var useCase = new CreateSavedSearchUseCase(_repository, _campusRepository, _clock);

        await Assert.ThatAsync(
            async () => await useCase.ExecuteAsync("user-1", new CreateSavedSearchRequest("Near ICTU", ValidCriteriaDto(), AlertState.Off)),
            Throws.TypeOf<ConcurrencyConflictException>());
    }

    [Test]
    public async Task Create_UnknownCampus_ThrowsCampusNotFound()
    {
        _campusRepository.GetByIdAsync("UNKNOWN", Arg.Any<CancellationToken>()).Returns((Campus?)null);
        var useCase = new CreateSavedSearchUseCase(_repository, _campusRepository, _clock);

        await Assert.ThatAsync(
            async () => await useCase.ExecuteAsync("user-1", new CreateSavedSearchRequest("Test", ValidCriteriaDto() with { CampusId = "UNKNOWN" }, AlertState.Off)),
            Throws.TypeOf<DomainValidationException>()
                .With.Property(nameof(DomainValidationException.ErrorCode)).EqualTo(ProblemCodes.CampusNotFound));
    }

    [Test]
    public async Task ListMySavedSearches_ReturnsMappedDtos()
    {
        _repository.ListByUserIdAsync("user-1", Arg.Any<CancellationToken>())
            .Returns(new[] { SampleSavedSearch() });

        var useCase = new ListMySavedSearchesUseCase(_repository);
        var result = await useCase.ExecuteAsync("user-1");

        Assert.That(result, Has.Count.EqualTo(1));
        Assert.That(result[0].Name, Is.EqualTo("Near ICTU"));
    }

    [Test]
    public async Task Update_OwnedSearch_UpdatesAndReturnsDto()
    {
        var existing = SampleSavedSearch();
        _repository.GetOwnedByIdAsync("ss-1", "user-1", Arg.Any<CancellationToken>()).Returns(existing);
        _repository.ExistsByNameAsync("user-1", "Updated", "ss-1", Arg.Any<CancellationToken>()).Returns(false);

        var useCase = new UpdateSavedSearchUseCase(_repository, _campusRepository, _clock);
        var dto = await useCase.ExecuteAsync("user-1", "ss-1", new UpdateSavedSearchRequest("Updated", ValidCriteriaDto()));

        Assert.That(dto.Name, Is.EqualTo("Updated"));
        await _repository.Received(1).UpdateAsync(existing, 1, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Update_NotOwnedOrMissing_ThrowsNotFound()
    {
        _repository.GetOwnedByIdAsync("ss-1", "user-2", Arg.Any<CancellationToken>()).Returns((SavedSearch?)null);
        var useCase = new UpdateSavedSearchUseCase(_repository, _campusRepository, _clock);

        await Assert.ThatAsync(
            async () => await useCase.ExecuteAsync("user-2", "ss-1", new UpdateSavedSearchRequest("Updated", ValidCriteriaDto())),
            Throws.TypeOf<EntityNotFoundException>()
                .With.Property(nameof(EntityNotFoundException.ErrorCode)).EqualTo(ProblemCodes.NotFound));
    }

    [Test]
    public async Task SetAlertState_OwnedSearch_TogglesState()
    {
        var existing = SampleSavedSearch();
        _repository.GetOwnedByIdAsync("ss-1", "user-1", Arg.Any<CancellationToken>()).Returns(existing);

        var useCase = new SetSavedSearchAlertUseCase(_repository, _clock);
        var dto = await useCase.ExecuteAsync("user-1", "ss-1", new SetAlertStateRequest(AlertState.Paused));

        Assert.That(dto.AlertState, Is.EqualTo(AlertState.Paused));
        await _repository.Received(1).UpdateAsync(existing, 1, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Delete_NotOwned_ThrowsNotFound()
    {
        _repository.DeleteOwnedAsync("ss-1", "user-2", Arg.Any<CancellationToken>()).Returns(false);
        var useCase = new DeleteSavedSearchUseCase(_repository);

        await Assert.ThatAsync(
            async () => await useCase.ExecuteAsync("user-2", "ss-1"),
            Throws.TypeOf<EntityNotFoundException>()
                .With.Property(nameof(EntityNotFoundException.ErrorCode)).EqualTo(ProblemCodes.NotFound));
    }

    [Test]
    public async Task Create_EmptyPolygonArray_ThrowsValidationFailed()
    {
        var useCase = new CreateSavedSearchUseCase(_repository, _campusRepository, _clock);
        var criteriaWithEmptyPolygon = ValidCriteriaDto(polygon: Array.Empty<GeoPointDto>());

        await Assert.ThatAsync(
            async () => await useCase.ExecuteAsync(
                "user-1",
                new CreateSavedSearchRequest("Empty Poly", criteriaWithEmptyPolygon, AlertState.Off)),
            Throws.TypeOf<DomainValidationException>()
                .With.Property(nameof(DomainValidationException.ErrorCode)).EqualTo(ProblemCodes.ValidationFailed));
    }
}
