using DentalPMS.Api.Shared;

namespace DentalPMS.Api.Features.Practice;

public sealed class AppointmentType : VersionedRecord
{
    public Guid Id { get; init; }
    public required string Name { get; set; }
    public int DefaultDurationMinutes { get; set; }
    public bool Active { get; set; } = true;
}
