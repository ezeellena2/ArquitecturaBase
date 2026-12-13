using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services.AnswerTypes;

/// <summary>
/// The registry of the types of question (ADR 0037). They are pure and have no state, so the static policies of the module can use them.
/// </summary>
internal static class FormAnswerTypeIndex
{
    public static IReadOnlyList<IFormAnswerType> All { get; } =
    [
        new FormShortTextAnswerType(), new FormLongTextAnswerType(), new FormDecimalAnswerType(), new FormDateAnswerType(),
        new FormBooleanAnswerType(), new FormChoiceAnswerType(), new FormGroupAnswerType(), new FormPhotoAnswerType(),
        new FormDocumentFileAnswerType(), new FormMultiChoiceAnswerType(), new FormLocationAnswerType(),
    ];

    private static readonly Dictionary<string, IFormAnswerType> ByType = All.ToDictionary(type => type.Type, StringComparer.Ordinal);

    /// <summary>The handler of a type; null for an unknown one, also a payload's missing type.</summary>
    public static IFormAnswerType? Find(string? type) => type is null ? null : ByType.GetValueOrDefault(type);

    /// <summary>A proposed value as its canonical text; an unknown type takes none.</summary>
    public static Result<string> Normalize(StructuredFormQuestion question, string value, IReadOnlyList<StructuredFormCatalogOffer> offers) =>
        Find(question.Type) is { } type ? type.Normalize(question, value, offers) : FormRecordErrors.InvalidResponse;

    /// <summary>A question of a sealed version as the channels and the types see it.</summary>
    public static StructuredFormQuestion Question(CanonicalFormField field) => new(field.FieldId, field.Key, field.Type, field.Label,
        field.Help, field.Required, field.MaxLength,
        field.Options?.Select(option => new StructuredFormChoice(option.ChoiceId, option.Label)).ToArray(), field.Source?.Catalog);
}
