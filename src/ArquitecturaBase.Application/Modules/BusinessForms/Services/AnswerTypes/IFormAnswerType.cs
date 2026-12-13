using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services.AnswerTypes;

/// <summary>C1, ADR 0037: everything a type of question knows about its answers. One per <see cref="FormQuestionType"/>.</summary>
internal interface IFormAnswerType
{
    FormQuestionType QuestionType { get; }

    /// <summary>The canonical text of the type, as versions and payloads carry it.</summary>
    string Type { get; }

    /// <summary>Whether an answer of the type is a single value the assistant, the documents and the suggestions can propose.</summary>
    bool IsScalar { get; }

    /// <summary>Why the type does not let this question be proposed, or null.</summary>
    Error? NotProposable(StructuredFormQuestion question);

    /// <summary>A proposed value as its canonical text, against the question and the catalog offers; never an empty one.</summary>
    Result<string> Normalize(StructuredFormQuestion question, string value, IReadOnlyList<StructuredFormCatalogOffer> offers);

    /// <summary>
    /// The answer a capture keeps for a written value of a question of the sealed version; a failure when it does not fit. Files and
    /// blocks have none: the validator builds them.
    /// </summary>
    Result<FormRecordAnswer> Answer(CanonicalFormField question, string raw, IReadOnlyList<StructuredFormCatalogOffer> offers);

    /// <summary>What a person reads for a canonical value.</summary>
    string Display(StructuredFormQuestion question, string canonical, IReadOnlyList<StructuredFormCatalogOffer> offers, string culture,
        string originalCulture);
}

/// <summary>What the types share: an empty value is never taken and a type that is not a single value is not proposed.</summary>
internal abstract class FormAnswerType : IFormAnswerType
{
    public abstract FormQuestionType QuestionType { get; }
    public abstract string Type { get; }
    public virtual bool IsScalar => false;

    public virtual Error? NotProposable(StructuredFormQuestion question) => IsScalar ? null : FormProposalErrors.TypeNotProposable;

    public Result<string> Normalize(StructuredFormQuestion question, string value, IReadOnlyList<StructuredFormCatalogOffer> offers) =>
        string.IsNullOrEmpty(value) ? FormRecordErrors.InvalidResponse : NormalizeValue(question, value, offers);

    public virtual Result<FormRecordAnswer> Answer(CanonicalFormField question, string raw,
        IReadOnlyList<StructuredFormCatalogOffer> offers) => FormRecordErrors.InvalidResponse;

    public virtual string Display(StructuredFormQuestion question, string canonical, IReadOnlyList<StructuredFormCatalogOffer> offers,
        string culture, string originalCulture) => canonical;

    protected virtual Result<string> NormalizeValue(StructuredFormQuestion question, string value,
        IReadOnlyList<StructuredFormCatalogOffer> offers) => FormRecordErrors.InvalidResponse;
}
