using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;

namespace RoomToRentRadar.Models
{
    public enum BookingPriorityStatus
    {
        PriorityConfirmed,
        Waitlist,
        Completed,
        Cancelled
    }

    public class PriorityBookingItem
    {
        public string BookingId { get; set; } = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        public string RoomId { get; set; } = string.Empty;
        public string RoomTitle { get; set; } = string.Empty;
        public string ApplicantName { get; set; } = string.Empty;
        public string PhoneNumber { get; set; } = string.Empty;
        public DateTime RegisteredAt { get; set; } = DateTime.Now;
        public DateTime PreferredSlot { get; set; } = DateTime.Now.AddDays(1);
        public int PriorityRank { get; set; } = 1;
        public BookingPriorityStatus Status { get; set; } = BookingPriorityStatus.PriorityConfirmed;

        public string PriorityBadgeText => $"Ưu tiên #{PriorityRank} • ĐK lúc {RegisteredAt:dd/MM HH:mm}";
    }

    public class InstallmentScheduleItem
    {
        public int InstallmentNumber { get; set; }
        public DateTime DueDate { get; set; }
        public decimal PrincipalAmountVnd { get; set; }
        public decimal InterestAmountVnd { get; set; }
        public decimal TotalDueVnd => PrincipalAmountVnd + InterestAmountVnd;
        public bool IsPaid { get; set; }
        public string QrPayload { get; set; } = string.Empty;

        public string TotalDueFormatted =>
            $"{TotalDueVnd.ToString("N0", CultureInfo.GetCultureInfo("vi-VN"))}đ";
    }

    public class PaymentPlanInfo
    {
        public string RoomId { get; set; } = string.Empty;
        public string BankCode { get; set; } = "MB";
        public string AccountNumber { get; set; } = "0987654321";
        public string AccountHolder { get; set; } = "CHU NHA ICTU";
        public decimal MonthlyRentVnd { get; set; }
        public decimal DepositVnd { get; set; }

        // Thanh toán tự động (Auto-Pay)
        public bool IsAutoPayEnabled { get; set; }
        public int AutoPayDayOfMonth { get; set; } = 5;
        public decimal AutoPayMonthlyLimitVnd { get; set; } = 5_000_000m;

        // Trả góp cho người thuê
        public bool IsInstallmentEnabled { get; set; } = true;
        public int InstallmentMonths { get; set; } = 3;
        public double AnnualInterestRatePercent { get; set; } = 0.0;
        public ObservableCollection<InstallmentScheduleItem> InstallmentSchedule { get; } = new();

        public string BuildQrContent(decimal amountVnd, string note)
        {
            string cleanNote = string.IsNullOrWhiteSpace(note) ? $"RTRR_{RoomId}" : note.Trim();
            return $"VIETQR|{BankCode}|{AccountNumber}|{AccountHolder}|{(long)Math.Round(amountVnd)}|{cleanNote}";
        }

        public void GenerateInstallmentSchedule(decimal totalAmountVnd, int months, double annualRatePercent, DateTime firstDueDate)
        {
            InstallmentSchedule.Clear();
            months = Math.Max(1, months);
            decimal totalWithInterest = totalAmountVnd * (1m + (decimal)(annualRatePercent / 100.0) * (months / 12m));
            decimal basePrincipal = Math.Floor(totalAmountVnd / months);
            decimal baseInterest = Math.Floor((totalWithInterest - totalAmountVnd) / months);

            decimal principalSum = 0m;
            decimal interestSum = 0m;

            for (int i = 1; i <= months; i++)
            {
                bool isLast = i == months;
                decimal p = isLast ? (totalAmountVnd - principalSum) : basePrincipal;
                decimal intr = isLast ? ((totalWithInterest - totalAmountVnd) - interestSum) : baseInterest;
                principalSum += p;
                interestSum += intr;

                DateTime due = firstDueDate.AddMonths(i - 1);
                InstallmentSchedule.Add(new InstallmentScheduleItem
                {
                    InstallmentNumber = i,
                    DueDate = due,
                    PrincipalAmountVnd = p,
                    InterestAmountVnd = intr,
                    IsPaid = false,
                    QrPayload = BuildQrContent(p + intr, $"TRAGOP_{RoomId}_K{i}")
                });
            }
        }
    }

    public static class PriorityBookingScheduler
    {
        public static List<PriorityBookingItem> AssignPriorityRanks(IEnumerable<PriorityBookingItem> bookings, int priorityCapacity = 3)
        {
            var ordered = bookings
                .OrderBy(b => b.RegisteredAt)
                .ThenBy(b => b.PreferredSlot)
                .ToList();

            for (int i = 0; i < ordered.Count; i++)
            {
                ordered[i].PriorityRank = i + 1;
                if (ordered[i].Status != BookingPriorityStatus.Cancelled && ordered[i].Status != BookingPriorityStatus.Completed)
                {
                    ordered[i].Status = i < priorityCapacity
                        ? BookingPriorityStatus.PriorityConfirmed
                        : BookingPriorityStatus.Waitlist;
                }
            }

            return ordered;
        }
    }
}