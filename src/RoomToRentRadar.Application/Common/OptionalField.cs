namespace RoomToRentRadar.Application.Common;

/// <summary>
/// Tracks whether a field was omitted from a request or explicitly supplied (including explicit null).
/// Default struct value represents an omitted field.
/// </summary>
public readonly record struct OptionalField<T>(bool IsSpecified, T? Value)
{
    public static OptionalField<T> Omitted => default;
    public static OptionalField<T> ExplicitNull => new(true, default);
    public static OptionalField<T> FromValue(T? value) => new(true, value);
}
