using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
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

    public override Result<FormRecordAnswer> Answer(CanonicalFormField question, string raw,
        IReadOnlyList<StructuredFormCatalogOffer> offers) =>
        raw.Length > question.MaxLength || !StorableText.IsStorable(raw.AsSpan())
            ? FormRecordErrors.InvalidResponse : new FormRecordAnswer(question.FieldId, question.Type, raw, null, null, null, null);
}
