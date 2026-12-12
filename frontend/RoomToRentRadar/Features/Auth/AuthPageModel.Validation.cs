using CommunityToolkit.Mvvm.ComponentModel;

namespace RoomToRentRadar.Features.Auth;

public partial class AuthPageModel
{
    private static readonly string[] RegistrationFields =
    [
        "RegisterFullNameEntry", "RegisterPhoneEntry", "RegisterEmailEntry",
        "RegisterPasswordEntry", "RegisterConfirmPasswordEntry"
    ];

    private readonly HashSet<string> _touchedFields = [];
    private bool _registrationForm;

    [ObservableProperty] public partial string? FullNameError { get; set; }
    [ObservableProperty] public partial string? PhoneError { get; set; }
    [ObservableProperty] public partial string? EmailError { get; set; }
    [ObservableProperty] public partial string? PasswordError { get; set; }
    [ObservableProperty] public partial string? ConfirmPasswordError { get; set; }
    [ObservableProperty] public partial string? ConsentError { get; set; }
    [ObservableProperty] public partial bool AcceptTerms { get; set; }

    public bool HasPassword => !string.IsNullOrEmpty(Password);

    public double PasswordStrength
    {
        get
        {
            if (!HasPassword)
                return 0;

            var characterGroups = (Password.Any(char.IsLetter) ? 1 : 0)
                + (Password.Any(char.IsDigit) ? 1 : 0)
                + (Password.Any(character => !char.IsLetterOrDigit(character) && !char.IsWhiteSpace(character)) ? 1 : 0);

            if (Password.Length >= 12 && characterGroups >= 2)
                return 1;

            return Password.Length >= 8 && characterGroups >= 2 ? 0.6 : 0.25;
        }
    }

    public string PasswordStrengthText => $"{Copy.Strength} · {PasswordStrength switch
    {
        1 => Copy.Strong,
        0.6 => Copy.Fair,
        _ => Copy.Weak
    }}";

    internal void ValidateField(string automationId, bool registration)
    {
        const string suffix = "Entry";
        var prefix = registration ? "Register" : "Login";
        if (!automationId.StartsWith(prefix, StringComparison.Ordinal) ||
            !automationId.EndsWith(suffix, StringComparison.Ordinal))
            return;

        _registrationForm = registration;
        ValidateTouchedField(automationId[prefix.Length..^suffix.Length]);
    }

    private void ValidateTouchedField(string field)
    {
        _touchedFields.Add(field);
        switch (field)
        {
            case nameof(FullName):
                FullNameError = ValidateFullName();
                break;
            case nameof(Phone):
                PhoneError = ValidatePhone(NormalizePhone(Phone));
                break;
            case nameof(Email):
                EmailError = ValidateEmail();
                break;
            case nameof(Password):
                PasswordError = ValidatePassword(_registrationForm);
                break;
            case nameof(ConfirmPassword):
                ConfirmPasswordError = ValidateConfirmPassword();
                break;
        }
    }

    private void ValidateIfTouched(string field)
    {
        if (_touchedFields.Contains(field))
            ValidateTouchedField(field);
    }

    partial void OnFullNameChanged(string value) => ValidateIfTouched(nameof(FullName));
    partial void OnPhoneChanged(string value) => ValidateIfTouched(nameof(Phone));
    partial void OnEmailChanged(string value) => ValidateIfTouched(nameof(Email));
    partial void OnConfirmPasswordChanged(string value) => ValidateIfTouched(nameof(ConfirmPassword));

    partial void OnPasswordChanged(string value)
    {
        ValidateIfTouched(nameof(Password));
        ValidateIfTouched(nameof(ConfirmPassword));
    }

    partial void OnAcceptTermsChanged(bool value)
    {
        if (value)
            ConsentError = null;
    }
}
