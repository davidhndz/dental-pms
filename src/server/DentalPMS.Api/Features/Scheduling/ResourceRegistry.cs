using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Scheduling;

public sealed class ResourceRegistry(PmsDbContext database)
{
    public SchedulableResource Create(string type, bool active = true)
    {
        var resource = new SchedulableResource { Id = Guid.NewGuid(), Type = type, Active = active };
        database.Resources.Add(resource);
        return resource;
    }

    public Task LockAsync(Guid resourceId, CancellationToken cancellationToken)
    {
        return database.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT id FROM schedulable_resource WHERE id = {resourceId} FOR UPDATE", cancellationToken);
    }
}
