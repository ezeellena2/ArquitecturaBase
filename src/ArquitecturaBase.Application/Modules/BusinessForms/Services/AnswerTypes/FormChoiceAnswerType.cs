using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services.AnswerTypes;

/// <summary>One option: from the offer of its catalog or, without one, from its own options.</summary>
internal sealed class FormChoiceAnswerType : FormAnswerType
{
    public override FormQuestionType QuestionType => FormQuestionType.Choice;
    public override string Type => "choice";
    public override bool IsScalar => true;

    public override string Display(StructuredFormQuestion question, string canonical, IReadOnlyList<StructuredFormCatalogOffer> offers,
        string culture, string originalCulture)
    {
        var id = Guid.ParseExact(canonical, "D");
        if (offers.SingleOrDefault(offer => offer.FieldId == question.FieldId) is { } catalog)
        {
            var option = catalog.Options.Single(option => option.Id == id);
            return option.Translations is { } texts && texts.TryGetValue(culture, out var text) ? text.Text : option.Text;
        }
        return FormAssistantCandidatePolicy.Text(question.Options!.Single(option => option.ChoiceId == id).Label, culture, originalCulture);
    }

    protected override Result<string> NormalizeValue(StructuredFormQuestion question, string value,
        IReadOnlyList<StructuredFormCatalogOffer> offers)
    {
        return Guid.TryParseExact(value, "D", out var choice)
            && Offered(question.FieldId, question.SourceCatalogId, question.Options?.Select(option => option.ChoiceId), choice, offers)
                ? choice.ToString("D") : FormRecordErrors.InvalidResponse;
    }

    public override Result<FormRecordAnswer> Answer(CanonicalFormField question, string raw,
        IReadOnlyList<StructuredFormCatalogOffer> offers) =>
        Guid.TryParseExact(raw, "D", out var choice) && Offered(question, choice, offers)
            ? new FormRecordAnswer(question.FieldId, Type, null, null, null, null, choice) : FormRecordErrors.InvalidResponse;

    /// <summary>A catalog option comes from the offer of its question; an own option, from the sealed version.</summary>
    internal static bool Offered(CanonicalFormField question, Guid choice, IReadOnlyList<StructuredFormCatalogOffer> offers) =>
        Offered(question.FieldId, question.Source?.Catalog, question.Options?.Select(option => option.ChoiceId), choice, offers);

    private static bool Offered(Guid fieldId, Guid? catalogId, IEnumerable<Guid>? own, Guid choice,
        IReadOnlyList<StructuredFormCatalogOffer> offers) => catalogId is { } catalog
            ? offers.FirstOrDefault(offer => offer.FieldId == fieldId && offer.CatalogId == catalog)?.Options.Any(option => option.Id == choice) == true
            : own?.Contains(choice) == true;
}
