using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

/// <summary>
/// AB-338, E4: asks Formularios, through the neutral port, what a load is with some changes applied: the reading the assistant gets,
/// the answers by key, the lines of the summary and what was not taken. The load's own values, its files' names by question, its
/// language and its person go as the load keeps them. Outside any unit of work; it never saves.
/// </summary>
internal sealed class WhatsAppConversationalLoadReadingPolicy(IStructuredConversationProposalSource proposals, IWhatsAppReceivedDocumentReader documents)
{
    public async Task<StructuredConversationProposal?> ProposeAsync(WhatsAppConversationalLoadRow load, IReadOnlyList<StructuredConversationChange> changes,
        CancellationToken cancellationToken)
    {
        var named = new List<(Guid FieldId, int Position, string Name)>(load.Files.Count);
        // Only the names, as the notices name them: the copies are never opened here.
        foreach (var file in load.Files)
            named.Add((file.FieldId, file.Position, WhatsAppConversationalLoadFilePolicy.Describe(file,
                await documents.FindAsync(load.ContactId, file.MessageId, cancellationToken)).Name));
        var names = named
            .GroupBy(file => file.FieldId)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<string>)[.. group.OrderBy(file => file.Position).Select(file => file.Name)]);
        // A load never proposed is at its first revision.
        return await proposals.ProposeAsync(new StructuredConversationProposalRequest(load.DefinitionId, load.VersionId, load.ActorUserId, load.Culture,
            load.Values, names, changes) { Starting = load.Revision == 1 }, cancellationToken);
    }

    /// <summary>B3: the name of a load's form in its language, as Formularios reads the load; null when it cannot read it.</summary>
    public async Task<string?> NameAsync(WhatsAppConversationalLoadRow load, CancellationToken cancellationToken) =>
        (await ProposeAsync(load, [], cancellationToken))?.Reading.Form;
}
