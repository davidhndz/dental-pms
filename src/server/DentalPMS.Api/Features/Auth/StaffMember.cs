namespace DentalPMS.Api.Features.Auth;

public sealed class StaffMember
{
    public Guid Id { get; init; }
    public Guid IdentityUserId { get; init; }
    public Guid ResourceId { get; init; }
    public required string Name { get; init; }
    public bool Active { get; private set; } = true;

    public void Deactivate()
    {
        Active = false;
    }
}
