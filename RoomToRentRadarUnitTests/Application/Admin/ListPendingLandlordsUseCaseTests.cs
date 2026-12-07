using RoomToRentRadar.Application.UseCases.Admin;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Application.Admin;

/// <summary>
/// UC-40 / BR-AUTH-03: the pending-landlord queue validates paging (1..50) and maps the read rows to
/// the least-privilege <c>PendingLandlordDto</c> (no credentials, no SSO subject).
/// </summary>
[TestFixture]
public class ListPendingLandlordsUseCaseTests
{
    private static readonly DateTime CreatedAtUtc = new(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc);

    private IPendingLandlordReadRepository _readRepository = null!;
    private ListPendingLandlordsUseCase _useCase = null!;

    [SetUp]
    public void SetUp()
    {
        _readRepository = Substitute.For<IPendingLandlordReadRepository>();
        _useCase = new ListPendingLandlordsUseCase(_readRepository);

        _readRepository
            .ListPendingAsync(Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new PagedPendingLandlordRows(
                Items:
                [
                    new PendingLandlordRow(
                        "landlord-1", "Chị Hoa", "hoa@example.com", "0912345678", CreatedAtUtc)
                ],
                TotalCount: 1,
                PageNumber: 1,
                PageSize: 20));
    }

    [Test]
    public async Task ExecuteAsync_ValidQuery_MapsRowsAndPageMetadata()
    {
        var result = await _useCase.ExecuteAsync(new ListPendingLandlordsQuery());

        Assert.Multiple(() =>
        {
            Assert.That(result.Items, Has.Count.EqualTo(1));
            Assert.That(result.TotalCount, Is.EqualTo(1));
            Assert.That(result.PageNumber, Is.EqualTo(1));
            Assert.That(result.PageSize, Is.EqualTo(20));
            Assert.That(result.Items[0].Id, Is.EqualTo("landlord-1"));
            Assert.That(result.Items[0].FullName, Is.EqualTo("Chị Hoa"));
            Assert.That(result.Items[0].Email, Is.EqualTo("hoa@example.com"));
            Assert.That(result.Items[0].PhoneNumber, Is.EqualTo("0912345678"));
            Assert.That(result.Items[0].CreatedAtUtc, Is.EqualTo(CreatedAtUtc));
        });

        await _readRepository.Received(1).ListPendingAsync(1, 20, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_NullQuery_ThrowsArgumentNullException()
    {
        Assert.ThrowsAsync<ArgumentNullException>(
            async () => await _useCase.ExecuteAsync(null!));

        await _readRepository.DidNotReceiveWithAnyArgs()
            .ListPendingAsync(default, default, default);
    }

    [TestCase(0)]
    [TestCase(-1)]
    public async Task ExecuteAsync_PageNumberBelowOne_ThrowsValidation(int pageNumber)
    {
        var ex = Assert.ThrowsAsync<DomainValidationException>(
            async () => await _useCase.ExecuteAsync(new ListPendingLandlordsQuery(PageNumber: pageNumber)));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
    }

    [TestCase(0)]
    [TestCase(51)]
    public async Task ExecuteAsync_PageSizeOutOfRange_ThrowsValidation(int pageSize)
    {
        var ex = Assert.ThrowsAsync<DomainValidationException>(
            async () => await _useCase.ExecuteAsync(new ListPendingLandlordsQuery(PageSize: pageSize)));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
        await _readRepository.DidNotReceiveWithAnyArgs()
            .ListPendingAsync(default, default, default);
    }

    [TestCase(1)]
    [TestCase(50)]
    public async Task ExecuteAsync_PageSizeBoundaries_AreAccepted(int pageSize)
    {
        await _useCase.ExecuteAsync(new ListPendingLandlordsQuery(1, pageSize));

        await _readRepository.Received(1).ListPendingAsync(1, pageSize, Arg.Any<CancellationToken>());
    }
}
