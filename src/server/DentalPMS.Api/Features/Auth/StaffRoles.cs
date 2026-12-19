using System.Security.Claims;

namespace DentalPMS.Api.Features.Auth;

public static class StaffRoles
{
    public const string Administrator = "Administrator";
    public const string FrontDesk = "FrontDesk";
    public const string ClinicalProvider = "ClinicalProvider";
    public const string Hygienist = "Hygienist";
    public const string Assistant = "Assistant";
    public const string OfficeManager = "OfficeManager";
    public const string Billing = "Billing";

    public static readonly string[] All = [Administrator, OfficeManager, FrontDesk, Billing, ClinicalProvider, Hygienist, Assistant];

    /// <summary>Roles that treat patients and can be a scheduled provider: dentists and hygienists.</summary>
    public static readonly string[] Treating = [ClinicalProvider, Hygienist];

    public static bool IsTreating(ClaimsPrincipal user) => Treating.Any(user.IsInRole);
}

/// <summary>
/// The permission matrix. Each permission is an authorization policy, and each role gets the permissions listed
/// here. The client reads the signed-in person's permissions from the session instead of checking role names.
/// </summary>
public static class Permissions
{
    public const string ManagePractice = "ManagePractice";
    public const string ClinicalRecords = "ClinicalRecords";
    public const string ManagePatientDemographics = "ManagePatientDemographics";
    public const string ManageAppointments = "ManageAppointments";
    public const string RecordPayments = "RecordPayments";
    public const string ViewReports = "ViewReports";
    public const string ViewAudit = "ViewAudit";

    public sealed record Permission(string Name, string Description, string[] Roles);

    public static readonly Permission[] Matrix =
    [
        new(ManagePractice, "Practice settings, staff accounts, fees, insurance plans and recall types",
            [StaffRoles.Administrator]),
        new(ClinicalRecords, "Read the chart, scans, notes and treatment plans (writing needs a provider designation)",
            [StaffRoles.ClinicalProvider, StaffRoles.Hygienist, StaffRoles.Assistant]),
        new(ManagePatientDemographics, "Patient details, medical alerts and insurance coverage",
            [StaffRoles.Administrator, StaffRoles.OfficeManager, StaffRoles.FrontDesk, StaffRoles.Billing,
                StaffRoles.ClinicalProvider, StaffRoles.Hygienist, StaffRoles.Assistant]),
        new(ManageAppointments, "The schedule, visits, recall and checkout",
            [StaffRoles.Administrator, StaffRoles.OfficeManager, StaffRoles.FrontDesk,
                StaffRoles.ClinicalProvider, StaffRoles.Hygienist, StaffRoles.Assistant]),
        new(RecordPayments, "Ledger, payments, adjustments, payment plans and statements",
            [StaffRoles.Administrator, StaffRoles.OfficeManager, StaffRoles.FrontDesk, StaffRoles.Billing]),
        new(ViewReports, "Practice financials and receivables on the dashboard",
            [StaffRoles.Administrator, StaffRoles.OfficeManager, StaffRoles.Billing]),
        new(ViewAudit, "The audit log of who read and changed patient records",
            [StaffRoles.Administrator, StaffRoles.OfficeManager])
    ];

    public static string[] For(IEnumerable<string> roles)
    {
        var held = roles.ToHashSet(StringComparer.Ordinal);
        return Matrix.Where(item => item.Roles.Any(held.Contains)).Select(item => item.Name).ToArray();
    }
}
