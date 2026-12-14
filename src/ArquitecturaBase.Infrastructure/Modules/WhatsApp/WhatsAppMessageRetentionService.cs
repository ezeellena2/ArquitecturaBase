using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp;

/// <summary>
/// La retención de los mensajes de WhatsApp (sección 6.5 del spec y "Cuánto tiempo los guardamos" de la política de
/// privacidad): a los mensajes, entrantes y salientes, de más de los días de Configuración › WhatsApp (RC3-A, leídos en cada
/// corrida) les borra el texto. La fila queda con su fecha, su dirección, su tipo, su estado, el botón que se tocó y cuándo lo
/// procesó el bot; los contactos no se tocan. Corre todos los días desde Hangfire (<see cref="WhatsAppMessageRetentionJob"/>,
/// ADR 0039, MW6), esté WhatsApp prendido o no.
/// </summary>
internal sealed partial class WhatsAppMessageRetentionService : IDisposable
{
    private readonly IServiceScopeFactory scopeFactory;
    private readonly TimeProvider timeProvider;
    private readonly ILogger<WhatsAppMessageRetentionService> logger;

    public WhatsAppMessageRetentionService(
        IServiceScopeFactory scopeFactory,
        TimeProvider timeProvider,
        ILogger<WhatsAppMessageRetentionService> logger)
    {
        this.scopeFactory = scopeFactory;
        this.timeProvider = timeProvider;
        this.logger = logger;
    }

    internal WhatsAppMessageRetentionService(
        IServiceScopeFactory scopeFactory,
        IOptions<WhatsAppMessageRetentionOptions> _,
        TimeProvider timeProvider,
        ILogger<WhatsAppMessageRetentionService> logger)
        : this(scopeFactory, timeProvider, logger)
    {
    }

    /// <summary>
    /// Una corrida: vacía el texto de los mensajes vencidos y devuelve cuántos vació. Deja afuera los que ya no tienen
    /// texto, así que correrla otra vez no cambia nada, y dos instancias a la vez tampoco. La usan el job diario y los tests.
    /// </summary>
    public async Task<int> ClearExpiredTextsAsync(CancellationToken cancellationToken = default)
    {
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;

        int cleared;
        int retentionDays;
        await using (var scope = scopeFactory.CreateAsyncScope())
        {
            retentionDays = (await scope.ServiceProvider.GetRequiredService<IWhatsAppSettingsReader>().FindAsync(cancellationToken)).MessageRetentionDays;
            cleared = await scope.ServiceProvider.GetRequiredService<IWhatsAppMessageRetentionRepository>().ClearExpiredBodiesAsync(nowUtc.AddDays(-retentionDays), cancellationToken);
        }

        var assistant = 0;
        int batch;
        do
        {
            cancellationToken.ThrowIfCancellationRequested();
            await using var scope = scopeFactory.CreateAsyncScope();
            batch = (await scope.ServiceProvider.GetRequiredService<IWhatsAppAssistantContentRetentionService>().ClearAsync(cancellationToken)).Value;
            assistant += batch;
        }
        while (batch > 0);

        if (assistant > 0) LogAssistantCleared(logger, assistant);

        // AB-338 (CC-D8): a load whose time ran out empties its values even if the person never writes again; the notice goes only
        // when they do.
        var loads = 0;
        IReadOnlyList<Guid> contacts;
        do
        {
            cancellationToken.ThrowIfCancellationRequested();
            await using (var scope = scopeFactory.CreateAsyncScope())
                contacts = await scope.ServiceProvider.GetRequiredService<IWhatsAppConversationalLoadMaintenanceService>().ListExpiredAsync(cancellationToken);
            // One unit of work per conversation; a batch where none expired (each resumed in between) ends the run.
            batch = 0;
            foreach (var contactId in contacts)
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var expired = await scope.ServiceProvider.GetRequiredService<IWhatsAppConversationalLoadMaintenanceService>().ExpireAsync(contactId, cancellationToken);
                if (expired is { IsSuccess: true, Value: true }) batch++;
            }
            loads += batch;
        }
        while (batch > 0);

        if (loads > 0) LogLoadsExpired(logger, loads);

        LogCleared(logger, cleared > 0 ? LogLevel.Information : LogLevel.Debug, cleared, retentionDays);

        return cleared;
    }

    public void Dispose()
    {
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "The WhatsApp retention cleared expired assistant content from {Count} sessions")]
    private static partial void LogAssistantCleared(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "The WhatsApp retention expired {Count} conversational loads and emptied their values")]
    private static partial void LogLoadsExpired(ILogger logger, int count);

    // Solo cuántos y con qué plazo: nunca un texto, un número ni un id de mensaje. Sin nada que vaciar es una vuelta ociosa, en Debug (M1).
    [LoggerMessage(Message = "The WhatsApp message retention cleared the text of {Count} messages older than {RetentionDays} days")]
    private static partial void LogCleared(ILogger logger, LogLevel level, int count, int retentionDays);
}
