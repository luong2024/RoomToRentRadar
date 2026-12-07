using System;
using System.Collections.Generic;

namespace RoomToRentRadar.Models
{
    public class RoomFilterCriteria
    {
        public string SearchQuery { get; set; } = string.Empty;
        public double MaxPriceVnd { get; set; } = 6_000_000;
        public double MinAreaSqm { get; set; } = 0;
        public double MaxDistanceIctuKm { get; set; } = 10.0;
        public string RoomType { get; set; } = "Tất cả";
        public string IctuApprovalFilter { get; set; } = "ALL"; // ALL | APPROVED | PENDING
        public string VacancyFilter { get; set; } = "ALL";      // ALL | AVAILABLE | FULL
        public HashSet<string> Amenities { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public RoomFilterCriteria Clone()
        {
            return new RoomFilterCriteria
            {
                SearchQuery = SearchQuery,
                MaxPriceVnd = MaxPriceVnd,
                MinAreaSqm = MinAreaSqm,
                MaxDistanceIctuKm = MaxDistanceIctuKm,
                RoomType = RoomType,
                IctuApprovalFilter = IctuApprovalFilter,
                VacancyFilter = VacancyFilter,
                Amenities = new HashSet<string>(Amenities, StringComparer.OrdinalIgnoreCase)
            };
        }
    }
}