using System.Security.Cryptography;
using System.Globalization;
using System.Text;
using System.Text.Json;
using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Configuration;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed partial class WhatsAppFlowReplyService(IWhatsAppFlowSessionReader sessions,
    IWhatsAppFlowReplyProtector replyProtector, WhatsAppFlowSessionVerifier sessionVerifier,
    IWhatsAppFlowProtector flowProtector, IStructuredRecordSink records,
    IWhatsAppFlowReplyStateService stateService,
    ILogger<WhatsAppFlowReplyService> logger, WhatsAppFlowMediaRecorder mediaClient) : IWhatsAppFlowReplyService
{
    internal const int BatchSize = 50;

    /// <summary>Cuándo se mira de nuevo una respuesta que quedó pendiente después de fallar: la revisión de Wolverine.</summary>
    internal static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(30);

    public async Task<TimeSpan?> ProcessPendingAsync(CancellationToken cancellationToken)
    {
        OperationLog.Handling(logger, "ProcessWhatsAppFlowReplies");
        var pending = await sessions.ListPendingFlowRepliesAsync(BatchSize, cancellationToken);
        foreach (var message in pending)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await mediaClient.WithinDeadlineAsync(ct => ProcessOneAsync(message, ct), cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                LogReplyProcessingFailed(logger, exception.GetType().Name);
                await stateService.RegisterFailureAsync(message.WaMessageId, null, cancellationToken);
            }
        }
        OperationLog.Handled(logger, "ProcessWhatsAppFlowReplies");

        if (pending.Count == 0)
        {
            return null;
        }

        // ADR 0039: sin un bucle que vuelva a pasar, la vuelta dice si hace falta otra. Un lote lleno sigue enseguida; lo que
        // quedó pendiente después de fallar se mira de nuevo más tarde, hasta el tope de fallas de cada respuesta.
        var left = await sessions.ListPendingFlowRepliesAsync(1, cancellationToken);
        return left.Count == 0 ? null : pending.Count >= BatchSize ? TimeSpan.Zero : RetryDelay;
    }

    private async Task ProcessOneAsync(WhatsAppPendingFlowReplyRow message, CancellationToken cancellationToken)
    {
        string json;
        try { json = replyProtector.Read(message.WaMessageId, message.ContactId, message.ProtectedResponse); }
        catch (Exception exception) when (exception is CryptographicException or DecoderFallbackException or InvalidOperationException)
        {
            await stateService.MarkProcessedAsync(message.WaMessageId, null, WhatsAppFlowCaptureState.Unrecognized, null, null, null, cancellationToken);
            return;
        }
        if (!TryReadResponse(json, out var token, out var answers, out var arrayValues, out var responseTooLarge))
        {
            await stateService.MarkProcessedAsync(message.WaMessageId, null, WhatsAppFlowCaptureState.Rejected, null, null,
                FlowErrors.InvalidValue.Code, cancellationToken);
            return;
        }

        var tokenBytes = Encoding.UTF8.GetBytes(token);
        string tokenHash;
        try { tokenHash = Convert.ToHexStringLower(SHA256.HashData(tokenBytes)); }
        finally { CryptographicOperations.ZeroMemory(tokenBytes); }

        var session = await sessions.FindReplySessionAsync(message.ContactId, tokenHash, cancellationToken);
        if (session is null)
        {
            await stateService.MarkProcessedAsync(message.WaMessageId, null,
                responseTooLarge ? WhatsAppFlowCaptureState.Rejected : WhatsAppFlowCaptureState.Unrecognized,
                null, null, responseTooLarge ? FlowErrors.ResponseTooLarge.Code : null, cancellationToken);
            return;
        }
        if (responseTooLarge)
        {
            await stateService.MarkProcessedAsync(message.WaMessageId, session.SessionId, WhatsAppFlowCaptureState.Rejected,
                null, null, FlowErrors.ResponseTooLarge.Code, cancellationToken);
            return;
        }
        if (session.CaptureState is WhatsAppFlowCaptureState.Rejected or WhatsAppFlowCaptureState.Unrecognized)
        {
            await stateService.MarkProcessedAsync(message.WaMessageId, session.SessionId, session.CaptureState, null, null,
                session.CaptureErrorCode ?? FlowErrors.InvalidValue.Code, cancellationToken, session.RejectedQuestion);
            return;
        }

        WhatsAppFlowProjection projection;
        try
        {
            projection = flowProtector.ReadProjection(session.OperationId, session.BindingId, session.VersionId,
                session.Culture, session.ProtectedProjection);
        }
        catch (CryptographicException)
        {
            await stateService.MarkProcessedAsync(message.WaMessageId, session.SessionId, WhatsAppFlowCaptureState.Unrecognized, null, null, null, cancellationToken);
            return;
        }
        catch (Exception exception) when (exception is InvalidOperationException or JsonException)
        {
            // H25: another version wrote this projection (a newer format, or a member this one does not know): the reply waits, with
            // its send open, for a copy that reads it, up to the failures of a reply.
            await stateService.RegisterFailureAsync(message.WaMessageId, session.SessionId, cancellationToken);
            return;
        }
        var verified = sessionVerifier.VerifyReply(session, token, projection);
        if (verified.IsFailure)
        {
            await stateService.MarkProcessedAsync(message.WaMessageId, session.SessionId, WhatsAppFlowCaptureState.Unrecognized, null, null, null, cancellationToken);
            return;
        }
        // The reply belongs to its session, but this app cannot read its projection (H25: another version may): it waits, with its send
        // open, up to the failures of a reply, and then it is not saved, with the usual notice.
        if (!ProjectionIsWellFormed(projection))
        {
            await stateService.RegisterFailureAsync(message.WaMessageId, session.SessionId, cancellationToken, FlowErrors.InvalidValue.Code);
            return;
        }

        var assistant = sessionVerifier.ReadReplyAssistant(session);
        if (assistant.IsFailure)
        {
            // A different message cannot recover private content after retention or change a completed session.
            await stateService.MarkProcessedAsync(message.WaMessageId,
                session.CaptureState == WhatsAppFlowCaptureState.Completed ? null : session.SessionId,
                WhatsAppFlowCaptureState.Unrecognized, null, null, null, cancellationToken);
            return;
        }
        // H13: the retention cleared the point the send kept; a reply Meta delivers after that is not captured without it.
        if (WhatsAppFlowLocationPolicy.Question(projection) is not null && session.LocationState == WhatsAppFlowLocationState.Received
            && (session.LocationLatitude is null || session.LocationLongitude is null))
        {
            await stateService.MarkProcessedAsync(message.WaMessageId,
                session.CaptureState == WhatsAppFlowCaptureState.Completed ? null : session.SessionId,
                WhatsAppFlowCaptureState.Unrecognized, null, null, null, cancellationToken);
            return;
        }
        var payload = verified.Value;

        // BusinessForms owns its own UoW. If this process dies before the WhatsApp marker below, the same session
        // receipt makes the next attempt return the original record without allocating another number.
        var decoded = DecodeAnswers(projection, answers, arrayValues, payload.Catalogs ?? [], session.Culture);
        if (decoded.IsFailure && decoded.Error.Code == FlowErrors.NumberAmbiguous.Code)
        {
            // F1: a number that reads two ways is an error of its question, answered as a fixed validation: the reason and the form again,
            // with what the person sent and the mark. The raw answers go back as sent; the prefill takes what it reads.
            var fieldId = decoded.Error.Metadata?.GetValueOrDefault("fieldId") as Guid?;
            var ambiguous = new StructuredRecordCaptureResponse("Rejected", null, null, decoded.Error.Code, fieldId) { FixedValidation = true };
            await MarkCaptureAsync(message, session, ambiguous, payload.Catalogs, projection, cancellationToken,
                new WhatsAppFlowRejection(ambiguous, answers, projection, payload, assistant.Value));
            return;
        }
        if (decoded.IsFailure)
        {
            await stateService.MarkProcessedAsync(message.WaMessageId, session.SessionId, WhatsAppFlowCaptureState.Rejected,
                null, null, decoded.Error.Code, cancellationToken);
            return;
        }
        AddSendAnswers(projection, session, decoded.Value);

        var fileArrays = arrayValues.Where(pair => projection.Mapping.Any(field => field.Key == pair.Key
            && field.Type is "photo" or "document")).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        var files = WhatsAppFlowMediaPolicy.Decode(projection, answers, fileArrays, assistant.Value?.Server?.File?.FieldId);
        if (files.IsFailure)
        {
            await stateService.MarkProcessedAsync(message.WaMessageId, session.SessionId, WhatsAppFlowCaptureState.Rejected,
                null, null, files.Error.Code, cancellationToken, WhatsAppFlowMediaPolicy.QuestionLabel(projection, files.Error.Metadata?.GetValueOrDefault("fieldId") as Guid?));
            return;
        }
        // Task 9 of the documents: the document the send carries goes to its question when the person did not choose another; its bytes
        // come below from this module's own copy, without Meta.
        var serverFile = ServerFile(projection, assistant.Value, files.Value);
        IReadOnlyList<StructuredRecordFileInput> inputs = serverFile is null ? files.Value
            : [.. files.Value, new StructuredRecordFileInput(serverFile.FieldId, 0, serverFile.StorageKey,
                projection.Mapping.Single(field => field.FieldId == serverFile.FieldId).Type, serverFile.Name, serverFile.ContentType, serverFile.Sha256)];
        var captureRequest = new StructuredRecordCaptureRequest(session.SessionId,
            session.DefinitionId, session.VersionId, session.UserId, message.OccurredAtUtc, decoded.Value, payload.Catalogs, inputs, assistant.Value?.Origin)
        { PresentationCulture = session.Culture };
        try
        {
            if (!session.IsCurrentActiveRecipient || message.OccurredAtUtc >= session.ExpiresAtUtc)
            {
                var prior = await records.FindExistingReceiptAsync(captureRequest, cancellationToken);
                if (prior is null)
                {
                    await stateService.MarkProcessedAsync(message.WaMessageId, session.SessionId,
                        WhatsAppFlowCaptureState.Unrecognized, null, null, null, cancellationToken);
                    return;
                }
                await MarkCaptureAsync(message, session, prior, payload.Catalogs, projection, cancellationToken);
                return;
            }

            if (inputs.Count > 0)
            {
                var prior = await records.FindExistingReceiptAsync(captureRequest, cancellationToken);
                if (prior is not null)
                {
                    // Review of task 9c: a reply that arrived in time is answered as by its capture, whose receipt says it again.
                    await MarkCaptureAsync(message, session, prior, payload.Catalogs, projection, cancellationToken,
                        new WhatsAppFlowRejection(prior, captureRequest.Answers, projection, payload, assistant.Value));
                    return;
                }
                await stateService.MarkDownloadingAsync(message.WaMessageId, session.SessionId, inputs.Count, cancellationToken);
                var downloaded = new List<StructuredRecordFileInput>();
                long totalBytes = 0;
                foreach (var file in inputs)
                {
                    var content = serverFile is not null && file.SourceId == serverFile.StorageKey && file.FieldId == serverFile.FieldId
                        ? await mediaClient.ReadServerFileAsync(serverFile, cancellationToken)
                        : await mediaClient.DownloadAsync(file.SourceId, file.ContentType, file.Sha256, cancellationToken);
                    if (content.IsFailure)
                    {
                        if (WhatsAppMediaErrors.MayPass(content.Error))
                            await stateService.RegisterFailureAsync(message.WaMessageId, session.SessionId, cancellationToken, content.Error.Code, WhatsAppFlowMediaPolicy.QuestionLabel(projection, file.FieldId));
                        else
                            await stateService.MarkProcessedAsync(message.WaMessageId, session.SessionId, WhatsAppFlowCaptureState.Rejected, null, null, content.Error.Code, cancellationToken, WhatsAppFlowMediaPolicy.QuestionLabel(projection, file.FieldId));
                        return;
                    }
                    totalBytes += content.Value.Content.LongLength;
                    if (totalBytes > 100L * 1024 * 1024)
                    {
                        await stateService.MarkProcessedAsync(message.WaMessageId, session.SessionId, WhatsAppFlowCaptureState.Rejected, null, null,
                            ArquitecturaBase.Domain.Files.FileErrors.TooLarge.Code, cancellationToken);
                        return;
                    }
                    downloaded.Add(file with { Content = content.Value.Content });
                }
                captureRequest = captureRequest with { Files = downloaded };
            }
            var captured = await records.CaptureAsync(captureRequest, cancellationToken);
            if (captured.State is "Unavailable")
            {
                await stateService.RegisterFailureAsync(message.WaMessageId, session.SessionId, cancellationToken);
                return;
            }
            // Task 9c: a capture (or its replay, which says it again) that found a fixed validation or a repetition is answered in the unit
            // of work that marks the reply, once: a reply already marked or answered queues nothing again.
            await MarkCaptureAsync(message, session, captured, payload.Catalogs, projection, cancellationToken,
                new WhatsAppFlowRejection(captured, captureRequest.Answers, projection, payload, assistant.Value));
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogReplyProcessingFailed(logger, exception.GetType().Name);
            await stateService.RegisterFailureAsync(message.WaMessageId, session.SessionId, cancellationToken);
        }
    }

    private async Task MarkCaptureAsync(WhatsAppPendingFlowReplyRow message, WhatsAppFlowReplySessionRow session,
        StructuredRecordCaptureResponse capture, IReadOnlyList<StructuredFormCatalogOffer>? catalogs, WhatsAppFlowProjection projection, CancellationToken cancellationToken,
        WhatsAppFlowRejection? rejection = null)
    {
        var state = capture.State == "Completed" ? WhatsAppFlowCaptureState.Completed : WhatsAppFlowCaptureState.Rejected;
        var displayNumber = capture.State == "Completed" && capture.Number is { } number
            ? session.Prefix + "-" + number.ToString("D6", CultureInfo.InvariantCulture) : null;
        await stateService.MarkProcessedAsync(message.WaMessageId, session.SessionId, state,
            capture.RecordId, displayNumber, capture.ErrorCode, cancellationToken,
            catalogs?.SingleOrDefault(offer => offer.FieldId == capture.RejectedFieldId)?.Label
                ?? WhatsAppFlowMediaPolicy.QuestionLabel(projection, capture.RejectedFieldId),
            state == WhatsAppFlowCaptureState.Rejected ? rejection : null);
    }

    private static bool TryReadResponse(string json, out string token, out IReadOnlyDictionary<string, string> answers, out IReadOnlyDictionary<string, string> arrays,
        out bool responseTooLarge)
    {
        token = "";
        answers = new Dictionary<string, string>();
        arrays = new Dictionary<string, string>();
        responseTooLarge = false;
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 4 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return false;
            if (root.TryGetProperty(WhatsAppFlowProfile.ResponseErrorProperty, out var responseError))
            {
                if (responseError.ValueKind != JsonValueKind.String
                    || responseError.GetString() != WhatsAppFlowProfile.ResponseTooLargeError
                    || root.EnumerateObject().Any(property => property.Name is not ("flow_token" or WhatsAppFlowProfile.ResponseErrorProperty))) return false;
                if (root.TryGetProperty("flow_token", out var oversizedToken))
                {
                    if (oversizedToken.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(oversizedToken.GetString())
                        || oversizedToken.GetString()!.Length > 128) return false;
                    token = oversizedToken.GetString()!;
                }
                responseTooLarge = true;
                return true;
            }
            if (!root.TryGetProperty("flow_token", out var tokenValue)
                || tokenValue.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(tokenValue.GetString())) return false;
            token = tokenValue.GetString()!;
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            var arrayValues = new Dictionary<string, string>(StringComparer.Ordinal);
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in root.EnumerateObject())
            {
                if (!names.Add(property.Name)) return false;
                if (property.Name == "flow_token") continue;
                if (property.Value.ValueKind == JsonValueKind.Array)
                {
                    arrayValues.Add(property.Name, property.Value.GetRawText());
                    continue;
                }
                if (!property.Name.StartsWith("field_", StringComparison.Ordinal)
                    || property.Value.ValueKind is not (JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)) return false;
                values.Add(property.Name, property.Value.ValueKind == JsonValueKind.String
                    ? property.Value.GetString()! : property.Value.GetRawText());
            }
            answers = values;
            arrays = arrayValues;
            return true;
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException) { return false; }
    }

    private static bool ProjectionIsWellFormed(WhatsAppFlowProjection projection)
    {
        // The block does not count among the 40 questions.
        if (projection.Format != 1 || projection.Mapping.Count(field => field.Type != "group") > 40 || projection.Mapping.Count > 41
            || projection.Culture is not ("es" or "en")) return false;
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var fieldIds = new HashSet<Guid>();
        return projection.Mapping.All(field => field.FieldId != Guid.Empty
            && field.Key == "field_" + field.FieldId.ToString("N")
            && keys.Add(field.Key) && fieldIds.Add(field.FieldId)
            && field.Type is "shortText" or "longText" or "decimal" or "date" or "boolean" or "choice" or "multiChoice" or "photo" or "document" or "group" or "location")
            && WhatsAppFlowRowsCodec.IsWellFormed(projection.Mapping);
    }

    /// <summary>
    /// Task 9 of the documents: the file the send carries (a received document's own copy) for its question of a photo or a document,
    /// only when the person sent none for it, which replaces it.
    /// </summary>
    private static WhatsAppFlowServerFile? ServerFile(WhatsAppFlowProjection projection, WhatsAppFlowAssistantContent? content,
        IReadOnlyList<StructuredRecordFileInput> sent) =>
        content?.Server?.File is { } file && sent.All(input => input.FieldId != file.FieldId)
        && projection.Mapping.SingleOrDefault(field => field.FieldId == file.FieldId) is { Type: "photo" or "document", Files: not null } ? file : null;

    /// <summary>
    /// What the send itself adds at capture to what the person sent in the Flow: the one place for a datum the send keeps, apart from
    /// its logic. Today the location question takes the point received before the Flow (W1-A); without it, the owner decides as with
    /// any unanswered question.
    /// </summary>
    private static void AddSendAnswers(WhatsAppFlowProjection projection, WhatsAppFlowReplySessionRow session, Dictionary<string, string> answers)
    {
        if (WhatsAppFlowLocationPolicy.Question(projection) is { } location
            && WhatsAppFlowLocationPolicy.Answer(session.LocationState, session.LocationLatitude, session.LocationLongitude) is { } point)
            answers[location.Key] = point;
    }

    private static Result<Dictionary<string, string>> DecodeAnswers(WhatsAppFlowProjection projection,
        IReadOnlyDictionary<string, string> answers, IReadOnlyDictionary<string, string> arrays,
        IReadOnlyList<StructuredFormCatalogOffer> catalogs, string culture)
    {
        if (arrays.Keys.Any(key => !projection.Mapping.Any(field => field.Key == key
            && field.Type is "photo" or "document" or "multiChoice"))) return FlowErrors.InvalidValue;
        var decoded = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var field in projection.Mapping)
        {
            // The block and its questions arrive per item, under their suffixes.
            if (field.Type is "photo" or "document" or "group" || field.Repeated == true) continue;
            // r13: the owner computes a calculation, which the Flow never sends (CA1-A); what was written in a question its
            // condition hides now is left out, as the app does not send it (CO1-A).
            // W1-A: neither does the Flow send a location, which the send asked for before it.
            if (field.Calculated == true || field.Type == "location")
            {
                if (answers.ContainsKey(field.Key) || arrays.ContainsKey(field.Key)) return FlowErrors.InvalidValue;
                continue;
            }
            if (field.ShowWhen is { } showWhen && !(projection.Mapping.FirstOrDefault(other => other.FieldId == showWhen.FieldId) is { } controller
                && decoded.TryGetValue(controller.Key, out var shownBy) && showWhen.Values.Contains(shownBy, StringComparer.Ordinal))) continue;
            if (field.Type == "multiChoice" && answers.ContainsKey(field.Key)) return FlowErrors.InvalidValue;
            (field.Type == "multiChoice" ? arrays : answers).TryGetValue(field.Key, out var raw);
            var value = WhatsAppFlowValueCodec.Decode(WhatsAppFlowValueCodec.ForReply(field, catalogs), raw, culture);
            if (value.IsFailure)
                return value.Error == FlowErrors.NumberAmbiguous ? ArquitecturaBase.Domain.Files.FileErrors.AtField(value.Error, field.FieldId) : FlowErrors.InvalidValue;
            if (WhatsAppFlowValueCodec.Canonical(value.Value) is { } canonical) decoded[field.Key] = canonical;
        }
        var rows = WhatsAppFlowRowsCodec.Decode(projection.Mapping, answers, catalogs, culture);
        if (rows.IsFailure) return rows.Error;
        if (rows.Value is { } items) decoded[projection.Mapping.Single(field => field.Type == "group").Key] = items;

        foreach (var answer in answers)
            if (!projection.Mapping.Any(field => field.Key == answer.Key) && !WhatsAppFlowRowsCodec.IsRowKey(projection.Mapping, answer.Key))
                decoded[answer.Key] = answer.Value;
        return decoded;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "A WhatsApp Flow reply could not be processed; a bounded retry is recorded ({ExceptionType}).")]
    private static partial void LogReplyProcessingFailed(ILogger logger, string exceptionType);
}
