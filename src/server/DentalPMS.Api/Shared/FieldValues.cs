using System.ComponentModel.DataAnnotations;

namespace DentalPMS.Api.Shared;

public static class FieldValues
{
    public static bool Required(string? value, int maximum)
    {
        return !string.IsNullOrWhiteSpace(value) && value.Trim().Length <= maximum;
    }

    public static bool Optional(string? value, int maximum)
    {
        return value is null || value.Trim().Length <= maximum;
    }

    public static string? TrimmedOrNull(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    public static bool Email(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ||
            (Optional(value, 254) && new EmailAddressAttribute().IsValid(value.Trim()));
    }
}
