using ArquitecturaBase.Application.Models.StructuredData;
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
        if (!Guid.TryParseExact(value, "D", out var choice)) return FormRecordErrors.InvalidResponse;
        var offered = question.SourceCatalogId is { } catalogId
            ? offers.FirstOrDefault(offer => offer.FieldId == question.FieldId && offer.CatalogId == catalogId)?.Options.Any(option => option.Id == choice) == true
            : question.Options?.Any(option => option.ChoiceId == choice) == true;
        return offered ? choice.ToString("D") : FormRecordErrors.InvalidResponse;
    }
}
