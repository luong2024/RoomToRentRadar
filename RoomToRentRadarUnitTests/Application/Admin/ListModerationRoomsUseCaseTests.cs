using RoomToRentRadar.Application.UseCases.Admin;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadarUnitTests.Application;

namespace RoomToRentRadarUnitTests.Application.Admin;

/// <summary>
/// UC-41 / BR-LST-04..05: the moderation queue whitelists the exact lowercase queue value, validates
/// paging (1..50) and maps the read rows to summaries with public cover URLs.
/// </summary>
[TestFixture]
public class ListModerationRoomsUseCaseTests
{
    private IModerationRoomReadRepository _readRepository = null!;
    private FakePhotoStorage _storage = null!;
    private ListModerationRoomsUseCase _useCase = null!;

    [SetUp]
    public void SetUp()
    {
        _readRepository = Substitute.For<IModerationRoomReadRepository>();
        _storage = new FakePhotoStorage();
        _useCase = new ListModerationRoomsUseCase(_readRepository, _storage);

        _readRepository
            .ListQueueAsync(Arg.Any<ModerationQueue>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new PagedModerationRoomRows(
                Items: [AdminModerationTestData.Row()],
                TotalCount: 1,
                PageNumber: 1,
                PageSize: 20));
    }

    [TestCase("pending", ModerationQueue.Pending)]
    [TestCase("rereview", ModerationQueue.Rereview)]
    public async Task ExecuteAsync_ValidQueue_UsesWhitelistedQueueAndReturnsMappedPage(
        string queue,
        ModerationQueue expected)
    {
        var result = await _useCase.ExecuteAsync(new ListModerationRoomsQuery(queue));

        Assert.Multiple(() =>
        {
            Assert.That(result.Items, Has.Count.EqualTo(1));
            Assert.That(result.TotalCount, Is.EqualTo(1));
            Assert.That(result.PageNumber, Is.EqualTo(1));
            Assert.That(result.PageSize, Is.EqualTo(20));
            Assert.That(result.Items[0].CoverThumbUrl, Is.EqualTo("https://media.test/rooms/2026/12/room-1/thumb.jpg"));
        });

        await _readRepository.Received(1).ListQueueAsync(
            expected, 1, 20, Arg.Any<CancellationToken>());
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("Pending")]
    [TestCase("1")]
    [TestCase("other")]
    public async Task ExecuteAsync_InvalidQueue_ThrowsValidation(string? queue)
    {
        await Assert.ThatAsync(
            () => _useCase.ExecuteAsync(new ListModerationRoomsQuery(queue)),
            Throws.TypeOf<DomainValidationException>());

        await _readRepository.DidNotReceiveWithAnyArgs()
            .ListQueueAsync(default, default, default, default);
    }

    [TestCase(0)]
    [TestCase(-1)]
    public async Task ExecuteAsync_InvalidPageNumber_ThrowsValidation(int pageNumber)
    {
        await Assert.ThatAsync(
            () => _useCase.ExecuteAsync(new ListModerationRoomsQuery("pending", pageNumber, 20)),
            Throws.TypeOf<DomainValidationException>());
    }

    [TestCase(0)]
    [TestCase(51)]
    public async Task ExecuteAsync_PageSizeOutOfRange_ThrowsValidation(int pageSize)
    {
        await Assert.ThatAsync(
            () => _useCase.ExecuteAsync(new ListModerationRoomsQuery("pending", 1, pageSize)),
            Throws.TypeOf<DomainValidationException>());
    }

    [TestCase(1)]
    [TestCase(50)]
    public async Task ExecuteAsync_PageSizeBoundaries_AreAccepted(int pageSize)
    {
        var result = await _useCase.ExecuteAsync(new ListModerationRoomsQuery("pending", 1, pageSize));

        Assert.That(result.PageSize, Is.EqualTo(20), "The read model supplies the effective page meta.");
        await _readRepository.Received(1).ListQueueAsync(
            ModerationQueue.Pending, 1, pageSize, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_RowWithoutCover_MapsNullCoverUrl()
    {
        _readRepository
            .ListQueueAsync(Arg.Any<ModerationQueue>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new PagedModerationRoomRows(
                Items: [AdminModerationTestData.Row(coverThumbPath: null)],
                TotalCount: 1,
                PageNumber: 1,
                PageSize: 20));

        var result = await _useCase.ExecuteAsync(new ListModerationRoomsQuery("pending"));

        Assert.That(result.Items[0].CoverThumbUrl, Is.Null);
        Assert.That(result.Items[0].LandlordName, Is.EqualTo("Nguyen Van Chu"));
        Assert.That(result.Items[0].OpenReportCount, Is.EqualTo(2));
    }
}
