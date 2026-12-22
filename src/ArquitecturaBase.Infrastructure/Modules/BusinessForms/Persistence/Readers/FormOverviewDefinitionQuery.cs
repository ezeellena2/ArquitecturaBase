using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Readers;

/// <summary>
/// The forms of the overview («Formularios»), shared by its reader and by the folders, whose tree and menu (CP1-A, CP5-A) show the
/// same forms.
/// </summary>
internal static class FormOverviewDefinitionQuery
{
    /// <summary>The published forms: an active version whose publication completed.</summary>
    internal static IQueryable<BusinessFormDefinition> Published(ApplicationDbContext dbContext) =>
        dbContext.Set<BusinessFormDefinition>().AsNoTracking()
            .Where(definition => definition.ActiveVersionId != null
                && dbContext.Set<BusinessFormPublicationOperation>().Any(operation => operation.DefinitionId == definition.Id
                    && operation.VersionId == definition.ActiveVersionId && operation.State == FormPublicationState.Published));

    internal static IQueryable<PublishedForm> SearchPublished(ApplicationDbContext dbContext, string culture, string? search)
    {
        var nameColumn = culture == "en" ? "DisplayNameEn" : "DisplayNameEs";
        var published = from definition in Published(dbContext)
                        join version in dbContext.Set<BusinessFormVersion>().AsNoTracking().Where(version => version.PublishedCultures != null)
                            on definition.ActiveVersionId equals version.Id
                        select new PublishedForm
                        {
                            Id = definition.Id,
                            Name = version.PublishedCultures!.Contains(culture) ? EF.Property<string>(version, nameColumn)
                                : version.Culture == "en" ? EF.Property<string>(version, "DisplayNameEn") : EF.Property<string>(version, "DisplayNameEs"),
                            Prefix = definition.Prefix,
                            Icon = definition.Icon,
                            DeactivatedAtUtc = definition.DeactivatedAtUtc,
                        };
        if (string.IsNullOrWhiteSpace(search)) return published;
        var pattern = LikePatterns.Contains(search.Trim());
        return published.Where(form => EF.Functions.ILike(form.Name, pattern, LikePatterns.EscapeCharacter)
            || EF.Functions.ILike(form.Prefix, pattern, LikePatterns.EscapeCharacter));
    }

    internal sealed class PublishedForm
    {
        public Guid Id { get; init; }
        public string Name { get; init; } = "";
        public string Prefix { get; init; } = "";
        public string? Icon { get; init; }
        public DateTime? DeactivatedAtUtc { get; init; }
    }

    /// <summary>
    /// The forms the overview shows to this person, active or deactivated: with only Decide, those with an open task they can decide,
    /// as the overview does.
    /// </summary>
    internal static IQueryable<Guid> VisibleIds(ApplicationDbContext dbContext, Guid actorUserId, bool canReadRecords, bool canCreate)
    {
        var definitions = from definition in Published(dbContext)
                          join version in dbContext.Set<BusinessFormVersion>().AsNoTracking().Where(version => version.PublishedCultures != null)
                              on definition.ActiveVersionId equals version.Id
                          select definition;
        if (!canReadRecords && !canCreate)
        {
            var awaiting = FormPendingDecisionQuery.AwaitingDecisionOf(dbContext, actorUserId);
            definitions = definitions.Where(definition => awaiting.Any(task => task.DefinitionId == definition.Id));
        }
        return definitions.Select(definition => definition.Id);
    }
}
