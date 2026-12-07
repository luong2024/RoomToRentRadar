using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadar.PageModels;

public partial class RoleSelectionPageModel : ObservableObject
{
    private readonly INavigationService _navigation;

    public RoleSelectionPageModel(INavigationService navigation)
    {
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        _ = new WeakLocalizationSubscription<RoleSelectionPageModel>(this, static vm => vm.OnLocalizationChanged());
    }

    [ObservableProperty]
    public partial string SelectedRole { get; set; } = "Student";

    [ObservableProperty]
    public partial bool IsStudentSelected { get; set; } = true;

    [ObservableProperty]
    public partial bool IsLandlordSelected { get; set; } = false;

    // Localized UI labels (US15 / T13.9)
    public string HeaderTitleText => AppResources.GetString("Auth_RoleSelect_Header");
    public string TitleText => AppResources.GetString("Auth_RoleSelect_Title");
    public string SubtitleText => AppResources.GetString("Auth_RoleSelect_Subtitle");
    public string StudentBadgeText => AppResources.GetString("Auth_RoleSelect_StudentBadge");
    public string StudentTitleText => AppResources.GetString("Auth_RoleSelect_StudentTitle");
    public string StudentDescText => AppResources.GetString("Auth_RoleSelect_StudentDesc");
    public string StudentFeat1Text => AppResources.GetString("Auth_RoleSelect_StudentFeat1");
    public string StudentFeat2Text => AppResources.GetString("Auth_RoleSelect_StudentFeat2");
    public string StudentFeat3Text => AppResources.GetString("Auth_RoleSelect_StudentFeat3");
    public string StudentFeat4Text => AppResources.GetString("Auth_RoleSelect_StudentFeat4");
    public string LandlordBadgeText => AppResources.GetString("Auth_RoleSelect_LandlordBadge");
    public string LandlordTitleText => AppResources.GetString("Auth_RoleSelect_LandlordTitle");
    public string LandlordDescText => AppResources.GetString("Auth_RoleSelect_LandlordDesc");
    public string LandlordFeat1Text => AppResources.GetString("Auth_RoleSelect_LandlordFeat1");
    public string LandlordFeat2Text => AppResources.GetString("Auth_RoleSelect_LandlordFeat2");
    public string LandlordFeat3Text => AppResources.GetString("Auth_RoleSelect_LandlordFeat3");
    public string LandlordFeat4Text => AppResources.GetString("Auth_RoleSelect_LandlordFeat4");
    public string ContinueText => AppResources.GetString("Auth_RoleSelect_Continue");
    public string SignInText => AppResources.GetString("Auth_RoleSelect_SignIn");

    private void OnLocalizationChanged()
    {
        OnPropertyChanged(nameof(HeaderTitleText));
        OnPropertyChanged(nameof(TitleText));
        OnPropertyChanged(nameof(SubtitleText));
        OnPropertyChanged(nameof(StudentBadgeText));
        OnPropertyChanged(nameof(StudentTitleText));
        OnPropertyChanged(nameof(StudentDescText));
        OnPropertyChanged(nameof(StudentFeat1Text));
        OnPropertyChanged(nameof(StudentFeat2Text));
        OnPropertyChanged(nameof(StudentFeat3Text));
        OnPropertyChanged(nameof(StudentFeat4Text));
        OnPropertyChanged(nameof(LandlordBadgeText));
        OnPropertyChanged(nameof(LandlordTitleText));
        OnPropertyChanged(nameof(LandlordDescText));
        OnPropertyChanged(nameof(LandlordFeat1Text));
        OnPropertyChanged(nameof(LandlordFeat2Text));
        OnPropertyChanged(nameof(LandlordFeat3Text));
        OnPropertyChanged(nameof(LandlordFeat4Text));
        OnPropertyChanged(nameof(ContinueText));
        OnPropertyChanged(nameof(SignInText));
    }

    [RelayCommand]
    private void SelectStudent()
    {
        SelectedRole = "Student";
        IsStudentSelected = true;
        IsLandlordSelected = false;
    }

    [RelayCommand]
    private void SelectLandlord()
    {
        SelectedRole = "Landlord";
        IsStudentSelected = false;
        IsLandlordSelected = true;
    }

    [RelayCommand]
    private async Task ContinueAsync()
    {
        await _navigation.GoToAsync(AppRoutes.Register, new Dictionary<string, object> { ["role"] = SelectedRole });
    }

    [RelayCommand]
    private async Task NavigateToLoginAsync()
    {
        await _navigation.GoToAsync("//" + AppRoutes.Login);
    }
}
