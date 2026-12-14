using System.Linq.Expressions;
using System.Text.Json;
using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;
namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Readers;
internal sealed class FormSuggestionReader(ApplicationDbContext dbContext) : IFormSuggestionReader
{
    public Task<FormSuggestionSetStoredRow?> FindSetAsync(Guid id,CancellationToken ct)=>Stored(dbContext.Set<BusinessFormSuggestionSet>().AsNoTracking()
        .Where(value=>value.Id==id)).SingleOrDefaultAsync(ct);
    public Task<bool> ExistsDefinitionAsync(Guid id,CancellationToken ct)=>dbContext.Set<BusinessFormDefinition>().AsNoTracking().AnyAsync(value=>value.Id==id,ct);
    public Task<FormSuggestionSetStoredRow?> FindCurrentAsync(Guid id,CancellationToken ct)=>Stored(dbContext.Set<BusinessFormSuggestionSet>().AsNoTracking()
        .Where(value=>value.DefinitionId==id&&dbContext.Set<BusinessFormDefinition>().Any(definition=>definition.Id==id&&definition.ActiveSuggestionSetId==value.Id))).SingleOrDefaultAsync(ct);
    public Task<FormSuggestionSetStoredRow?> FindRevisionAsync(Guid id,long revision,CancellationToken ct)=>Stored(dbContext.Set<BusinessFormSuggestionSet>().AsNoTracking()
        .Where(value=>value.DefinitionId==id&&value.Revision==revision)).SingleOrDefaultAsync(ct);
    public Task<FormSuggestionSourceRow?> FindSourceAsync(Guid id, CancellationToken cancellationToken)
    {
        var publishedVersions = FormOfferableVersionQuery.PublishedVersions(dbContext);
        return (from definition in dbContext.Set<BusinessFormDefinition>().AsNoTracking()
                join version in publishedVersions on definition.ActiveVersionId equals version.Id
                where definition.Id == id
                select new FormSuggestionSourceRow(version.DefinitionId, version.Id, version.NameJson!, version.Culture!,
                    version.SchemaJson)).SingleOrDefaultAsync(cancellationToken);
    }
    public async Task<FormSuggestionOptionsResponse?> FindOptionsAsync(Guid id, CancellationToken ct)
    {
        var source = await FindSourceAsync(id, ct);
        if (source is null) return null;
        var rows = await FormOfferableVersionQuery.ChannelFormVersions(dbContext).Where(version => version.DefinitionId != id)
            .OrderBy(version => version.DefinitionId)
            .Select(version => new { version.DefinitionId, version.Id, version.NameJson, version.Culture, version.SchemaJson }).ToArrayAsync(ct);
        var destinations = rows.Select(row => new FormSuggestionPublishedForm(row.DefinitionId, row.Id,
            Read<Dictionary<string, string>>(row.NameJson!), row.Culture!, Read<FormVersionSchema>(row.SchemaJson).Questions)).ToArray();
        var current = await dbContext.Set<BusinessFormSuggestionSet>().AsNoTracking().Where(set => set.DefinitionId == id
            && dbContext.Set<BusinessFormDefinition>().Any(definition => definition.Id == id && definition.ActiveSuggestionSetId == set.Id))
            .Select(set => set.SuggestionsJson).SingleOrDefaultAsync(ct);
        var referencedIds = current is null ? [] : Read<FormSuggestion[]>(current).Select(suggestion => suggestion.DestinationDefinitionId).Distinct().ToArray();
        var withChannelForm = FormOfferableVersionQuery.WithChannelForm(dbContext.Set<BusinessFormVersion>());
        var unavailable = await dbContext.Set<BusinessFormDefinition>().AsNoTracking()
            .IgnoreQueryFilters([ModelBuilderExtensions.SoftDeleteFilter])
            .Where(definition => referencedIds.Contains(definition.Id) && (definition.IsDeleted || definition.DeactivatedAtUtc != null
                || definition.ActiveVersionId != null && !withChannelForm.Any(version => version.Id == definition.ActiveVersionId)))
            .OrderBy(definition => definition.Id).Select(definition => new { definition.Id, definition.NameJson, definition.IsDeleted,
                Deactivated = definition.DeactivatedAtUtc != null,
                AppOnly = dbContext.Set<BusinessFormVersion>().Any(version => version.Id == definition.ActiveVersionId && version.AppOnly) })
            .ToArrayAsync(ct);
        return new FormSuggestionOptionsResponse(new(source.DefinitionId, source.VersionId, Read<Dictionary<string, string>>(source.NameJson),
            source.Culture, Read<FormVersionSchema>(source.SchemaJson).Questions), destinations)
        {
            UnavailableDestinations = unavailable.Select(row => new FormSuggestionUnavailableDestinationResponse(row.Id,
                Read<Dictionary<string, string>>(row.NameJson), row.IsDeleted ? FormSuggestionDestinationState.Deleted
                    : row.Deactivated ? FormSuggestionDestinationState.Deactivated
                    : row.AppOnly ? FormSuggestionDestinationState.AppOnly : FormSuggestionDestinationState.ConversationOnly)).ToArray(),
        };
    }
    public Task<PagedResult<FormSuggestionRevisionStoredRow>> ListRevisionsAsync(Guid id,ListFormSuggestionRevisionsRequest request,CancellationToken ct)
    {
        var sortable=new Dictionary<string,Expression<Func<BusinessFormSuggestionSet,object?>>>(StringComparer.OrdinalIgnoreCase){["revision"]=value=>value.Revision};
        return dbContext.Set<BusinessFormSuggestionSet>().AsNoTracking().Where(value=>value.DefinitionId==id)
            .ApplySort(SortDescriptor.Parse(request.Sort),sortable,new("revision",true),value=>value.Id)
            .Select(value=>new FormSuggestionRevisionStoredRow(value.Id,value.Revision,value.CreatedAtUtc,
                value.CreatedBy==null?null:new FormAuthorResponse(value.CreatedBy.Value,dbContext.Users.Where(user=>user.Id==value.CreatedBy).Select(user=>user.DisplayName).FirstOrDefault()),value.SuggestionsJson,
                dbContext.Set<BusinessFormSuggestionSet>().Where(previous=>previous.DefinitionId==value.DefinitionId&&previous.Revision<value.Revision)
                    .OrderByDescending(previous=>previous.Revision).Select(previous=>previous.SuggestionsJson).FirstOrDefault()))
            .ToPagedResultAsync(request,ct);
    }
    private IQueryable<FormSuggestionSetStoredRow> Stored(IQueryable<BusinessFormSuggestionSet> query)=>query.Select(value=>new FormSuggestionSetStoredRow(value.Id,value.DefinitionId,value.SourceVersionId,value.Revision,
        value.OriginalCulture,value.SuggestionsJson,value.CreatedAtUtc,value.CreatedBy==null?null:new FormAuthorResponse(value.CreatedBy.Value,dbContext.Users.Where(user=>user.Id==value.CreatedBy).Select(user=>user.DisplayName).FirstOrDefault())));
    private static T Read<T>(string json)=>JsonSerializer.Deserialize<T>(json,JsonSerializerOptions.Web)??throw new InvalidOperationException("The stored suggestion metadata is invalid.");
}
