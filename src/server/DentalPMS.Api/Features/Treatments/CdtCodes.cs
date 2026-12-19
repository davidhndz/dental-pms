using System.Text.RegularExpressions;
using DentalPMS.Api.Features.Clinical;

namespace DentalPMS.Api.Features.Treatments;

/// <summary>
/// Procedure codes. A CDT code is a D followed by four digits. Work with no CDT code, such as an appliance delivery
/// visit, uses a short in-house code instead. Some CDT codes come in families where the tooth and surfaces decide the
/// exact code, so the practice lists one procedure and the system picks the code.
/// </summary>
public static partial class CdtCodes
{
    private static readonly string[] AnteriorComposite = ["D2330", "D2331", "D2332", "D2335"];
    private static readonly string[] PosteriorComposite = ["D2391", "D2392", "D2393", "D2394"];
    private static readonly string[] Amalgam = ["D2140", "D2150", "D2160", "D2161"];

    public static bool IsCdt(string code) => CdtPattern().IsMatch(code);

    /// <summary>A CDT code, or an in-house code of 2 to 12 letters, digits and dashes that does not look like CDT.</summary>
    public static bool Valid(string code) =>
        IsCdt(code) || (InHousePattern().IsMatch(code) && !LooksLikeCdt().IsMatch(code));

    /// <summary>The exact code for this tooth and these surfaces, for codes that belong to a family; otherwise the code.</summary>
    public static string Resolve(string code, int? tooth, IReadOnlyCollection<ToothSurface> surfaces)
    {
        var count = Math.Clamp(surfaces.Count, 1, 4);
        if (AnteriorComposite.Contains(code) || PosteriorComposite.Contains(code))
        {
            var anterior = tooth is int number ? ToothNotation.Anterior(number) : AnteriorComposite.Contains(code);
            return (anterior ? AnteriorComposite : PosteriorComposite)[count - 1];
        }

        return Amalgam.Contains(code) ? Amalgam[count - 1] : code;
    }

    /// <summary>A plain description for the codes the system picks itself, such as "2 surfaces, posterior".</summary>
    public static string? Detail(string code)
    {
        var anterior = Array.IndexOf(AnteriorComposite, code);
        if (anterior >= 0) return $"{Surfaces(anterior)}, anterior";
        var posterior = Array.IndexOf(PosteriorComposite, code);
        if (posterior >= 0) return $"{Surfaces(posterior)}, posterior";
        var amalgam = Array.IndexOf(Amalgam, code);
        return amalgam >= 0 ? Surfaces(amalgam) : null;
    }

    private static string Surfaces(int index) => index switch
    {
        0 => "1 surface",
        3 => "4 or more surfaces",
        _ => $"{index + 1} surfaces"
    };

    [GeneratedRegex("^D[0-9]{4}$")]
    private static partial Regex CdtPattern();

    [GeneratedRegex("^[A-Z][A-Z0-9-]{1,11}$")]
    private static partial Regex InHousePattern();

    [GeneratedRegex("^D[0-9]")]
    private static partial Regex LooksLikeCdt();
}
