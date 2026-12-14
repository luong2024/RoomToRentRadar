using System.Data.Common;
using RoomToRentRadar.Application.UseCases.Admin;
using RoomToRentRadar.Application.UseCases.Audit;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Requests.Audit;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Application.Admin;

[TestFixture]
public class AdminDashboardAndCampusUseCaseTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 14, 8, 30, 0, DateTimeKind.Utc);

    [Test]
    public async Task GetAdminDashboardSummaryUseCase_ReturnsSummaryFromQueryRepository()
    {
        var queryRepo = Substitute.For<IAdminDashboardQueryRepository>();
        var expected = new AdminDashboardSummaryDto(
            new AdminUsersByRoleCountDto(10, 4, 1, 15),
            PendingLandlordsCount: 2,
            new AdminListingsSummaryCountDto(12, 1, 3),
            OpenReportsCount: 5,
            GeneratedAtUtc: FixedNow);
        queryRepo.GetSummaryAsync(Arg.Any<CancellationToken>()).Returns(expected);

        var sut = new GetAdminDashboardSummaryUseCase(queryRepo);
        var actual = await sut.ExecuteAsync();

        Assert.That(actual, Is.EqualTo(expected));
    }

    [Test]
    public async Task GetAdminCampusUseCase_WhenCampusMissing_ThrowsEntityNotFoundException()
    {
        var readRepo = Substitute.For<ICampusRepository>();
        readRepo.GetByIdAsync("UNKNOWN", Arg.Any<CancellationToken>()).Returns((Campus?)null);

        var sut = new GetAdminCampusUseCase(readRepo);

        Assert.ThrowsAsync<EntityNotFoundException>(async () => await sut.ExecuteAsync("UNKNOWN"));
    }

    [Test]
    public async Task UpdateAdminCampusUseCase_WhenIfMatchMissing_ThrowsIfMatchRequiredException()
    {
        var readRepo = Substitute.For<ICampusRepository>();
        var writeRepo = Substitute.For<ICampusWriteRepository>();
        var auditRepo = Substitute.For<IAuditLogRepository>();
        var clock = Substitute.For<IClock>();
        var sut = new UpdateAdminCampusUseCase(readRepo, writeRepo, auditRepo, clock);

        var cmd = new UpdateAdminCampusCommand(
            "admin-1",
            "ICTU",
            IfMatch: null,
            new UpdateAdminCampusRequest("ICTU", "ICTU", "Z115", 21.5851, 105.8066, true));

        Assert.ThrowsAsync<IfMatchRequiredException>(async () => await sut.ExecuteAsync(cmd));
    }

    [Test]
    public async Task UpdateAdminCampusUseCase_WhenIfMatchStale_ThrowsEtagMismatchException()
    {
        var readRepo = Substitute.For<ICampusRepository>();
        var writeRepo = Substitute.For<ICampusWriteRepository>();
        var auditRepo = Substitute.For<IAuditLogRepository>();
        var clock = Substitute.For<IClock>();
        readRepo.GetByIdAsync("ICTU", Arg.Any<CancellationToken>())
            .Returns(new Campus("ICTU", "ICTU", "ICTU", 21.5851, 105.8066, true, 1, version: 3));

        var sut = new UpdateAdminCampusUseCase(readRepo, writeRepo, auditRepo, clock);
        var cmd = new UpdateAdminCampusCommand(
            "admin-1",
            "ICTU",
            IfMatch: "\"2\"",
            new UpdateAdminCampusRequest("ICTU", "ICTU", "Z115", 21.5851, 105.8066, true));

        Assert.ThrowsAsync<EtagMismatchException>(async () => await sut.ExecuteAsync(cmd));
        await writeRepo.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default, default);
    }

    [Test]
    public async Task UpdateAdminCampusUseCase_WhenAuditInsertFails_StillReturnsUpdatedCampus()
    {
        var readRepo = Substitute.For<ICampusRepository>();
        var writeRepo = Substitute.For<ICampusWriteRepository>();
        var auditRepo = Substitute.For<IAuditLogRepository>();
        var clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(FixedNow);

        readRepo.GetByIdAsync("ICTU", Arg.Any<CancellationToken>())
            .Returns(new Campus("ICTU", "ICTU", "ICTU", 21.5851, 105.8066, true, 1, version: 1));
        auditRepo.InsertAsync(Arg.Any<AuditLogEntry>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException(new FakeDbException()));

        var sut = new UpdateAdminCampusUseCase(readRepo, writeRepo, auditRepo, clock);
        var cmd = new UpdateAdminCampusCommand(
            "admin-1",
            "ICTU",
            IfMatch: "\"1\"",
            new UpdateAdminCampusRequest("ICTU Updated", "ICTU", "Đường Z115, Thái Nguyên", 21.5860, 105.8067, true));

        var result = await sut.ExecuteAsync(cmd);

        Assert.Multiple(() =>
        {
            Assert.That(result.Name, Is.EqualTo("ICTU Updated"));
            Assert.That(result.Address, Is.EqualTo("Đường Z115, Thái Nguyên"));
            Assert.That(result.IsCoordinatesVerified, Is.True);
            Assert.That(result.Version, Is.EqualTo(2));
        });
        await writeRepo.Received(1).UpdateAsync(Arg.Is<Campus>(c => c.Id == "ICTU" && c.Version == 2), 1, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task GetAuditLogsUseCase_WhenDateRangeReversedOrPagingInvalid_ThrowsDomainValidationException()
    {
        var repo = Substitute.For<IAuditLogRepository>();
        var sut = new GetAuditLogsUseCase(repo);

        Assert.ThrowsAsync<DomainValidationException>(async () =>
            await sut.ExecuteAsync(new AuditLogQueryRequest(FromUtc: FixedNow, ToUtc: FixedNow.AddMinutes(-1))));

        Assert.ThrowsAsync<DomainValidationException>(async () =>
            await sut.ExecuteAsync(new AuditLogQueryRequest(PageNumber: 0)));

        Assert.ThrowsAsync<DomainValidationException>(async () =>
            await sut.ExecuteAsync(new AuditLogQueryRequest(PageSize: 201)));
    }

    private sealed class FakeDbException : DbException;
}
