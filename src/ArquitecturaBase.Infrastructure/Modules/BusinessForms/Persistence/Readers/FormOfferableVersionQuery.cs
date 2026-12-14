using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Readers;

internal static class FormOfferableVersionQuery
{
    internal static IQueryable<BusinessFormVersion> Versions(ApplicationDbContext dbContext) =>
        PublishedVersions(dbContext).Where(version => dbContext.Set<BusinessFormDefinition>()
            .Any(definition => definition.Id == version.DefinitionId && definition.ActiveVersionId == version.Id
                && definition.DeactivatedAtUtc == null));

    // What a channel offers in any of its modes (the names the assistant lists): an active version that is not completed only in the
    // app (SA2-A).
    internal static IQueryable<BusinessFormVersion> ChannelVersions(ApplicationDbContext dbContext) =>
        Versions(dbContext).Where(version => !version.AppOnly);

    // What a channel's own form is sent for (sending, templates, suggestions, «Abrir formulario», documents and spreadsheets):
    // the active versions with a form of the channel (AB-338).
    internal static IQueryable<BusinessFormVersion> ChannelFormVersions(ApplicationDbContext dbContext) =>
        WithChannelForm(Versions(dbContext));

    // A version has a form of the channel when it is not only for the app and sealed that mode; one that sealed none is older than
    // the modes and has it. Without one there is nothing of it in the channel.
    internal static IQueryable<BusinessFormVersion> WithChannelForm(IQueryable<BusinessFormVersion> versions) =>
        versions.Where(version => !version.AppOnly && (version.SealedChannelModes == null
            || (version.SealedChannelModes & FormChannelModes.ChannelForm) == FormChannelModes.ChannelForm));

    // What is loaded conversing (AB-338): an active version that sealed that mode. No version before the channel modes has it.
    // Compared with == so that a version without modes stays out: EF reads «null != 0» as true.
    internal static IQueryable<BusinessFormVersion> ConversationVersions(ApplicationDbContext dbContext) =>
        ChannelVersions(dbContext).Where(version => (version.SealedChannelModes & FormChannelModes.Conversation) == FormChannelModes.Conversation);

    internal static IQueryable<BusinessFormVersion> PublishedVersions(ApplicationDbContext dbContext) =>
        dbContext.Set<BusinessFormVersion>().AsNoTracking().Where(version => version.NameJson != null
            && version.SubmitLabelJson != null && version.QuestionCount != null && version.Culture != null
            && dbContext.Set<BusinessFormPublicationOperation>().Any(operation => operation.DefinitionId == version.DefinitionId
                && operation.VersionId == version.Id && operation.State == FormPublicationState.Published));
}