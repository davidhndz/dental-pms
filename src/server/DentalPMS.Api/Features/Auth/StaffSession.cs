namespace DentalPMS.Api.Features.Auth;

public sealed record StaffSession(Guid StaffId, string Name, IReadOnlyList<string> Roles, IReadOnlyList<string> Permissions,
    bool MfaEnabled = false, string? Timezone = null);
