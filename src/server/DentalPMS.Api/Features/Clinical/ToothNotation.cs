namespace DentalPMS.Api.Features.Clinical;

internal static class ToothNotation
{
    public static bool ValidNumber(int number) => number is >= 1 and <= 32;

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

        var anterior = number is >= 6 and <= 11 or >= 22 and <= 27;
        return !surfaces.Contains(anterior ? ToothSurface.Occlusal : ToothSurface.Incisal);
    }
}
