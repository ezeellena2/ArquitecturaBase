using System.Data.Common;
using ArquitecturaBase.Application.Models.Settings;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using IMessageOutbox = ArquitecturaBase.Application.Interfaces.Integrations.Messaging.IMessageOutbox;

namespace ArquitecturaBase.Infrastructure.Messaging;

/// <summary>La unidad de trabajo guarda los avisos antes del commit que despierta al publicador.</summary>
internal sealed class MessageOutbox(ApplicationDbContext dbContext, DispatchStore dispatch) : IMessageOutbox
{
    private readonly List<(object Message, DateTimeOffset? At)> _published = [];

    internal void CaptureScheduleChanges()
    {
        if (dispatch.ScheduleInputs.Count == 0) return;
        if (dbContext.ChangeTracker.Entries().Any(e =>
            e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted &&
            dispatch.ScheduleInputs.Contains(e.Metadata.ClrType)))
            Publish(new ScheduledJobsChanged(Guid.Empty));
    }

    public void Publish<TMessage>(TMessage message)
        where TMessage : class
    {
        ArgumentNullException.ThrowIfNull(message);

        if (dbContext.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("A message is published inside a unit of work (ADR 0039).");
        }

        _published.Add((message, null));
    }

    public void Schedule<TMessage>(TMessage message, DateTimeOffset at)
        where TMessage : class
    {
        ArgumentNullException.ThrowIfNull(message);

        if (dbContext.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("A message is scheduled inside a unit of work (ADR 0039).");
        }

        _published.Add((message, at));
    }

    /// <summary>Antes de confirmar: lo publicado se guarda en la misma transacción que el caso de uso.</summary>
    internal async Task SaveAsync(DbTransaction transaction, CancellationToken cancellationToken)
    {
        foreach (var (message, at) in _published)
            await dispatch.EnqueueAsync(message, at, (NpgsqlTransaction)transaction, cancellationToken);
        _published.Clear();
    }

    internal void Discard() => _published.Clear();
}
