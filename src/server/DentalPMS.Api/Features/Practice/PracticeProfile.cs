using DentalPMS.Api.Shared;

namespace DentalPMS.Api.Features.Practice;

public sealed class PracticeProfile : VersionedRecord
{
    public const int SingletonId = 1;
    public int Id { get; init; } = SingletonId;
    public required string Name { get; set; }
    public required string Timezone { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
}
