using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application
{
    /// <summary>
    /// Canonical address values produced by <c>ListingAddressResolver</c> (BR-ADDR-03) and consumed by
    /// create/update listing. It lives in the parent namespace (like <see cref="PhotoFileDeleteFailure"/>)
    /// because the <c>UseCases</c> namespaces are reserved for single-method use-case classes.
    /// </summary>
    internal sealed record ResolvedListingAddress(
        string AddressLine,
        string Ward,
        string District,
        string? ProvinceId,
        string? ProvinceName,
        string? WardId,
        string? WardName,
        string? HamletId,
        string? HamletName,
        string? StreetName);
}

namespace RoomToRentRadar.Application.UseCases.Landlord
{
    /// <summary>
    /// Single source of truth for the BR-ADDR-03 zero-trust address rules shared by create and update:
    /// when any catalog id is supplied, province and ward become mandatory, records must exist and be
    /// active, the hierarchy must match and the canonical names replace the client-sent display names
    /// (the legacy district label becomes the province name). Without any catalog id the legacy
    /// AddressLine/Ward/District mode stays valid (BR-ADDR-04).
    /// </summary>
    internal static class ListingAddressResolver
    {
        public static async Task<ResolvedListingAddress> ResolveAsync(
            AddressDto address,
            IAddressCatalogRepository catalogRepository,
            CancellationToken ct)
        {
            ArgumentNullException.ThrowIfNull(address);
            ArgumentNullException.ThrowIfNull(catalogRepository);

            var provinceId = Normalize(address.ProvinceId);
            var wardId = Normalize(address.WardId);
            var hamletId = Normalize(address.HamletId);

            // BR-ADDR-04: legacy mode, all three ids absent, no catalog lookup at all.
            if (provinceId is null && wardId is null && hamletId is null)
            {
                return new ResolvedListingAddress(
                    AddressLine: address.AddressLine,
                    Ward: address.Ward,
                    District: address.District,
                    ProvinceId: null,
                    ProvinceName: null,
                    WardId: null,
                    WardName: null,
                    HamletId: null,
                    HamletName: null,
                    StreetName: address.StreetName);
            }

            // BR-ADDR-03: as soon as any catalog id is supplied, province + ward are mandatory.
            if (provinceId is null || wardId is null)
            {
                throw new DomainValidationException(
                    "Province and ward are required when a catalog address is supplied.",
                    ProblemCodes.InvalidAddressSelection);
            }

            var province = await catalogRepository
                .GetProvinceByIdAsync(provinceId, ct)
                .ConfigureAwait(false);
            if (province is null || !province.IsActive)
            {
                throw new DomainValidationException(
                    "The selected province is not valid.",
                    ProblemCodes.InvalidAddressSelection);
            }

            // BR-ADDR-02: only listing-supported provinces may be used by create/update.
            if (!province.IsListingSupported)
            {
                throw new DomainValidationException(
                    "Listings are not supported in the selected province.",
                    ProblemCodes.UnsupportedListingProvince);
            }

            var ward = await catalogRepository
                .GetWardByIdAsync(wardId, ct)
                .ConfigureAwait(false);
            if (ward is null ||
                !ward.IsActive ||
                !string.Equals(ward.ProvinceId, provinceId, StringComparison.Ordinal))
            {
                throw new DomainValidationException(
                    "The selected ward is not valid for the selected province.",
                    ProblemCodes.InvalidAddressSelection);
            }

            AddressHamlet? hamlet = null;
            if (hamletId is not null)
            {
                hamlet = await catalogRepository
                    .GetHamletByIdAsync(hamletId, ct)
                    .ConfigureAwait(false);
                if (hamlet is null ||
                    !hamlet.IsActive ||
                    !string.Equals(hamlet.WardId, wardId, StringComparison.Ordinal))
                {
                    throw new DomainValidationException(
                        "The selected hamlet is not valid for the selected ward.",
                        ProblemCodes.InvalidAddressSelection);
                }
            }

            // BR-ADDR-03: canonical display names replace client values; the two-level catalog has no
            // district level, so the legacy district label always becomes the province name. A
            // whitespace-only street name is passed through untouched so Room rejects it instead of
            // silently dropping it.
            return new ResolvedListingAddress(
                AddressLine: address.AddressLine,
                Ward: ward.NameVi,
                District: province.NameVi,
                ProvinceId: provinceId,
                ProvinceName: province.NameVi,
                WardId: wardId,
                WardName: ward.NameVi,
                HamletId: hamletId,
                HamletName: hamlet?.NameVi,
                StreetName: address.StreetName);
        }

        private static string? Normalize(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
