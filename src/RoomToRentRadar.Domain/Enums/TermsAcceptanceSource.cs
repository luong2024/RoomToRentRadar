namespace RoomToRentRadar.Domain.Enums;

/// <summary>
/// Channel through which a user recorded acceptance of a legal document or age confirmation.
/// </summary>
public enum TermsAcceptanceSource
{
    LocalRegister = 1,
    GoogleRegister = 2,
    ReAcceptance = 3
}

public static class TermsAcceptanceSourceExtensions
{
    public const string LocalRegisterName = "LOCAL_REGISTER";
    public const string GoogleRegisterName = "GOOGLE_REGISTER";
    public const string ReAcceptanceName = "RE_ACCEPTANCE";

    public static string ToWireName(this TermsAcceptanceSource source) => source switch
    {
        TermsAcceptanceSource.LocalRegister => LocalRegisterName,
        TermsAcceptanceSource.GoogleRegister => GoogleRegisterName,
        TermsAcceptanceSource.ReAcceptance => ReAcceptanceName,
        _ => throw new ArgumentOutOfRangeException(nameof(source), source, "Unsupported terms acceptance source.")
    };

    public static TermsAcceptanceSource Parse(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("Terms acceptance source cannot be empty.", nameof(value));
        }

        return value.Trim().ToUpperInvariant() switch
        {
            LocalRegisterName => TermsAcceptanceSource.LocalRegister,
            GoogleRegisterName => TermsAcceptanceSource.GoogleRegister,
            ReAcceptanceName => TermsAcceptanceSource.ReAcceptance,
            _ => throw new ArgumentException($"Unsupported terms acceptance source '{value}'.", nameof(value))
        };
    }
}
