using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Migrations;
using ArquitecturaBase.Infrastructure.Persistence.Seed;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Seed;

internal sealed class FormCatalogReferenceBackfillSeeder(ApplicationDbContext dbContext) : IDatabaseSeedParticipant
{
    public async Task SeedAsync(CancellationToken cancellationToken) =>
        await dbContext.Database.ExecuteSqlRawAsync(FormCatalogReferenceSql.Backfill, cancellationToken);
}
