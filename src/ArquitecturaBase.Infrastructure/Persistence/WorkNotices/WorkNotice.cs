using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ArquitecturaBase.Infrastructure.Persistence.WorkNotices;

/// <summary>
/// Qué trabajos avisa una tabla al guardarse (ADR 0038). La configuración de EF de una tabla de trabajo lo declara con
/// <see cref="NotifiesWork{TEntity}"/>: una fila nueva avisa siempre, y una modificada sólo si cambió alguna de las
/// propiedades que mira su worker, en general el estado y las horas. El latido de una reserva no avisa: si avisara, el
/// worker se despertaría a sí mismo. La declaración queda en el modelo, donde la lee <see cref="WorkNoticeInterceptor"/> y la
/// cruza WorkListenerTests con lo que escucha cada worker.
/// </summary>
internal static class WorkNotice
{
    /// <summary>El canal de PostgreSQL de los avisos de trabajo.</summary>
    internal const string Channel = "arquitecturabase_work";

    // Una anotación por trabajo, con las propiedades que mira: una tabla puede avisar más de un trabajo.
    private const string AnnotationPrefix = "ArquitecturaBase:WorkNotice:";

    // El aviso lleva sólo el nombre del trabajo, nunca datos de la fila.
    private const int WorkMaxLength = 64;

    public static EntityTypeBuilder<TEntity> NotifiesWork<TEntity>(
        this EntityTypeBuilder<TEntity> builder, string work, params string[] watchedProperties)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(work);
        ArgumentNullException.ThrowIfNull(watchedProperties);
        if (work.Length > WorkMaxLength)
        {
            throw new ArgumentException($"A work name has {WorkMaxLength} characters at most.", nameof(work));
        }

        foreach (var property in watchedProperties)
        {
            if (builder.Metadata.FindProperty(property) is null)
            {
                throw new InvalidOperationException(
                    $"{typeof(TEntity).Name} has no property {property} to watch for the work '{work}'.");
            }
        }

        return builder.HasAnnotation(AnnotationPrefix + work, watchedProperties);
    }

    /// <summary>Los trabajos que avisa el guardado de esta fila.</summary>
    internal static IEnumerable<string> WorksOf(EntityEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.State is not (EntityState.Added or EntityState.Modified))
        {
            yield break;
        }

        foreach (var annotation in entry.Metadata.GetAnnotations())
        {
            if (!annotation.Name.StartsWith(AnnotationPrefix, StringComparison.Ordinal))
            {
                continue;
            }

            var watched = (string[])annotation.Value!;
            if (entry.State == EntityState.Added || watched.Length == 0 || watched.Any(name => entry.Property(name).IsModified))
            {
                yield return annotation.Name[AnnotationPrefix.Length..];
            }
        }
    }
}
