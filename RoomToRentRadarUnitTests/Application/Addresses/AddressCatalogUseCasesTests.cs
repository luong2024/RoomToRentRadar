using NSubstitute;
using RoomToRentRadar.Application.UseCases.Addresses;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Requests.Addresses;
using RoomToRentRadar.Ports.Contracts.Responses.Addresses;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Application.Addresses;

/// <summary>
/// US08 / T08.8 read use cases over the seeded catalog (BR-ADDR-01..03): province/ward/hamlet lookups
/// map entities to DTOs, forward the read flags and reject blank, missing, inactive or undefined inputs.
/// </summary>
[TestFixture]
public class AddressCatalogUseCasesTests
{
    private IAddressCatalogRepository _catalog = null!;

    [SetUp]
    public void SetUp() => _catalog = Substitute.For<IAddressCatalogRepository>();

    // ----------------------------------------------------------------- provinces

    [Test]
    public async Task ListProvinces_OnlyListingSupported_MapsFieldsAndForwardsFlag()
    {
        _catalog.ListProvincesAsync(true, Arg.Any<CancellationToken>())
            .Returns(new[] { Province("19", "Tỉnh Thái Nguyên", "Thái Nguyên", sortOrder: 8) });

        var useCase = new ListAddressProvincesUseCase(_catalog);
        var result = await useCase.ExecuteAsync(new ListAddressProvincesQuery(OnlyListingSupported: true));

        Assert.That(result, Has.Count.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(result[0].ProvinceId, Is.EqualTo("19"));
            Assert.That(result[0].Name, Is.EqualTo("Tỉnh Thái Nguyên"));
            Assert.That(result[0].ShortName, Is.EqualTo("Thái Nguyên"));
            Assert.That(result[0].UnitType, Is.EqualTo("Province"));
            Assert.That(result[0].IsActive, Is.True);
            Assert.That(result[0].IsListingSupported, Is.True);
            Assert.That(result[0].SortOrder, Is.EqualTo(8));
        });

        await _catalog.Received(1).ListProvincesAsync(true, Arg.Any<CancellationToken>());
    }

    // ----------------------------------------------------------------- wards

    [Test]
    public async Task ListWards_BlankProvinceId_ThrowsValidationFailed()
    {
        var useCase = new ListAddressWardsUseCase(_catalog);

        var exception = Assert.ThrowsAsync<DomainValidationException>(
            async () => await useCase.ExecuteAsync(new ListAddressWardsQuery("   ")));

        Assert.That(exception!.ErrorCode, Is.EqualTo("VALIDATION_FAILED"));
        await _catalog.DidNotReceiveWithAnyArgs().GetProvinceByIdAsync(default!, default);
    }

    [Test]
    public async Task ListWards_MissingProvince_ThrowsInvalidAddressSelection()
    {
        _catalog.GetProvinceByIdAsync("99", Arg.Any<CancellationToken>()).Returns((AddressProvince?)null);

        var useCase = new ListAddressWardsUseCase(_catalog);

        var exception = Assert.ThrowsAsync<DomainValidationException>(
            async () => await useCase.ExecuteAsync(new ListAddressWardsQuery("99")));

        Assert.That(exception!.ErrorCode, Is.EqualTo("INVALID_ADDRESS_SELECTION"));
        await _catalog.DidNotReceiveWithAnyArgs().ListWardsByProvinceAsync(default!, default);
    }

    [Test]
    public async Task ListWards_InactiveProvince_ThrowsInvalidAddressSelection()
    {
        _catalog.GetProvinceByIdAsync("19", Arg.Any<CancellationToken>())
            .Returns(Province("19", "Tỉnh Thái Nguyên", "Thái Nguyên", isActive: false));

        var useCase = new ListAddressWardsUseCase(_catalog);

        var exception = Assert.ThrowsAsync<DomainValidationException>(
            async () => await useCase.ExecuteAsync(new ListAddressWardsQuery("19")));

        Assert.That(exception!.ErrorCode, Is.EqualTo("INVALID_ADDRESS_SELECTION"));
        await _catalog.DidNotReceiveWithAnyArgs().ListWardsByProvinceAsync(default!, default);
    }

    [Test]
    public async Task ListWards_ValidProvince_ReturnsMappedOrderedList()
    {
        _catalog.GetProvinceByIdAsync("19", Arg.Any<CancellationToken>())
            .Returns(Province("19", "Tỉnh Thái Nguyên", "Thái Nguyên"));
        _catalog.ListWardsByProvinceAsync("19", Arg.Any<CancellationToken>())
            .Returns(new[]
            {
                Ward("05455", "Phường Quyết Thắng", sortOrder: 1),
                Ward("05458", "Phường Đồng Quang", sortOrder: 2)
            });

        var useCase = new ListAddressWardsUseCase(_catalog);
        var result = await useCase.ExecuteAsync(new ListAddressWardsQuery("19"));

        Assert.Multiple(() =>
        {
            Assert.That(result.Select(ward => ward.WardId), Is.EqualTo(new[] { "05455", "05458" }));
            Assert.That(result[0].ProvinceId, Is.EqualTo("19"));
            Assert.That(result[0].Name, Is.EqualTo("Phường Quyết Thắng"));
            Assert.That(result[0].UnitType, Is.EqualTo("Ward"));
            Assert.That(result[0].IsActive, Is.True);
            Assert.That(result[0].SortOrder, Is.EqualTo(1));
        });

        await _catalog.Received(1).ListWardsByProvinceAsync("19", Arg.Any<CancellationToken>());
    }

    // ----------------------------------------------------------------- hamlets

    [Test]
    public async Task ListHamlets_BlankWardId_ThrowsValidationFailed()
    {
        var useCase = new ListAddressHamletsUseCase(_catalog);

        var exception = Assert.ThrowsAsync<DomainValidationException>(
            async () => await useCase.ExecuteAsync(new ListAddressHamletsQuery(" ")));

        Assert.That(exception!.ErrorCode, Is.EqualTo("VALIDATION_FAILED"));
        await _catalog.DidNotReceiveWithAnyArgs().GetWardByIdAsync(default!, default);
    }

    [Test]
    public async Task ListHamlets_UndefinedKind_ThrowsValidationFailedWithoutLookups()
    {
        var useCase = new ListAddressHamletsUseCase(_catalog);

        var exception = Assert.ThrowsAsync<DomainValidationException>(
            async () => await useCase.ExecuteAsync(new ListAddressHamletsQuery("05455", (AddressSubdivisionKind)99)));

        Assert.That(exception!.ErrorCode, Is.EqualTo("VALIDATION_FAILED"));
        await _catalog.DidNotReceiveWithAnyArgs().GetWardByIdAsync(default!, default);
        await _catalog.DidNotReceiveWithAnyArgs().ListHamletsByWardAsync(default!, default, default);
    }

    [Test]
    public async Task ListHamlets_MissingWard_ThrowsInvalidAddressSelection()
    {
        _catalog.GetWardByIdAsync("05455", Arg.Any<CancellationToken>()).Returns((AddressWard?)null);

        var useCase = new ListAddressHamletsUseCase(_catalog);

        var exception = Assert.ThrowsAsync<DomainValidationException>(
            async () => await useCase.ExecuteAsync(new ListAddressHamletsQuery("05455")));

        Assert.That(exception!.ErrorCode, Is.EqualTo("INVALID_ADDRESS_SELECTION"));
    }

    [Test]
    public async Task ListHamlets_InactiveWard_ThrowsInvalidAddressSelection()
    {
        _catalog.GetWardByIdAsync("05455", Arg.Any<CancellationToken>())
            .Returns(Ward("05455", "Phường Quyết Thắng", isActive: false));

        var useCase = new ListAddressHamletsUseCase(_catalog);

        var exception = Assert.ThrowsAsync<DomainValidationException>(
            async () => await useCase.ExecuteAsync(new ListAddressHamletsQuery("05455")));

        Assert.That(exception!.ErrorCode, Is.EqualTo("INVALID_ADDRESS_SELECTION"));
    }

    [Test]
    public async Task ListHamlets_WardUnderInactiveProvince_ThrowsInvalidAddressSelection()
    {
        _catalog.GetWardByIdAsync("05455", Arg.Any<CancellationToken>())
            .Returns(Ward("05455", "Phường Quyết Thắng"));
        _catalog.GetProvinceByIdAsync("19", Arg.Any<CancellationToken>())
            .Returns(Province("19", "Tỉnh Thái Nguyên", "Thái Nguyên", isActive: false));

        var useCase = new ListAddressHamletsUseCase(_catalog);

        var exception = Assert.ThrowsAsync<DomainValidationException>(
            async () => await useCase.ExecuteAsync(new ListAddressHamletsQuery("05455")));

        Assert.That(exception!.ErrorCode, Is.EqualTo("INVALID_ADDRESS_SELECTION"));
        await _catalog.DidNotReceiveWithAnyArgs().ListHamletsByWardAsync(default!, default, default);
    }

    [Test]
    public async Task ListHamlets_ValidWard_ReturnsMappedList()
    {
        _catalog.GetWardByIdAsync("05455", Arg.Any<CancellationToken>())
            .Returns(Ward("05455", "Phường Quyết Thắng"));
        _catalog.GetProvinceByIdAsync("19", Arg.Any<CancellationToken>())
            .Returns(Province("19", "Tỉnh Thái Nguyên", "Thái Nguyên"));
        _catalog.ListHamletsByWardAsync("05455", AddressSubdivisionKind.Street, Arg.Any<CancellationToken>())
            .Returns(new[]
            {
                Hamlet("05455-STR-Z115", "Đường Z115", AddressSubdivisionKind.Street, sortOrder: 1)
            });

        var useCase = new ListAddressHamletsUseCase(_catalog);
        var result = await useCase.ExecuteAsync(
            new ListAddressHamletsQuery("05455", AddressSubdivisionKind.Street));

        Assert.That(result, Has.Count.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(result[0].HamletId, Is.EqualTo("05455-STR-Z115"));
            Assert.That(result[0].WardId, Is.EqualTo("05455"));
            Assert.That(result[0].Name, Is.EqualTo("Đường Z115"));
            Assert.That(result[0].Kind, Is.EqualTo(AddressSubdivisionKind.Street));
            Assert.That(result[0].IsActive, Is.True);
            Assert.That(result[0].SortOrder, Is.EqualTo(1));
        });

        await _catalog.Received(1).ListHamletsByWardAsync(
            "05455", AddressSubdivisionKind.Street, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ListHamlets_WardWithoutHamlets_ReturnsEmptyList()
    {
        _catalog.GetWardByIdAsync("05455", Arg.Any<CancellationToken>())
            .Returns(Ward("05455", "Phường Quyết Thắng"));
        _catalog.GetProvinceByIdAsync("19", Arg.Any<CancellationToken>())
            .Returns(Province("19", "Tỉnh Thái Nguyên", "Thái Nguyên"));
        _catalog.ListHamletsByWardAsync("05455", null, Arg.Any<CancellationToken>())
            .Returns(Array.Empty<AddressHamlet>());

        var useCase = new ListAddressHamletsUseCase(_catalog);
        var result = await useCase.ExecuteAsync(new ListAddressHamletsQuery("05455"));

        Assert.That(result, Is.Empty);
    }

    // ----------------------------------------------------------------- catalog version

    [Test]
    public async Task GetCatalogVersion_ReturnsRepositoryResult()
    {
        var expected = new AddressCatalogVersionDto(
            Version: "2025.07-QD19-v1",
            EffectiveDate: new DateOnly(2025, 7, 1),
            Source: "QD 19/2025/QD-TTg",
            ProvinceCount: 34,
            WardCount: 92,
            HamletCount: 13);
        _catalog.GetCatalogVersionAsync(Arg.Any<CancellationToken>()).Returns(expected);

        var useCase = new GetAddressCatalogVersionUseCase(_catalog);
        var result = await useCase.ExecuteAsync();

        Assert.That(result, Is.EqualTo(expected));
    }

    // ----------------------------------------------------------------- helpers

    private static AddressProvince Province(
        string id,
        string nameVi,
        string shortNameVi,
        bool isActive = true,
        bool isListingSupported = true,
        int sortOrder = 1) =>
        new(id, nameVi, shortNameVi, "Province", isActive, isListingSupported, sortOrder);

    private static AddressWard Ward(
        string id,
        string nameVi,
        bool isActive = true,
        int sortOrder = 1) =>
        new(id, "19", nameVi, "Ward", isActive, sortOrder);

    private static AddressHamlet Hamlet(
        string id,
        string nameVi,
        AddressSubdivisionKind kind,
        bool isActive = true,
        int sortOrder = 1) =>
        new(id, "05455", nameVi, kind, isActive, sortOrder);
}
