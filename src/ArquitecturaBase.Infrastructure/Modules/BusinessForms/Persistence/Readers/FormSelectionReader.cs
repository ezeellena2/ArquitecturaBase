using System.Linq.Expressions;
using System.Text.Json;
using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Readers;

internal sealed class FormSelectionReader(ApplicationDbContext dbContext) : IFormSelectionReader
{
    public async Task<IReadOnlyList<FormAssistantCandidateRow>> ListSuggestionTargetsAsync(IReadOnlyCollection<Guid> definitionIds, CancellationToken cancellationToken) =>
        await PublishedCandidates(Sendable().Where(version => definitionIds.Contains(version.DefinitionId))).ToListAsync(cancellationToken);
    public async Task<IReadOnlyList<FormAssistantCandidateRow>> ListAssistantAsync(CancellationToken cancellationToken)
    {
        var forms = await PublishedCandidates(Assistant()).Take(101).ToArrayAsync(cancellationToken);
        if (forms.Length == 0) return forms;
        var ids = forms.Take(100).Select(form => form.DefinitionId).ToArray();
        var presentation = await dbContext.Set<BusinessFormDefinition>().AsNoTracking().Where(definition => ids.Contains(definition.Id))
            .Select(definition => new
            {
                definition.Id,
                RulesJson = dbContext.Set<BusinessFormRuleSet>().Where(rules => rules.DefinitionId == definition.Id && rules.Id == definition.ActiveRuleSetId)
                    .Select(rules => rules.RulesJson).FirstOrDefault(),
                PdfDesignJson = dbContext.Set<BusinessFormPdfDesign>().Where(design => design.DefinitionId == definition.Id && design.Id == definition.ActivePdfDesignId)
                    .Select(design => design.DesignJson).FirstOrDefault(),
            })
            .ToDictionaryAsync(row => row.Id, row => new FormAssistantPresentationRow(row.RulesJson, row.PdfDesignJson), cancellationToken);
        return forms.Select(form => form with { Presentation = presentation.GetValueOrDefault(form.DefinitionId) ?? new(null, null) }).ToArray();
    }

    public async Task<IReadOnlyList<FormCatalogSourceRow>> ListAssistantCatalogsAsync(IReadOnlyCollection<Guid> catalogIds, CancellationToken cancellationToken) =>
        await dbContext.Set<BusinessFormCatalog>().AsNoTracking().Where(catalog => catalogIds.Contains(catalog.Id))
            .Select(catalog => new FormCatalogSourceRow(catalog.Id, catalog.NameJson, catalog.Kind.ToString(), catalog.Revision, catalog.IsActive,
                catalog.FiltersJson, catalog.ValueType.ToString(), catalog.FieldsJson, catalog.PresentationJson)).ToListAsync(cancellationToken);
    // The most forms the assistant's settings list; the first ones by name in the asker's language (F48), so the cut leaves out the
    // last names and not the newest forms.
    public const int ChannelFormsLimit = 100;
    public async Task<IReadOnlyList<FormAssistantCandidateRow>> ListChannelFormsAsync(string culture, CancellationToken cancellationToken) =>
        await ChannelForms(culture).ToListAsync(cancellationToken);
    private IQueryable<FormAssistantCandidateRow> ChannelForms(string culture)
    {
        var nameColumn = culture == "en" ? "DisplayNameEn" : "DisplayNameEs";
        var originalColumn = culture == "en" ? "DisplayNameEs" : "DisplayNameEn";
        return PublishedCandidates(Active().OrderBy(version => string.IsNullOrEmpty(EF.Property<string>(version, nameColumn))
                ? EF.Property<string>(version, originalColumn) : EF.Property<string>(version, nameColumn))
            .ThenBy(version => version.DefinitionId).Take(ChannelFormsLimit));
    }
    public Task<FormAssistantCandidateRow?> FindAssistantAsync(Guid definitionId, Guid versionId, CancellationToken cancellationToken) =>
        PublishedCandidates(Assistant().Where(version => version.DefinitionId == definitionId && version.Id == versionId)).SingleOrDefaultAsync(cancellationToken);
    // The candidates of the assistant: a version with the channel's form ends in «Abrir formulario» and one conversed starts a load (AB-338, E4).
    private IQueryable<BusinessFormVersion> Assistant() => Active().Where(version =>
        dbContext.Set<BusinessFormDefinition>().Any(definition => definition.Id == version.DefinitionId
            && definition.OfferWhen != null && definition.OfferWhen != ""));
    private IQueryable<FormAssistantCandidateRow> PublishedCandidates(IQueryable<BusinessFormVersion> versions) =>
        from version in versions
        join definition in dbContext.Set<BusinessFormDefinition>().AsNoTracking() on version.DefinitionId equals definition.Id
        orderby definition.Id
        select new FormAssistantCandidateRow(definition.Id, version.Id, version.Number, definition.Prefix, version.NameJson!,
            version.SubmitLabelJson!, version.Culture!, version.QuestionCount!.Value, definition.Revision, definition.OfferWhen ?? "", version.SchemaJson)
        {
            Icon = definition.Icon,
            Converses = (version.SealedChannelModes & FormChannelModes.Conversation) == FormChannelModes.Conversation,
            SendsChannelForm = !version.AppOnly && (version.SealedChannelModes == null
                || (version.SealedChannelModes & FormChannelModes.ChannelForm) == FormChannelModes.ChannelForm),
        };

    public Task<StructuredFormSelectionRow?> FindAsync(Guid definitionId, Guid versionId, CancellationToken cancellationToken) =>
        Sendable().Where(version => version.DefinitionId == definitionId && version.Id == versionId)
            .Select(version => new StructuredFormSelectionRow(version.DefinitionId, version.Id, version.Number,
                dbContext.Set<BusinessFormDefinition>().Where(definition => definition.Id == version.DefinitionId).Select(definition => definition.Prefix).Single(),
                ReadTexts(version.NameJson!), version.QuestionCount!.Value, ReadTexts(version.SubmitLabelJson!), HasCatalogs(version.SchemaJson), DependentQuestion(version.SchemaJson)) { Icon = dbContext.Set<BusinessFormDefinition>().Where(definition => definition.Id == version.DefinitionId).Select(definition => definition.Icon).Single(), DefinitionRevision = dbContext.Set<BusinessFormDefinition>().Where(definition => definition.Id == version.DefinitionId).Select(definition => definition.Revision).Single() })
            .SingleOrDefaultAsync(cancellationToken);
    public Task<StructuredFormSelectionRow?> FindPublishedAsync(Guid definitionId, Guid versionId, CancellationToken cancellationToken) =>
        Published().Where(version => !version.AppOnly && version.DefinitionId == definitionId && version.Id == versionId)
            .Select(version => new StructuredFormSelectionRow(version.DefinitionId, version.Id, version.Number,
                dbContext.Set<BusinessFormDefinition>().Where(definition => definition.Id == version.DefinitionId).Select(definition => definition.Prefix).Single(),
                ReadTexts(version.NameJson!), version.QuestionCount!.Value, ReadTexts(version.SubmitLabelJson!), HasCatalogs(version.SchemaJson), DependentQuestion(version.SchemaJson))
            {
                Icon = dbContext.Set<BusinessFormDefinition>().Where(definition => definition.Id == version.DefinitionId).Select(definition => definition.Icon).Single(), DefinitionRevision = dbContext.Set<BusinessFormDefinition>().Where(definition => definition.Id == version.DefinitionId).Select(definition => definition.Revision).Single(),
                Converses = (version.SealedChannelModes & FormChannelModes.Conversation) == FormChannelModes.Conversation,
                SendsChannelForm = !version.AppOnly && (version.SealedChannelModes == null
                    || (version.SealedChannelModes & FormChannelModes.ChannelForm) == FormChannelModes.ChannelForm),
            })
            .SingleOrDefaultAsync(cancellationToken);
    // Regla 8, row 1: it enables «Enviar formulario», which sends a form of the channel.
    public Task<bool> ExistsAsync(CancellationToken cancellationToken) => Sendable().AnyAsync(cancellationToken);

    public Task<PagedResult<StructuredFormSelectionRow>> ListAsync(string recipientCulture, ListStructuredFormsRequest request, CancellationToken cancellationToken)
    {
        var nameColumn = recipientCulture == "en" ? "DisplayNameEn" : "DisplayNameEs";
        var originalColumn = recipientCulture == "en" ? "DisplayNameEs" : "DisplayNameEn";
        var sortable = new Dictionary<string, Expression<Func<BusinessFormVersion, object?>>>(StringComparer.OrdinalIgnoreCase)
            { ["name"] = version => string.IsNullOrEmpty(EF.Property<string>(version, nameColumn))
                ? EF.Property<string>(version, originalColumn) : EF.Property<string>(version, nameColumn) };
        var query = Sendable();
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var pattern = LikePatterns.Contains(request.Search.Trim());
            query = query.Where(version => EF.Functions.ILike(string.IsNullOrEmpty(EF.Property<string>(version, nameColumn))
                ? EF.Property<string>(version, originalColumn) : EF.Property<string>(version, nameColumn), pattern, LikePatterns.EscapeCharacter));
        }
        return query.ApplySort(SortDescriptor.Parse(request.Sort), sortable, new("name", false), version => version.Id)
            .Select(version => new StructuredFormSelectionRow(version.DefinitionId, version.Id, version.Number,
                dbContext.Set<BusinessFormDefinition>().Where(definition => definition.Id == version.DefinitionId).Select(definition => definition.Prefix).Single(),
                ReadTexts(version.NameJson!), version.QuestionCount!.Value, ReadTexts(version.SubmitLabelJson!), HasCatalogs(version.SchemaJson), DependentQuestion(version.SchemaJson)) { Icon = dbContext.Set<BusinessFormDefinition>().Where(definition => definition.Id == version.DefinitionId).Select(definition => definition.Icon).Single(), DefinitionRevision = dbContext.Set<BusinessFormDefinition>().Where(definition => definition.Id == version.DefinitionId).Select(definition => definition.Revision).Single() })
            .ToPagedResultAsync(request, cancellationToken);
    }
    private IQueryable<BusinessFormVersion> Active() => FormOfferableVersionQuery.ChannelVersions(dbContext);
    private IQueryable<BusinessFormVersion> Sendable() => FormOfferableVersionQuery.ChannelFormVersions(dbContext);
    private IQueryable<BusinessFormVersion> Published() => FormOfferableVersionQuery.PublishedVersions(dbContext)
        .Where(version => dbContext.Set<BusinessFormDefinition>().Any(definition => definition.Id == version.DefinitionId));
    private static bool HasCatalogs(string json) =>
        (JsonSerializer.Deserialize<ArquitecturaBase.Application.Modules.BusinessForms.Models.FormVersionSchema>(json, JsonSerializerOptions.Web)
            ?? throw new InvalidOperationException("The sealed form schema is invalid.")).Questions.Any(question => question.Source?.Catalog is not null);
    // The label of the first question whose options depend on another answer: a channel cannot ask it.
    private static IReadOnlyDictionary<string, string>? DependentQuestion(string json) =>
        JsonSerializer.Deserialize<ArquitecturaBase.Application.Modules.BusinessForms.Models.FormVersionSchema>(json, JsonSerializerOptions.Web)!
            .Questions.FirstOrDefault(question => question.Source?.Match?.Any(match => match.QuestionId is not null) == true)?.Label;
    private static Dictionary<string, string> ReadTexts(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(json, JsonSerializerOptions.Web)
            ?? throw new InvalidOperationException("The sealed form presentation is invalid.");
}
