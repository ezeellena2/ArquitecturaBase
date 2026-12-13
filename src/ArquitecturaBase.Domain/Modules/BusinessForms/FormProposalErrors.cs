using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Domain.Modules.BusinessForms;

/// <summary>C1: why a question is not proposed by the assistant, the documents or the suggestions.</summary>
public static class FormProposalErrors
{
    public static readonly Error TypeNotProposable = Error.Validation("Forms.Proposal.TypeNotProposable", "This type of question is not proposed yet.");
    public static readonly Error InBlock = Error.Validation("Forms.Proposal.InBlock", "The question belongs to a block of rows.");
    public static readonly Error ChoosesFirst = Error.Validation("Forms.Proposal.ChoosesFirst", "The question chooses first by a field and its list starts empty.");
    public static readonly Error Conditional = Error.Validation("Forms.Proposal.Conditional", "The question shows only under a condition.");
    public static readonly Error Calculated = Error.Validation("Forms.Proposal.Calculated", "The server calculates the answer.");
    public static readonly Error TextWithoutLimit = Error.Validation("Forms.Proposal.TextWithoutLimit", "The text question has no length limit.");
}
