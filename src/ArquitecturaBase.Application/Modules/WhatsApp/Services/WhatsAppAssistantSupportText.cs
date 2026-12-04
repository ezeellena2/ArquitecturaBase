using System.Globalization;
using ArquitecturaBase.Application.Common.Formatting;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Resources;
using ArquitecturaBase.Domain.Assistant;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

/// <summary>
/// Fixed localized messages for a proposed support request, its missing datum, and «Crear pedido» in the WhatsApp automatic assistant (SO70).
/// </summary>
internal static class WhatsAppAssistantSupportText
{
    private const int MaximumBody = 1024;

    public static WhatsAppAssistantTerminalResponse? FromProposal(
        Guid requestId,
        Guid proposalId,
        SupportRequestProposalPayload payload,
        int photoCount,
        string culture)
    {
        ArgumentNullException.ThrowIfNull(payload);
        if (requestId == Guid.Empty || proposalId == Guid.Empty || culture is not ("es" or "en")) return null;

        if (!payload.IsComplete)
        {
            return payload.Missing switch
            {
                SupportRequestProposalPayload.MissingDescription => new(
                    proposalId,
                    Text(payload.Kind == SupportRequestProposalPayload.ImprovementKind ? "SupportAskWhatNeeded" : "SupportAskWhatHappened", culture),
                    culture)
                {
                    AwaitsAnswer = true,
                },
                SupportRequestProposalPayload.MissingKind => new(
                    proposalId,
                    Text("SupportAskKind", culture),
                    culture)
                {
                    AwaitsAnswer = true,
                    Buttons =
                    [
                        new(WhatsAppAssistantSupportReplyCodec.EncodeKind(requestId, WhatsAppAssistantSupportReplyCodec.Problem), Text("SupportKindProblemButton", culture), 0),
                        new(WhatsAppAssistantSupportReplyCodec.EncodeKind(requestId, WhatsAppAssistantSupportReplyCodec.Improvement), Text("SupportKindImprovementButton", culture), 0),
                    ],
                },
                _ => null,
            };
        }

        if (!payload.TryGetKind(out var kind) || string.IsNullOrWhiteSpace(payload.Title) || string.IsNullOrWhiteSpace(payload.Description))
        {
            return null;
        }

        var title = payload.Title.Trim();
        var description = payload.Description.Trim();
        var body = FormatBody(kind, title, description, photoCount, culture);
        if (body.Length > MaximumBody)
        {
            var excess = body.Length - MaximumBody;
            var cut = Math.Max(0, description.Length - excess - 1);
            if (cut > 0 && char.IsHighSurrogate(description[cut - 1])) cut--;
            body = FormatBody(kind, title, description[..cut] + "…", photoCount, culture);
        }

        return new(proposalId, body, culture)
        {
            Buttons =
            [
                new(WhatsAppAssistantSupportReplyCodec.Encode(requestId, proposalId, WhatsAppAssistantSupportReplyCodec.Create), Text("SupportCreateButton", culture), 0),
                new(WhatsAppAssistantSupportReplyCodec.Encode(requestId, proposalId, WhatsAppAssistantSupportReplyCodec.Change), Text("AuthoringChange", culture), 0),
            ],
        };
    }

    public static string FromCreationResult(
        Result<SupportRequestCreatedResponse> result,
        string culture,
        string timeZoneId,
        Uri publicOrigin,
        DateTimeOffset nowUtc)
    {
        if (result.IsSuccess)
        {
            var link = Link(publicOrigin, result.Value.RequestId);
            return !string.IsNullOrWhiteSpace(result.Value.TicketKey)
                ? Text("SupportCreatedWithKey", culture, result.Value.TicketKey, link)
                : Text("SupportCreatedWithoutKey", culture, link);
        }

        if (SupportRequestChannelErrors.TryGetAlreadyCreated(result.Error, out var existingId, out var existingKey))
        {
            return !string.IsNullOrWhiteSpace(existingKey)
                ? Text("SupportAlreadyCreatedWithKey", culture, existingKey)
                : Text("SupportAlreadyCreatedWithoutKey", culture, Link(publicOrigin, existingId));
        }

        if (SupportRequestChannelErrors.TryGetRateLimit(result.Error, out var limitPerHour, out var retryAfterSeconds))
        {
            var zone = TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out var found) ? found : TimeZoneInfo.Utc;
            var retryAtLocal = TimeZoneInfo.ConvertTime(nowUtc.AddSeconds(retryAfterSeconds), zone);
            return Text("SupportRateLimited", culture, DisplayNumbers.Number(limitPerHour, culture), retryAtLocal.ToString("HH:mm", CultureInfo.InvariantCulture));
        }

        if (result.Error.Code == SupportRequestChannelErrors.ForbiddenCode || result.Error.Type == ErrorType.Forbidden)
        {
            return Text("SupportNoPermission", culture);
        }

        return Text("SupportNotCreated", culture);
    }

    public static string Text(string key, string culture, params object[] values) =>
        values.Length == 0
            ? AssistantTerminalTexts.Get(key, culture)
            : string.Format(CultureInfo.InvariantCulture, AssistantTerminalTexts.Get(key, culture), values);

    private static string Link(Uri publicOrigin, Guid requestId) =>
        new Uri(publicOrigin, $"soporte/{requestId:D}").AbsoluteUri;

    private static string FormatBody(SupportRequestKind kind, string title, string description, int photoCount, string culture)
    {
        var problem = kind == SupportRequestKind.Problem;
        var header = Text(problem ? "SupportProposalProblemHeader" : "SupportProposalImprovementHeader", culture);
        var details = Text(problem ? "SupportProposalWhatHappened" : "SupportProposalWhatNeeded", culture, description);
        var footer = Text("SupportProposalFooter", culture);
        return photoCount > 0
            ? string.Join("\n", header, "*" + title + "*", details, Text("SupportProposalPhotos", culture, DisplayNumbers.Number(photoCount, culture)), footer)
            : string.Join("\n", header, "*" + title + "*", details, footer);
    }
}
