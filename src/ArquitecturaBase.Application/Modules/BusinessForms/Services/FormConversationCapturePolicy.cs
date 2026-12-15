using System.Globalization;
using System.Text.Json;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services;

/// <summary>
/// A response a person loaded conversing through a channel (AB-338), through the common capture: BusinessForms builds the offer of the
/// catalogs from the answers, with the options chosen in them, as a response loaded in the app. A saved receipt is answered before that, so
/// a catalog that changed after saving does not turn the retry into an error.
/// </summary>
internal sealed class FormConversationCapturePolicy(IBusinessFormRecordCaptureService capture, IFormEntryReader reader,
    FormEntryCatalogPolicy catalogs, FormEntryVersionPolicy describer)
{
    public async Task<StructuredRecordCaptureResponse> CaptureAsync(StructuredRecordCaptureRequest request, CancellationToken ct)
    {
        var sent = request with { Catalogs = null };
        if (await capture.FindExistingConversationAsync(sent, ct) is { } prior) return await PresentAsync(sent, prior, ct);
        var (offered, unoffered) = await OfferAsync(sent, ct);
        return await PresentAsync(sent, await capture.CaptureConversationAsync(offered, unoffered, ct), ct);
    }

    // AB-338, E4: what the channel says of a saved response, as a response loaded in the app says it: its number with the form's prefix,
    // where the app shows it and whether a rule asked for its approval.
    private async Task<StructuredRecordCaptureResponse> PresentAsync(StructuredRecordCaptureRequest request, StructuredRecordCaptureResponse captured,
        CancellationToken ct)
    {
        if (captured.State != "Completed" || captured.RecordId is not { } recordId || captured.Number is not { } number
            || await reader.FindDefinitionAsync(request.DefinitionId, null, ct) is not { } definition
            || await reader.FindOutcomeAsync(recordId, ct) is not { } outcome) return captured;
        return captured with
        {
            Presentation = new(definition.Prefix + "-" + number.ToString("D6", CultureInfo.InvariantCulture),
                FormAuthoringSummaryPolicy.RecordPath(request.DefinitionId, recordId), FormEntryRecorder.State(outcome) == "PendingApproval"),
        };
    }

    // The request with the offer of its catalogs, or why it could not be built. Without the version, or without the form, there is
    // nothing to offer: the capture rejects it.
    private async Task<(StructuredRecordCaptureRequest Request, Error? Unoffered)> OfferAsync(StructuredRecordCaptureRequest sent,
        CancellationToken ct)
    {
        if ((await reader.FindDefinitionAsync(sent.DefinitionId, sent.VersionId, ct))?.Version is not { } version) return (sent, null);
        var schema = FormDraftPolicy.Read<FormVersionSchema>(version.SchemaJson);
        var culture = await describer.CultureAsync(sent.DefinitionId, version, schema, sent.PresentationCulture ?? version.Culture, ct);
        var (chosen, items) = Chosen(schema, sent.Answers);
        var offers = await catalogs.OffersAsync(sent.ActorUserId, schema, chosen, culture, version.Culture, ct, items);
        var presented = sent with { PresentationCulture = culture };
        return offers.IsFailure ? (presented, offers.Error)
            : (presented with { Catalogs = offers.Value.Count == 0 ? null : offers.Value }, null);
    }

    // The options chosen in catalog questions, loose and by item of the block, from the answers in the capture's shape. What cannot be
    // read is not offered: the capture rejects it.
    internal static (Dictionary<Guid, IReadOnlyList<Guid>> Chosen, List<IReadOnlyDictionary<Guid, Guid>> Items) Chosen(
        FormVersionSchema schema, IReadOnlyDictionary<string, string> answers)
    {
        var chosen = new Dictionary<Guid, IReadOnlyList<Guid>>();
        var items = new List<IReadOnlyDictionary<Guid, Guid>>();
        foreach (var question in schema.Questions)
        {
            if (!answers.TryGetValue(question.Key, out var answer)) continue;
            if (question.Type == "group")
            {
                var block = schema.Questions.SkipWhile(value => value.FieldId != question.FieldId).Skip(1)
                    .TakeWhile(value => value.Repeated == true).Where(value => value.Source?.Catalog is not null).ToArray();
                foreach (var item in Array(answer))
                    items.Add(block.Where(value => item.ValueKind == JsonValueKind.Object && item.TryGetProperty(value.Key, out var choice)
                            && choice.ValueKind == JsonValueKind.String && Guid.TryParseExact(choice.GetString(), "D", out _))
                        .ToDictionary(value => value.FieldId, value => Guid.ParseExact(item.GetProperty(value.Key).GetString()!, "D")));
                continue;
            }
            if (question.Source?.Catalog is null) continue;
            var ids = question.Type == "multiChoice"
                ? Array(answer).Select(value => value.ValueKind == JsonValueKind.String ? value.GetString() : null)
                : [answer];
            var parsed = ids.Select(value => Guid.TryParseExact(value, "D", out var id) ? id : (Guid?)null).ToArray();
            if (parsed.Length > 0 && parsed.All(id => id is not null)) chosen[question.FieldId] = parsed.Select(id => id!.Value).ToArray();
        }
        return (chosen, items);
    }

    private static JsonElement[] Array(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Array
                ? document.RootElement.EnumerateArray().Select(value => value.Clone()).ToArray() : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
