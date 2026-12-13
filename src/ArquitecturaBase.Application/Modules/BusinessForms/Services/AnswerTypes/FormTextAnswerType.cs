using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Domain.Common;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services.AnswerTypes;

/// <summary>A text within the limit of its question; a question without a limit is never proposed.</summary>
internal abstract class FormTextAnswerType : FormAnswerType
{
    public override bool IsScalar => true;

    public override Error? NotProposable(StructuredFormQuestion question) =>
        question.MaxLength is >= 1 and <= 10000 ? null : FormProposalErrors.TextWithoutLimit;

    protected override Result<string> NormalizeValue(StructuredFormQuestion question, string value,
        IReadOnlyList<StructuredFormCatalogOffer> offers) =>
        question.MaxLength is { } maximum && value.Length <= maximum && StorableText.IsStorable(value)
            ? value : FormRecordErrors.InvalidResponse;
}
