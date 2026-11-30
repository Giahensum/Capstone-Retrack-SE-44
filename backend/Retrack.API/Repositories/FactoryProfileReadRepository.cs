using Microsoft.EntityFrameworkCore;
using Retrack.API.Data;
using Retrack.API.Repositories.Interfaces;

namespace Retrack.API.Repositories;

public sealed class FactoryProfileReadRepository(AppDbContext db) : IFactoryProfileReadRepository
{
    public async Task<FactoryProfileSnapshot> GetAsync(Guid factoryId, CancellationToken ct)
    {
        var factory = await db.Factories.Include(x => x.Owner).AsNoTracking().SingleAsync(x => x.Id == factoryId, ct);
        return new FactoryProfileSnapshot(factory);
    }
}
