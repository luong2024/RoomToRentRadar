using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace RoomToRentRadar.Features.Reports
{
    /// <summary>
    /// US13 / T13.2: report dialog (route "report-listing?roomId={id}").
    /// AC2: pick a reason (scam, wrong price, already rented) and add a note.
    /// AC3: after a successful send the dialog shows a confirmation.
    /// </summary>
    [QueryProperty(nameof(RoomId), "roomId")]
    public partial class ReportListingPageModel : ObservableObject
    {
        private readonly IListingReportRepository _reports;
        private readonly IAuthService _auth;
        private readonly ILogger<ReportListingPageModel> _logger;

        public ReportListingPageModel(
            IListingReportRepository reports, IAuthService auth, ILogger<ReportListingPageModel> logger)
        {
            _reports = reports;
            _auth = auth;
            _logger = logger;
        }

        public int MaxNoteLength => ReportForm.MaxNoteLength;

        [ObservableProperty]
        public partial int RoomId { get; set; }

        [ObservableProperty]
        public partial string? SelectedReason { get; set; }

        [ObservableProperty]
        public partial string Note { get; set; } = string.Empty;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanSubmit))]
        public partial bool IsBusy { get; set; }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasError))]
        public partial string ErrorMessage { get; set; } = string.Empty;

        public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

        /// <summary>AC3: true after the API accepted the report; the page then shows the confirmation.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanSubmit), nameof(ShowForm))]
        public partial bool IsSubmitted { get; set; }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(NeedsSignIn), nameof(CanSubmit))]
        public partial bool IsSignedIn { get; set; }

        public bool NeedsSignIn => !IsSignedIn && !IsSubmitted;

        public bool ShowForm => !IsSubmitted;

        public bool CanSubmit => !IsBusy && !IsSubmitted && IsSignedIn;

        /// <summary>Called by the page when it appears (the user may have signed in meanwhile).</summary>
        [RelayCommand]
        private void Refresh() => IsSignedIn = _auth.IsSignedIn;

        [RelayCommand]
        private async Task SubmitAsync()
        {
            if (!CanSubmit)
            {
                return;
            }

            if (ReportForm.Validate(RoomId, SelectedReason, Note) is { } problem)
            {
                ErrorMessage = problem;
                return;
            }

            try
            {
                IsBusy = true;
                ErrorMessage = string.Empty;
                await _reports.SubmitReportAsync(new ListingReport
                {
                    RoomId = RoomId,
                    Reason = SelectedReason!,
                    Note = Note.Trim(),
                });
                IsSubmitted = true;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                _logger.LogWarning(ex, "Could not send the report for room {RoomId}.", RoomId);
                ErrorMessage = ex is HttpRequestException ? ex.Message : "Không gửi được báo cáo, hãy thử lại.";
                if (ex is HttpRequestException { StatusCode: System.Net.HttpStatusCode.Unauthorized })
                {
                    IsSignedIn = false; // the session expired
                }
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        private Task SignInAsync() => Shell.Current.GoToAsync(Constants.Routes.Login);

        [RelayCommand]
        private Task CloseAsync() => Shell.Current.GoToAsync("..");
    }
}
