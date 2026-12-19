using DentalPMS.Api.Features.Clinical;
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
    /// <summary>Scheduled production the practice aims for each day, shown on the calendar. Null hides it.</summary>
    public decimal? DailyProductionGoal { get; set; }
    /// <summary>The conditions offered as one-tap flags on a tooth note, in the order the practice wants them.</summary>
    public ToothCondition[] ChartFlags { get; set; } = ChartFlagEndpoints.Defaults;
}
