using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;

/// <summary>
/// La salida a mano en los tests, que la tienen apagada en segundo plano (ADR 0039, MW2d): cada vuelta corre el procesador real para
/// el contacto que la cola de antes habría tomado (el envío en curso vencido primero; después la cabeza más vieja que puede salir, la
/// que no espera el ritmo de su persona antes y la respuesta antes que un aviso), como haría el aviso de ese contacto. Los tests que
/// prueban la vuelta de un contacto lo nombran con <see cref="ProcessContactAsync"/>.
/// </summary>
internal sealed class WhatsAppOutgoingDriver(IServiceProvider services)
{
    public async Task<bool> ProcessNextAsync(CancellationToken cancellationToken)
    {
        Guid? contactId;
        await using (var scope = services.CreateAsyncScope())
        {
            var nowUtc = scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
            contactId = await NextContactAsync(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>(), nowUtc, cancellationToken);
        }

        return contactId is { } id && await ProcessContactAsync(id, cancellationToken);
    }

    public Task<bool> ProcessContactAsync(Guid contactId, CancellationToken cancellationToken) =>
        services.GetRequiredService<IWhatsAppOutgoingProcessor>().RunContactAsync(contactId, cancellationToken);

    private static async Task<Guid?> NextContactAsync(ApplicationDbContext db, DateTime nowUtc, CancellationToken cancellationToken)
    {
        var expiredUtc = nowUtc - WhatsAppDispatchPacing.SendingLimit;
        var waitingSinceUtc = nowUtc - WhatsAppDispatchPacing.RecipientWait;
        var stuck = await db.Database.SqlQuery<Guid>($"""
            SELECT "ContactId" AS "Value" FROM "WhatsAppOutgoingMessages"
            WHERE "State" = 'Sending' AND "StartedAtUtc" <= {expiredUtc} ORDER BY "StartedAtUtc", "Id" LIMIT 1
            """).ToListAsync(cancellationToken);
        if (stuck.Count > 0)
        {
            return stuck[0];
        }

        var next = await db.Database.SqlQuery<Guid>($"""
            SELECT o."ContactId" AS "Value" FROM "WhatsAppOutgoingMessages" AS o
            JOIN "WhatsAppContacts" AS c ON c."Id" = o."ContactId"
            WHERE o."State" = 'Pending'
              AND NOT EXISTS (SELECT 1 FROM "WhatsAppOutgoingMessages" AS s WHERE s."ContactId" = o."ContactId"
                AND (s."State" = 'Sending' OR s."State" = 'Pending' AND s."NextAttemptAtUtc" > {nowUtc}))
            ORDER BY (c."LastDispatchAtUtc" IS NOT NULL AND c."LastDispatchAtUtc" > {waitingSinceUtc}), o."IsNotice", o."RequestedAtUtc", o."Id"
            LIMIT 1
            """).ToListAsync(cancellationToken);
        return next.Count > 0 ? next[0] : null;
    }
}
