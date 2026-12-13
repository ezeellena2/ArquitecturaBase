using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.BusinessForms.Services.AnswerTypes;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services.AnswerProposals;

/// <summary>
/// C1, ADR 0037: the one rule of what can be proposed, with the reason of each exclusion. Its rules run in order and the first one that
/// excludes a question says why: the type, then the block, choosing first by a field (LD2-A: its list is empty until the value is
/// chosen), a condition (CO1-A: it may be hidden) and a calculation (CA1-A: the server computes it).
/// </summary>
internal static class FormProposabilityPolicy
{
    private static readonly Func<CanonicalFormField, Error?>[] Rules =
    [
        field => FormAnswerTypeIndex.Find(field.Type) is { } type
            ? type.NotProposable(FormAnswerTypeIndex.Question(field)) : FormProposalErrors.TypeNotProposable,
        field => field.Repeated == true ? FormProposalErrors.InBlock : null,
        field => field.Source?.GroupBy is not null ? FormProposalErrors.ChoosesFirst : null,
        field => field.ShowWhen is not null ? FormProposalErrors.Conditional : null,
        field => field.Calculation is not null ? FormProposalErrors.Calculated : null,
    ];

    public static Error? Exclusion(CanonicalFormField field)
    {
        foreach (var rule in Rules)
            if (rule(field) is { } excluded) return excluded;
        return null;
    }

    public static IEnumerable<CanonicalFormField> Proposable(FormVersionSchema schema) =>
        schema.Questions.Where(field => Exclusion(field) is null);

    /// <summary>Whether answers of this type are single values: what a suggestion carries over and shows.</summary>
    public static bool IsScalar(string? type) => FormAnswerTypeIndex.Find(type)?.IsScalar == true;
}
