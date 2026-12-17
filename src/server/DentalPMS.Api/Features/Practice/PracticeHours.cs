namespace DentalPMS.Api.Features.Practice;

public sealed class PracticeHours
{
    public Guid Id { get; init; }
    public int PracticeId { get; init; }
    public DayOfWeek DayOfWeek { get; init; }
    public TimeOnly LocalStart { get; init; }
    public TimeOnly LocalEnd { get; init; }
}
