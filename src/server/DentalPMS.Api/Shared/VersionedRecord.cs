namespace DentalPMS.Api.Shared;

public abstract class VersionedRecord
{
    public Guid Version { get; private set; } = Guid.NewGuid();
    public Guid? CreatedById { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? UpdatedById { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public void Initialize(Guid? actorId, DateTimeOffset now)
    {
        CreatedById = actorId;
        CreatedAt = now;
        MarkChanged(actorId, now);
    }

    public void MarkChanged(Guid? actorId, DateTimeOffset now)
    {
        Version = Guid.NewGuid();
        UpdatedById = actorId;
        UpdatedAt = now;
    }
}
