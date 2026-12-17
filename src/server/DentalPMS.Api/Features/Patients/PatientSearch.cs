using System.Globalization;
using System.Text;

namespace DentalPMS.Api.Features.Patients;

internal static class PatientSearch
{
    public static string Normalize(string value)
    {
        var text = value.Normalize(NormalizationForm.FormD);
        var searchable = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
            {
                searchable.Append(char.ToUpperInvariant(character));
            }
        }

        return string.Join(' ', searchable.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }
}
