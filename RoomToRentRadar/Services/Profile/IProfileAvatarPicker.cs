namespace RoomToRentRadar.Services.Profile;

public interface IProfileAvatarPicker
{
    Task<FileResult?> PickAsync();
}

public sealed class ProfileAvatarPicker : IProfileAvatarPicker
{
    public Task<FileResult?> PickAsync() => FilePicker.Default.PickAsync(new PickOptions
    {
        PickerTitle = RoomToRentRadar.Core.Localization.LocalizationResourceManager.Instance["Profile_ChoosePhoto"],
        FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
        {
            [DevicePlatform.Android] = ["image/jpeg", "image/png"],
            [DevicePlatform.iOS] = ["public.jpeg", "public.png"],
            [DevicePlatform.WinUI] = [".jpg", ".jpeg", ".png"]
        })
    });
}
