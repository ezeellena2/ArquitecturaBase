using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Integrations;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.BusinessForms;

/// <summary>Configuración › Formularios (RC4-A) for a test: saved over today's values, and removed afterwards so the next test reads today's.</summary>
internal static class FormSettingsTestData
{
    public static Task SaveAsync(IServiceProvider services, CancellationToken ct, int maxFileSizeMiB = 25, int dailyRereadsPerAsker = 5,
        int similarDocumentsToSuggest = 3, int proposedExpiryDays = 90, int discardedRetentionDays = 90) =>
        SaveAsync(services.GetRequiredService<ApplicationDbContext>(), ct, maxFileSizeMiB, dailyRereadsPerAsker,
            similarDocumentsToSuggest, proposedExpiryDays, discardedRetentionDays, services.GetService<IFormSettingsCache>());

    public static async Task SaveAsync(ApplicationDbContext db, CancellationToken ct, int maxFileSizeMiB = 25, int dailyRereadsPerAsker = 5,
        int similarDocumentsToSuggest = 3, int proposedExpiryDays = 90, int discardedRetentionDays = 90, IFormSettingsCache? cache = null)
    {
        var stored = await db.Set<BusinessFormsSettings>().SingleOrDefaultAsync(ct);
        var settings = stored ?? BusinessFormsSettings.Create();
        if (settings.Update(settings.Revision, maxFileSizeMiB, dailyRereadsPerAsker, similarDocumentsToSuggest, proposedExpiryDays, discardedRetentionDays).IsFailure)
            throw new InvalidOperationException("The test forms settings are out of their ranges.");
        if (stored is null) db.Add(settings);
        await db.SaveChangesAsync(ct);
        if (cache is not null) await cache.InvalidateAsync(ct);
    }

    public static Task ResetAsync(IServiceProvider services, CancellationToken ct) =>
        ResetAsync(services.GetRequiredService<ApplicationDbContext>(), ct, services.GetService<IFormSettingsCache>());

    public static async Task ResetAsync(ApplicationDbContext db, CancellationToken ct, IFormSettingsCache? cache = null)
    {
        var stored = await db.Set<BusinessFormsSettings>().SingleOrDefaultAsync(ct);
        if (stored is not null)
        {
            db.Remove(stored);
            await db.SaveChangesAsync(ct);
        }

        if (cache is not null) await cache.InvalidateAsync(ct);
    }
}
