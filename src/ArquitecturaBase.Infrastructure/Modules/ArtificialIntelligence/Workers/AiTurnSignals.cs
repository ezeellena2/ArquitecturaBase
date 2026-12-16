using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Notifications;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Infrastructure.LiveNotices;
using ArquitecturaBase.Infrastructure.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Workers;

internal sealed class AiTurnNoticeSource : ILiveNoticeTypeSource
{
    internal const string Turn = "ai.turn";

    public IReadOnlyDictionary<string, IReadOnlyCollection<string>> NoticePermissions { get; } =
        new Dictionary<string, IReadOnlyCollection<string>> { [Turn] = [] };
}

// PostgreSQL entrega NOTIFY al confirmar la misma transacción que cambia el turno, nunca tras rollback.
// No se transmiten preguntas, respuestas, credenciales ni identificadores de los contactos del canal.
internal sealed class AiTurnSignalInterceptor : SaveChangesInterceptor
{
    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        var context = eventData.Context;
        if (context?.Database.CurrentTransaction is null) return result;
        foreach (var entry in context.ChangeTracker.Entries<AiAssistantTurn>())
        {
            if (entry.State != EntityState.Modified ||
                !(entry.Property(t => t.State).IsModified || entry.Property(t => t.CancelRequestedAtUtc).IsModified ||
                  entry.Property(t => t.Fence).IsModified || entry.Property(t => t.Stage).IsModified)) continue;

            var turn = entry.Entity;
            // Claims and progress inform the UI. Only cancellation or loss of ownership can interrupt execution.
            var progress = turn.State == AiAssistantTurnState.Running && turn.CancelRequestedAtUtc is null;
            var payload = $"{AiTurnNoticeSource.Turn}:{turn.Id:N}:{turn.OwnerUserId:N}:{turn.RequestId:N}:{(progress ? "progress" : "change")}";
            await context.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_notify('dispatch_change', {payload})", cancellationToken);
        }
        return result;
    }
}

internal sealed class AiTurnSignals(LiveNoticeHub hub) : IDispatchSignalReceiver
{
    internal event Action<Guid?>? Changed;

    public void Receive(string payload)
    {
        var parts = payload.Split(':');
        if (parts.Length != 5 || parts[0] != AiTurnNoticeSource.Turn || parts[4] is not ("progress" or "change") ||
            !Guid.TryParseExact(parts[1], "N", out var turn) ||
            !Guid.TryParseExact(parts[2], "N", out var owner) || owner == Guid.Empty ||
            !Guid.TryParseExact(parts[3], "N", out var request)) return;

        if (parts[4] == "change") Changed?.Invoke(turn);
        hub.Publish([LiveNotice.ForUser(AiTurnNoticeSource.Turn, owner, request)]);
    }

    public void Resync()
    {
        Changed?.Invoke(null);
        hub.ResyncConnected(AiTurnNoticeSource.Turn);
    }
}
