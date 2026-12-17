using DentalPMS.Api.Shared;

namespace DentalPMS.Api.Features.Auth;

public sealed class StaffMember : VersionedRecord
{
    public Guid Id { get; init; }
    public Guid IdentityUserId { get; init; }
    public Guid ResourceId { get; init; }
    public required string Name { get; set; }
    public bool Active { get; set; } = true;

    public void Deactivate()
    {
        Active = false;
    }
}
