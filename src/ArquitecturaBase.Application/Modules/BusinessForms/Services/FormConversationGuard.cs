using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Resources;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services;

// Regla 8 (AB-338): whether a channel carries the conversation. Without one, a form cannot take the mode and nothing of it is shown.
internal sealed class FormConversationGuard(IEnumerable<IStructuredConversationChannel> channels)
{
    public bool Offered => channels.Any();

    // The questions of the saved draft that are not loaded by chatting (regla 8), for the editor to name them.
    public FormDefinitionResponse Annotate(FormDefinitionResponse definition)
    {
        if (!Offered) return definition;
        var problems = FormConversationPolicy.Problems(definition)
            .Select(problem => new FormConversationProblemResponse(problem.FieldId, problem.Error.Code)).ToArray();
        return problems.Length == 0 ? definition : definition with { ConversationProblems = problems };
    }

    public static FormPublicationIssueResponse Unavailable() => new(null, null, null, "draft.channelModes",
        Domain.Modules.BusinessForms.FormConversationErrors.Unavailable.Code,
        ErrorMessages.Get(Domain.Modules.BusinessForms.FormConversationErrors.Unavailable.Code), null, null);
}
