namespace DentalPMS.Api.Features.Clinical;

/// <summary>
/// Universal tooth numbering. Permanent teeth are 1 to 32. Primary teeth are the letters A to T, stored as 101 to 120,
/// so every tooth is still one number in every table.
/// </summary>
internal static class ToothNotation
{
    public const int PrimaryOffset = 100;

    /// <summary>The SQL check every tooth number column shares.</summary>
    public const string ColumnCheck = "tooth_number BETWEEN 1 AND 32 OR tooth_number BETWEEN 101 AND 120";

    public static bool ValidNumber(int number) => number is >= 1 and <= 32 or >= 101 and <= 120;

    public static bool Primary(int number) => number is >= 101 and <= 120;

    public static bool Upper(int number) => number is >= 1 and <= 16 or >= 101 and <= 110;

    /// <summary>"19" for a permanent tooth, "K" for a primary one.</summary>
    public static string Label(int number) =>
        Primary(number) ? ((char)('A' + number - 101)).ToString() : number.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Front teeth have an incisal edge instead of an occlusal surface.</summary>
    public static bool Anterior(int number) =>
        number is >= 6 and <= 11 or >= 22 and <= 27 or >= 103 and <= 108 or >= 113 and <= 118;

    /// <summary>Conditions that cover the whole tooth, so they take no surfaces.</summary>
    public static bool WholeTooth(ToothCondition? condition) =>
        condition is ToothCondition.Crown or ToothCondition.Missing or ToothCondition.Implant or ToothCondition.RootCanal;

    public static bool ValidSurfaces(int? number, ToothSurface[] surfaces)
    {
        if (surfaces.Length == 0)
        {
            return true;
        }

        if (number is null || surfaces.Length > 5 || surfaces.Distinct().Count() != surfaces.Length ||
            surfaces.Any(surface => !Enum.IsDefined(surface)))
        {
            return false;
        }

        return !surfaces.Contains(Anterior(number.Value) ? ToothSurface.Occlusal : ToothSurface.Incisal);
    }
}
