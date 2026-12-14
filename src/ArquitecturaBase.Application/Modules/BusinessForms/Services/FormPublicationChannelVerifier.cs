using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Files;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services;

internal sealed class FormPublicationChannelVerifier(IEnumerable<IStructuredFormChannel> channels, IPrivateFileStore files, FormPublicationGuard catalogs)
{
    /// <summary>The size the acceptance checks with and seals (RC4-A): read once, so the check and the manifest carry the same.</summary>
    public Task<int> MaxFileSizeMiBAsync(CancellationToken cancellationToken) => catalogs.MaxFileSizeMiBAsync(cancellationToken);
    // SA5: without a form channel every publication is only in the app.
    public bool HasChannels => channels.Any();
    public bool ConversationOffered => catalogs.ConversationOffered;
    // Without a channel's form (only in the app, SA1-A, or only conversing, CC1-A) the local rules are checked again and no channel
    // takes part: there are no profiles.
    public async Task<Result<IReadOnlyList<FormPublicationProfile>>> CheckAsync(FormDefinitionResponse saved, bool withoutForm, int maxFileSizeMiB,
        CancellationToken cancellationToken)
    {
        if (saved.Draft.Fields.Any(field => field.Files is not null) && !files.IsAvailable) return FormPublicationErrors.FileStorageUnavailable;
        if (saved.Draft.Fields.Sum(field => field.Files?.MaxFiles ?? 0) > 10) return FormPublicationErrors.TooManyFiles;
        if ((await catalogs.ValidateCatalogsAsync(saved.Draft.Fields, cancellationToken,
            FormPublicationPolicy.CheckCultures(saved).Where(culture => culture.IsComplete).Select(culture => culture.Culture).ToArray(), !withoutForm)).Count > 0) return FormPublicationErrors.CheckExpired;
        if (withoutForm) return Array.Empty<FormPublicationProfile>();
        var installed = channels.OrderBy(channel => channel.ChannelId, StringComparer.Ordinal).ToArray();
        if (installed.Any(channel => string.IsNullOrWhiteSpace(channel.ChannelId))
            || installed.Select(channel => channel.ChannelId).Distinct(StringComparer.Ordinal).Count() != installed.Length)
            throw new InvalidOperationException("Structured form channel identifiers must be nonempty and unique.");
        var profiles = new List<FormPublicationProfile>();
        foreach (var channel in installed)
        {
            var result = await channel.CheckAsync(FormPublicationSnapshotPolicy.ChannelRequest(saved, maxFileSizeMiB), cancellationToken);
            if (result.IsFailure) return result.Error;
            var check = result.Value;
            if (!check.PublicationAvailable) return FormPublicationErrors.AccountUnavailable;
            if (check.Compatibility != "LocallyValidated" || check.Issues.Count != 0) return FormPublicationErrors.CheckExpired;
            profiles.Add(new(channel.ChannelId, check.ProfileRevision,
                check.Cultures.Select(culture => new FormPublicationCultureProfile(culture.Culture, culture.CompilationFingerprint)).ToArray()));
        }
        return profiles.AsReadOnly();
    }
}
