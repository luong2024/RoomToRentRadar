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
    public async Task GetAdminDashboardSummaryUseCase_ReturnsSummaryWithClockTimestamp()
    {
        var queryRepo = Substitute.For<IAdminDashboardQueryRepository>();
        var clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(FixedNow);

        var rawSummary = new AdminDashboardSummaryDto(
            new AdminUsersByRoleCountDto(10, 4, 1, 15),
            PendingLandlordsCount: 2,
            new AdminListingsSummaryCountDto(12, 1, 3),
            OpenReportsCount: 5,
            GeneratedAtUtc: DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc));
        queryRepo.GetSummaryAsync(Arg.Any<CancellationToken>()).Returns(rawSummary);

        var sut = new GetAdminDashboardSummaryUseCase(queryRepo, clock);
        var actual = await sut.ExecuteAsync();

        Assert.That(actual, Is.EqualTo(rawSummary with { GeneratedAtUtc = FixedNow }));
    }

    [Test]
    public async Task ListAdminCampusesUseCase_OrdersDefaultFirstThenSortOrderAndId_AndMapsAllFields()
    {
        var readRepo = Substitute.For<ICampusRepository>();
        var campuses = new List<Campus>
        {
            new("TNUS", "ĐH Khoa học", "TNUS", 21.5887, 105.8098, isDefault: false, sortOrder: 2, address: "Tân Thịnh", isCoordinatesVerified: false, updatedAtUtc: null, version: 1),
            new("SFL", "Trường Ngoại ngữ", "SFL", 21.5912, 105.8074, isDefault: false, sortOrder: 2, address: null, isCoordinatesVerified: false, updatedAtUtc: null, version: 1),
            new("ICTU", "ĐH CNTT & TT", "ICTU", 21.5851, 105.8066, isDefault: true, sortOrder: 1, address: "Quyết Thắng", isCoordinatesVerified: true, updatedAtUtc: FixedNow, version: 3)
        };
        readRepo.GetAllAsync(Arg.Any<CancellationToken>()).Returns(campuses);

        var sut = new ListAdminCampusesUseCase(readRepo);
        var result = await sut.ExecuteAsync();

        Assert.Multiple(() =>
        {
            Assert.That(result.Count, Is.EqualTo(3));
            Assert.That(result.Select(c => c.Id).ToArray(), Is.EqualTo(new[] { "ICTU", "SFL", "TNUS" }));
            Assert.That(result[0].Name, Is.EqualTo("ĐH CNTT & TT"));
            Assert.That(result[0].ShortName, Is.EqualTo("ICTU"));
            Assert.That(result[0].Address, Is.EqualTo("Quyết Thắng"));
            Assert.That(result[0].Latitude, Is.EqualTo(21.5851));
            Assert.That(result[0].Longitude, Is.EqualTo(105.8066));
            Assert.That(result[0].IsCoordinatesVerified, Is.True);
            Assert.That(result[0].IsDefault, Is.True);
            Assert.That(result[0].SortOrder, Is.EqualTo(1));
            Assert.That(result[0].UpdatedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(result[0].Version, Is.EqualTo(3));
        });
    }

    [Test]
    public async Task ListAdminCampusesUseCase_WhenEmpty_ReturnsEmptyList()
    {
        var readRepo = Substitute.For<ICampusRepository>();
        readRepo.GetAllAsync(Arg.Any<CancellationToken>()).Returns(Array.Empty<Campus>());

        var sut = new ListAdminCampusesUseCase(readRepo);
        var result = await sut.ExecuteAsync();

        Assert.That(result, Is.Empty);
    }

    [Test]
    public void GetAdminCampusUseCase_WhenCampusMissing_ThrowsEntityNotFoundException()
    {
        var readRepo = Substitute.For<ICampusRepository>();
        readRepo.GetByIdAsync("UNKNOWN", Arg.Any<CancellationToken>()).Returns((Campus?)null);

        var sut = new GetAdminCampusUseCase(readRepo);

        Assert.ThrowsAsync<EntityNotFoundException>(async () => await sut.ExecuteAsync("UNKNOWN"));
    }

    [Test]
    public void UpdateAdminCampusUseCase_WhenIfMatchMissing_ThrowsIfMatchRequiredException()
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
    public void GetAuditLogsUseCase_WhenDateRangeReversedOrPagingInvalid_ThrowsDomainValidationException()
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
