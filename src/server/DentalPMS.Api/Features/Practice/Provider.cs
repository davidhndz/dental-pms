using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Shared;

namespace DentalPMS.Api.Features.Practice;

public sealed class Provider : VersionedRecord
{
    public Guid Id { get; init; }
    public Guid StaffId { get; init; }
    public StaffMember Staff { get; init; } = null!;
    public required string DisplayName { get; set; }
    public bool Active { get; set; } = true;
}
