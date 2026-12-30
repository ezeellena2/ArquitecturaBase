using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Files;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SkiaSharp;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

// Task 9 of the documents with PostgreSQL: a PDF with its request goes from the signed webhook to its reading and to an interpretation that
// carries it with the documents' capabilities; its proposal goes to the inbox and the doubt asks with three buttons, which the reader takes
// back as the latest document question; «Otro» leaves it for the team. A document not recognized offers a list kept with its button. Meta's
// download and the private storage are the probe's, the engine is the scenario's double and the inbox a neutral capturing owner.
[Collection(ApiTestGroup.Name)]
public sealed class WhatsAppAssistantDocumentIntegrationTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly StructuredDocumentReading Reading = new(StructuredDocumentReadability.Readable, null, "es", "Transferencia $ 150.000", false);

    [Fact]
    public async Task A_document_with_its_request_is_interpreted_with_its_reading_and_a_doubt_asks_and_another_leaves_it_for_the_team()
    {
        var probe = new WhatsAppDocumentProbe { Bytes = Pdf() };
        var clients = new StructuredDocumentFormChoice(Guid.NewGuid(), Guid.NewGuid(), "Pagos de clientes");
        var providers = new StructuredDocumentFormChoice(Guid.NewGuid(), Guid.NewGuid(), "Pagos a proveedores");
        var inbox = new CapturingStructuredDocumentChannel { ReadReply = new(null, StructuredDocumentReplyKind.Doubt) { Forms = [clients, providers] } };
        await using var host = await CreateAsync(probe, inbox);
        var person = await host.ContactAsync(Ct, automatic: true);
        var waMessageId = await ReceiveAsync(host, person, probe, "Cargalo en pagos");

        var operation = await ReadAndInterpretAsync(host, waMessageId);

        var message = await MessageAsync(host, waMessageId);
        Assert.Equal("Cargalo en pagos", operation.Text);
        Assert.Equal(($"whatsapp/documents/{message.Id:N}.pdf", AssistantAttachmentKind.Document, Reading),
            (operation.Attachment!.StorageKey, operation.Attachment.Kind, operation.Attachment.Document!.Reading));
        Assert.Equal(StructuredContinuation.Document, operation.Context.AllowedCapabilities.TakeLast(2));
        Assert.Contains(new AssistantCapabilityReference("forms.authoring.propose-form", 2), operation.Context.AllowedCapabilities);
        Assert.Equal((Guid?)message.Id, (await ReferenceAsync(host, operation.RequestId)).AttachmentMessageId);

        var proposal = await CompleteAsync(host, person, operation);

        var registered = inbox.Registrations.Single(request => request.Reading is not null);
        Assert.Equal(("whatsapp", message.Id.ToString("N"), person.RecipientId, proposal.Id, Reading),
            (registered.ChannelId, registered.SourceId, registered.SenderUserId, registered.Proposal!.Id, registered.Reading));
        Assert.Equal(host.Clock.GetUtcNow().UtcDateTime.AddHours(24), registered.ReplyExpiresAtUtc);
        var reference = await ReferenceAsync(host, operation.RequestId);
        var question = await OutgoingAsync(host, reference.OutgoingId!.Value);
        Assert.Equal((WhatsAppOutgoingMessageKind.QuickReplies, "¿Qué es este documento?"), (question.Kind, question.Body));
        Assert.Equal(["Pagos de clientes", "Pagos a proveedores", "Otro"], question.QuickReplies.Select(reply => reply.Title));
        Assert.Equal(operation.RequestId, await host.ScopeAsync(services =>
            services.GetRequiredService<IWhatsAppAssistantReader>().FindLatestDocumentRequestAsync(person.ContactId, Ct)));

        // «Otro»: it stays for the team, with its fixed text, without another interpretation.
        var submits = host.Operations.SubmitRequests.Count;
        var tap = await TapAsync(host, person.ContactId, question.QuickReplies[2].Id, "Otro");
        await ProcessAsync(host);

        var other = Assert.Single(inbox.Others);
        Assert.Equal((message.Id.ToString("N"), person.RecipientId, "es"), (other.SourceId, other.SenderUserId, other.Culture));
        var reply = await ReplyAsync(host, person.ContactId, tap);
        Assert.Equal("Listo, lo dejé para que lo revise el equipo. Si hace falta, te escriben por acá.", reply.Body);
        Assert.Equal(submits, host.Operations.SubmitRequests.Count);
        Assert.NotNull((await MessageByIdAsync(host, tap)).AssistantProcessedAtUtc);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    public async Task A_current_unsendable_tap_leaves_the_document_for_review_and_answers_once(int position, bool handoff)
    {
        var probe = new WhatsAppDocumentProbe { Bytes = Pdf() };
        await using var host = await CreateWithInboxAsync(probe);
        if (!handoff) await DisableHandoffAsync(host);
        var person = await host.ContactAsync(Ct, automatic: true);
        var proposal = await host.Host.Services.GetRequiredService<SeedDocumentProposal>()(host.Host, host.FirstOperator, person.RecipientId, true, position == 0, Ct);
        var message = await ReceiveAsync(host, person, probe, "Cargalo");
        host.Clock.Advance(WhatsAppAssistantReplyPolicy.BurstLimit);
        var operation = await ReadAndInterpretAsync(host, message);
        await CompleteAsync(host, person, operation, proposal);
        var question = await ReferenceAsync(host, operation.RequestId);
        var option = (await OutgoingAsync(host, question.OutgoingId!.Value)).QuickReplies[position];
        var tap = await TapAsync(host, person.ContactId, option.Id, option.Title);
        await ProcessDocumentTapAsync(host, person.ContactId);
        await ProcessDocumentTapAsync(host, person.ContactId);
        var answer = await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppAssistantRequest>()
            .AsNoTracking().SingleAsync(row => row.SourceMessageId == tap, Ct));
        using var reader = host.Client(await host.OperatorAsync(["formdocuments.read"], Ct));
        var item = await InboxItemAsync(reader, person);
        Assert.Equal(option.Title, item.GetProperty("form").GetProperty("name").GetString());
        Assert.True(item.GetProperty("forReview").GetBoolean());
        using var detail = await reader.GetAsync($"/api/forms/documents/{item.GetProperty("id").GetGuid()}", Ct);
        var history = (await detail.ReadJsonAsync()).GetProperty("history");
        Assert.Equal(2, history.GetArrayLength());
        Assert.Equal("notSendable", history[1].GetProperty("detail").GetString());
        Assert.DoesNotContain(tap.ToString(), history.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(proposal.Id, answer.ProposalId);
        var reply = await OutgoingAsync(host, answer.OutgoingId!.Value);
        Assert.Equal(handoff, reply.IsAssistantHandoff);
        if (!handoff) Assert.Equal("No pude cargar tu documento por WhatsApp.", reply.Body);
    }

    [Fact]
    public async Task A_silent_tap_without_a_proposal_leaves_a_historical_question_open()
    {
        var probe = new WhatsAppDocumentProbe { Bytes = Pdf() };
        await using var host = await CreateWithInboxAsync(probe);
        await DisableHandoffAsync(host);
        var person = await host.ContactAsync(Ct, automatic: true);
        var proposal = await host.Host.Services.GetRequiredService<SeedDocumentProposal>()(host.Host, host.FirstOperator, person.RecipientId, true, true, Ct);
        var message = await ReceiveAsync(host, person, probe, "Cargalo");
        host.Clock.Advance(WhatsAppAssistantReplyPolicy.BurstLimit);
        var operation = await ReadAndInterpretAsync(host, message);
        await CompleteAsync(host, person, operation, proposal);
        var question = await ReferenceAsync(host, operation.RequestId);
        var options = (await OutgoingAsync(host, question.OutgoingId!.Value)).QuickReplies;
        var first = await TapAsync(host, person.ContactId, options[0].Id, options[0].Title);
        // Previous releases kept no choice when the first candidate was already selected and no handoff went out.
        await host.InTransactionAsync(async services =>
        {
            var tap = await services.GetRequiredService<IWhatsAppAssistantReader>().FindLatestDocumentTapAsync(person.ContactId, Ct);
            Assert.Equal(first, tap!.Id);
            var now = host.Clock.GetUtcNow().UtcDateTime;
            var silent = WhatsAppAssistantRequest.Create(Guid.CreateVersion7(), person.ContactId, first, question.ActorUserId!.Value,
                question.SubjectUserId, question.Kind, question.ModeRevision, question.LinkRevision, question.ContextJson!, now, question.ContentExpiresAtUtc);
            Assert.True(silent.CarryAttachment(question.AttachmentMessageId!.Value));
            Assert.True(silent.FinishWithoutReply(false, now));
            services.GetRequiredService<IWhatsAppAssistantRepository>().Add(silent);
            await services.GetRequiredService<WhatsAppAssistantAutomaticPolicy>().MarkChoiceAsync(tap, person.ContactId, Ct);
            return true;
        }, Ct);

        var later = await TapAsync(host, person.ContactId, options[2].Id, options[2].Title);
        await AssertChoiceAsync(host, question, later, null);
        await ProcessDocumentTapAsync(host, person.ContactId);
        await ProcessDocumentTapAsync(host, person.ContactId);
        Assert.Equal("Listo, lo dejé para que lo revise el equipo. Si hace falta, te escriben por acá.", (await ReplyAsync(host, person.ContactId, later)).Body);
        await AssertChoiceAsync(host, question, first, options[2].Title);
    }

    [Theory]
    [InlineData("skipped", 0, 2)]
    [InlineData("displaced", 1, 2)]
    [InlineData("displaced", 0, 2, true)]
    [InlineData("unreachable", 1, 2, true)]
    [InlineData("displaced", 0, 0)]
    [InlineData("displaced", 1, 1)]
    [InlineData("displaced", 0, 1)]
    [InlineData("displaced", 1, 0)]
    [InlineData("unreachable", 0, 2)]
    [InlineData("unreachable", 1, 2)]
    [InlineData("retry", 0, 2)]
    [InlineData("lookup", 1, 2)]
    [InlineData("expired", 0, 2)]
    [InlineData("revoked", 1, 1)]
    [InlineData("revoked", 0, 2)]
    [InlineData("inactive", 1, 0)]
    [InlineData("inactive", 0, 0)]
    public async Task Only_the_tap_committed_by_the_real_inbox_answers_the_question(string recovery, int position, int next, bool extracting = false)
    {
        var probe = new WhatsAppDocumentProbe { Bytes = Pdf() };
        await using var host = await CreateWithInboxAsync(probe);
        await DisableHandoffAsync(host);
        var person = await host.ContactAsync(Ct, automatic: true);
        var proposal = await host.Host.Services.GetRequiredService<SeedDocumentProposal>()(host.Host, host.FirstOperator, person.RecipientId, true, position == 0, Ct);
        var waMessageId = await ReceiveAsync(host, person, probe, "Cargalo");
        host.Clock.Advance(WhatsAppAssistantReplyPolicy.BurstLimit);
        var operation = await ReadAndInterpretAsync(host, waMessageId);
        await CompleteAsync(host, person, operation, proposal);
        var original = await ReferenceAsync(host, operation.RequestId);
        var question = await OutgoingAsync(host, original.OutgoingId!.Value);
        var option = question.QuickReplies[position];
        var second = question.QuickReplies[next];
        Assert.Equal("Otro", question.QuickReplies[2].Title);
        // The form expires 24 hours from registration. The tap opens its own, later reply window.
        host.Clock.Advance(TimeSpan.FromHours(1));
        var tapId = await TapAsync(host, person.ContactId, option.Id, option.Title);

        await CommitInboxChoiceAsync(host, person, tapId);
        var submits = host.Operations.SubmitRequests.Count;
        if (recovery is "revoked" or "inactive")
            await RemoveAccessAsync(host, person, recovery);
        if (recovery == "unreachable")
        {
            // A retry of the same choice while its notice can no longer go out.
            await host.InTransactionAsync(async services =>
            {
                await services.GetRequiredService<IUserRepository>().RemovePhoneAsync(person.RecipientId, Ct);
                return true;
            }, Ct);
        }
        if (recovery == "lookup") host.Operations.UnavailableRequestId = original.RequestId;
        if (recovery == "expired")
        {
            host.Clock.Advance(TimeSpan.FromHours(23));
            Assert.True(host.Clock.GetUtcNow().UtcDateTime < original.ContentExpiresAtUtc);
        }
        var notify = recovery is "lookup" or "expired" or "retry";
        if (notify || recovery == "unreachable")
        {
            await ProcessDocumentTapAsync(host, person.ContactId);
            host.Operations.UnavailableRequestId = null;
            await ProcessDocumentTapAsync(host, person.ContactId);
            Assert.Equal(1, await AnswersAsync(host, tapId));
        }

        var reviewerId = await host.OperatorAsync(["formdocuments.read", "formdocuments.review"], Ct);
        using var reviewer = host.Client(reviewerId);
        var extraction = Guid.NewGuid();
        if (extracting)
        {
            var before = await InboxItemAsync(reviewer, person);
            var (target, _) = await host.Host.Services.GetRequiredService<SeedDocumentExtraction>()(host.Host, host.FirstOperator, reviewerId, Ct);
            using var started = await reviewer.PutAsJsonAsync($"/api/forms/documents/{before.GetProperty("id").GetGuid()}/form",
                new { requestId = extraction, definitionId = target, expectedRevision = 2 }, Ct);
            Assert.Equal(HttpStatusCode.Accepted, started.StatusCode);
        }

        // Even a newer tap on the same button does not identify the message that the inbox applied.
        Guid? skipped = recovery == "skipped" ? await TapAsync(host, person.ContactId, option.Id, option.Title) : null;
        var later = await TapAsync(host, person.ContactId, second.Id, second.Title);
        await ProcessDocumentTapAsync(host, person.ContactId);
        await ProcessDocumentTapAsync(host, person.ContactId);
        var additional = host.Operations.SubmitRequests.Skip(submits);
        if (extracting) Assert.Equal(extraction, Assert.Single(additional).RequestId);
        else Assert.Empty(additional);
        Assert.NotNull((await MessageByIdAsync(host, later)).AssistantProcessedAtUtc);
        var item = await InboxItemAsync(reviewer, person);
        Assert.Equal(("proposed", extracting ? 3L : 2L, true), (item.GetProperty("state").GetString(), item.GetProperty("revision").GetInt64(),
            item.GetProperty("forReview").GetBoolean()));
        Assert.Equal(option.Title, item.GetProperty("form").GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.Null, item.GetProperty("replyExpiresAtUtc").ValueKind);
        using var detail = await reviewer.GetAsync($"/api/forms/documents/{item.GetProperty("id").GetGuid()}", Ct);
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        var body = await detail.ReadJsonAsync();
        if (extracting) Assert.Equal(extraction, body.GetProperty("extraction").GetProperty("requestId").GetGuid());
        var history = body.GetProperty("history");
        Assert.Equal(extracting ? 3 : 2, history.GetArrayLength());
        Assert.Equal([("received", "doubt"), ("formChosen", "notSendable")], history.EnumerateArray().Take(2)
            .Select(step => (step.GetProperty("kind").GetString(), step.GetProperty("detail").GetString())));
        if (extracting) Assert.Equal("extractionRequested", history[2].GetProperty("kind").GetString());
        Assert.DoesNotContain(tapId.ToString(), history.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(proposal.Id.ToString(), history.GetRawText(), StringComparison.OrdinalIgnoreCase);
        if (recovery is "revoked" or "inactive")
        {
            Assert.Equal(0, await AnswersAsync(host, tapId));
            Assert.Equal(0, await AnswersAsync(host, later));
            await AssertChoiceAsync(host, original, later, null);
            Assert.False(await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppOutgoingMessage>()
                .AnyAsync(row => row.ContactId == person.ContactId && row.Id != question.Id, Ct)));
            return;
        }
        var reply = await ReplyAsync(host, person.ContactId, later);
        Assert.Equal("Esa pregunta ya cambió. Usá la del último documento.", reply.Body);
        await AssertChoiceAsync(host, original, later, option.Title);
        Assert.False(await host.ScopeAsync(services => services.GetRequiredService<IStructuredDocumentDecisionSource>()
            .WasNotSendableAsync("whatsapp", original.AttachmentMessageId!.Value.ToString("N"), person.RecipientId, original.RequestId, Ct)));
        var answer = await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppAssistantRequest>()
            .AsNoTracking().SingleAsync(row => row.SourceMessageId == tapId, Ct));
        Assert.Equal(proposal.Id, answer.ProposalId);
        Assert.Equal(original.AttachmentMessageId, answer.AttachmentMessageId);
        using var reader = host.Client(host.FirstOperator);
        var thread = await ThreadAsync(reader, person.ContactId);
        Assert.Equal(option.Title, ThreadMessage(thread, tapId).GetProperty("body").GetString());
        Assert.Equal(second.Title, ThreadMessage(thread, later).GetProperty("body").GetString());
        Assert.Equal(reply.RequestId, ThreadOutgoing(thread, reply.Id).GetProperty("requestId").GetGuid());
        Assert.NotEqual(answer.RequestId, reply.RequestId);
        Assert.NotNull((await MessageByIdAsync(host, tapId)).AssistantProcessedAtUtc);
        if (skipped is { } unused) Assert.Equal(0, await AnswersAsync(host, unused));
        var outgoing = await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppOutgoingMessage>()
            .AsNoTracking().Where(row => row.ContactId == person.ContactId && row.Id != question.Id).Select(row => row.Id).ToListAsync(Ct));
        AssertChoiceReason(thread, answer, notify);
        if (notify) Assert.Equal([answer.OutgoingId!.Value, reply.Id], outgoing.OrderBy(id => id == reply.Id));
        else Assert.Equal(reply.Id, Assert.Single(outgoing));
    }

    private static void AssertChoiceReason(JsonElement thread, WhatsAppAssistantRequest answer, bool notify)
    {
        const string reason = "No se puede enviar el formulario de este documento por WhatsApp.";
        if (notify)
        {
            Assert.False(thread.TryGetProperty("assistantEvents", out _));
            Assert.Equal(WhatsAppAssistantRequestState.Sent, answer.State);
            var notice = ThreadOutgoing(thread, answer.OutgoingId!.Value);
            Assert.Equal(answer.RequestId, notice.GetProperty("requestId").GetGuid());
            Assert.Equal("No pude cargar tu documento por WhatsApp.", notice.GetProperty("body").GetString());
            Assert.Equal(reason, notice.GetProperty("assistantReply").GetProperty("reason").GetString());
        }
        else
        {
            Assert.Equal(WhatsAppAssistantRequestState.NoReply, answer.State);
            Assert.Null(answer.OutgoingId);
            Assert.Equal(reason, WhatsAppAssistantReplyRecordCodec.Parse(answer.OutcomeJson)?.Reason);
            var line = Assert.Single(thread.GetProperty("assistantEvents").EnumerateArray());
            Assert.Equal(answer.RequestId, line.GetProperty("id").GetGuid());
            var record = line.GetProperty("reply");
            Assert.Equal(("NoReply", reason), (record.GetProperty("kind").GetString(), record.GetProperty("reason").GetString()));
        }
    }

    // Stop at the exact boundary after the inbox commit, before the contact lock.
    private static async Task CommitInboxChoiceAsync(WhatsAppAssistantScenario host, WhatsAppAssistantContact person, Guid tapId)
    {
        var choice = await host.ScopeAsync(async services =>
        {
            var tap = await services.GetRequiredService<IWhatsAppAssistantReader>().FindLatestDocumentTapAsync(person.ContactId, Ct);
            Assert.Equal(tapId, tap!.Id);
            return await services.GetRequiredService<WhatsAppAssistantDocumentPolicy>().ChooseAsync(person.ContactId, tap, Ct);
        });
        Assert.True(choice!.Applies);
        Assert.Equal(WhatsAppAssistantDocumentPolicy.NotSendableCode, choice.Reply!.HandOff!.ReasonCode);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task A_reviewed_document_keeps_the_original_choice_on_retry_or_another_candidate(bool extract, bool retry)
    {
        var probe = new WhatsAppDocumentProbe { Bytes = Pdf() };
        await using var host = await CreateWithInboxAsync(probe);
        var (person, original, question, first) = await InterruptChoiceAsync(host, probe);
        var reviewerId = await host.OperatorAsync(["formdocuments.read", "formdocuments.review"], Ct);
        using var reviewer = host.Client(reviewerId);
        var item = await InboxItemAsync(reviewer, person);
        Assert.Equal(2, item.GetProperty("revision").GetInt64());
        var path = $"/api/forms/documents/{item.GetProperty("id").GetGuid()}";
        if (extract)
            await ExtractAsync(host, person, reviewer, reviewerId, path, 2);
        else
        {
            using var discarded = await reviewer.PostAsJsonAsync(path + "/discard", new { expectedRevision = 2 }, Ct);
            Assert.Equal(HttpStatusCode.OK, discarded.StatusCode);
        }
        var reviewed = await InboxItemAsync(reviewer, person);
        Assert.Equal(extract ? "proposed" : "discarded", reviewed.GetProperty("state").GetString());
        await AssertRecoveredChoiceAsync(host, person, original, question, first, retry);
        Assert.True(JsonElement.DeepEquals(reviewed, await InboxItemAsync(reviewer, person)));
    }

    [Theory]
    [InlineData("revoked", false)]
    [InlineData("revoked", true)]
    [InlineData("inactive", false)]
    [InlineData("inactive", true)]
    public async Task Restoring_access_recovers_the_processed_choice_only_on_a_new_tap(string access, bool otherFirst)
    {
        var probe = new WhatsAppDocumentProbe { Bytes = Pdf() };
        await using var host = await CreateWithInboxAsync(probe);
        var (person, original, question, first) = await InterruptChoiceAsync(host, probe);
        using var reviewer = host.Client(await host.OperatorAsync(["formdocuments.read"], Ct));
        var before = await InboxItemAsync(reviewer, person);
        var roles = await host.ScopeAsync(services => services.GetRequiredService<IUserReader>().ListRoleNamesForUserAsync(person.RecipientId, Ct));
        await RemoveAccessAsync(host, person, access);
        await ProcessDocumentTapAsync(host, person.ContactId);
        var processed = (await MessageByIdAsync(host, first)).AssistantProcessedAtUtc;
        Assert.NotNull(processed);
        await AssertChoiceAsync(host, original, first, null);
        Assert.True(JsonElement.DeepEquals(before, await InboxItemAsync(reviewer, person)));
        Assert.Equal(0, await AnswersAsync(host, first));
        Assert.False(await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppOutgoingMessage>()
            .AnyAsync(row => row.ContactId == person.ContactId && row.Id != question.Id, Ct)));

        await host.InTransactionAsync(async services =>
        {
            var users = services.GetRequiredService<IUserRepository>();
            if (access == "inactive") await users.SetActiveAsync(person.RecipientId, true, Ct);
            else await users.SetRolesAsync(person.RecipientId, roles, Ct);
            return true;
        }, Ct);
        host.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Null(await host.ScopeAsync(services => services.GetRequiredService<IWhatsAppAssistantReader>().FindLatestDocumentTapAsync(person.ContactId, Ct)));
        await ProcessDocumentTapAsync(host, person.ContactId);
        Assert.Equal(0, await AnswersAsync(host, first));
        await AssertRecoveredChoiceAsync(host, person, original, question, first, retry: false, otherFirst: otherFirst);
        Assert.Equal(processed, (await MessageByIdAsync(host, first)).AssistantProcessedAtUtc);
        Assert.True(JsonElement.DeepEquals(before, await InboxItemAsync(reviewer, person)));
    }

    private static async Task<(WhatsAppAssistantContact, WhatsAppAssistantRequest, WhatsAppOutgoingMessage, Guid)> InterruptChoiceAsync(
        WhatsAppAssistantScenario host, WhatsAppDocumentProbe probe)
    {
        await DisableHandoffAsync(host);
        var (person, operation, proposal) = await StartDocumentAsync(host, probe, doubt: true);
        await CompleteAsync(host, person, operation, proposal);
        var original = await ReferenceAsync(host, operation.RequestId);
        var question = await OutgoingAsync(host, original.OutgoingId!.Value);
        var option = question.QuickReplies[1];
        var first = await TapAsync(host, person.ContactId, option.Id, option.Title);
        await CommitInboxChoiceAsync(host, person, first);
        return (person, original, question, first);
    }

    private static async Task AssertRecoveredChoiceAsync(WhatsAppAssistantScenario host, WhatsAppAssistantContact person,
        WhatsAppAssistantRequest original, WhatsAppOutgoingMessage question, Guid first, bool retry, bool otherFirst = false)
    {
        var submits = host.Operations.SubmitRequests.Count;
        var contact = person.ContactId;
        async Task ProcessTwiceAsync()
        {
            await ProcessDocumentTapAsync(host, contact);
            await ProcessDocumentTapAsync(host, contact);
        }
        if (retry) await ProcessTwiceAsync();
        var next = question.QuickReplies[otherFirst ? 2 : 0];
        var second = await TapAsync(host, contact, next.Id, next.Title);
        await ProcessTwiceAsync();
        const string changed = "Esa pregunta ya cambió. Usá la del último documento.";
        Assert.Equal(changed, (await ReplyAsync(host, contact, second)).Body);
        var remaining = question.QuickReplies[otherFirst ? 0 : 2];
        var last = await TapAsync(host, contact, remaining.Id, remaining.Title);
        await ProcessTwiceAsync();
        Assert.Equal(changed, (await ReplyAsync(host, contact, last)).Body);
        await AssertChoiceAsync(host, original, last, question.QuickReplies[1].Title);
        var answers = await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppAssistantRequest>()
            .AsNoTracking().Where(row => row.ContactId == contact && row.Id != original.Id).ToListAsync(Ct));
        Assert.Equal(3, answers.Count);
        var answer = Assert.Single(answers, row => row.ProposalId == original.ProposalId);
        Assert.Equal((first, original.AttachmentMessageId), (answer.SourceMessageId, answer.AttachmentMessageId));
        Assert.All(answers.Where(row => row.Id != answer.Id), row => Assert.Equal(row.RequestId, row.ProposalId));
        using var reader = host.Client(host.FirstOperator);
        AssertChoiceReason(await ThreadAsync(reader, contact), answer, retry);
        Assert.Equal(retry ? 3 : 2, await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>()
            .Set<WhatsAppOutgoingMessage>().CountAsync(row => row.ContactId == contact && row.Id != question.Id, Ct)));
        Assert.Equal(submits, host.Operations.SubmitRequests.Count);
    }

    private static Task<bool> RemoveAccessAsync(WhatsAppAssistantScenario host, WhatsAppAssistantContact person, string reason) =>
        host.InTransactionAsync(async services =>
        {
            var users = services.GetRequiredService<IUserRepository>();
            if (reason == "inactive") await users.SetActiveAsync(person.RecipientId, false, Ct);
            else await users.SetRolesAsync(person.RecipientId, [], Ct);
            return true;
        }, Ct);

    [Theory]
    [InlineData("revoked")]
    [InlineData("inactive")]
    [InlineData("allowed")]
    public async Task Choosing_other_on_an_open_question_requires_current_access_to_load_responses(string access)
    {
        var probe = new WhatsAppDocumentProbe { Bytes = Pdf() };
        await using var host = await CreateWithInboxAsync(probe);
        var (person, operation, proposal) = await StartDocumentAsync(host, probe, doubt: true);
        await CompleteAsync(host, person, operation, proposal);
        var original = await ReferenceAsync(host, operation.RequestId);
        var question = await OutgoingAsync(host, original.OutgoingId!.Value);
        var other = Assert.Single(question.QuickReplies, option => option.Title == "Otro");
        using var reviewer = host.Client(await host.OperatorAsync(["formdocuments.read", "formtemplates.manage"], Ct));
        var item = await InboxItemAsync(reviewer, person);
        var path = $"/api/forms/documents/{item.GetProperty("id").GetGuid()}";
        Assert.True(item.GetProperty("replyExpiresAtUtc").GetDateTime() > host.Clock.GetUtcNow().UtcDateTime);
        if (access != "allowed") await RemoveAccessAsync(host, person, access);

        async Task<JsonElement> DetailAsync()
        {
            using var response = await reviewer.GetAsync(path, Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return await response.ReadJsonAsync();
        }

        var before = await DetailAsync();
        Assert.Equal("doubt", Assert.Single(before.GetProperty("history").EnumerateArray()).GetProperty("detail").GetString());
        var tap = await TapAsync(host, person.ContactId, other.Id, other.Title);
        await AssertChoiceAsync(host, original, tap, null);
        await ProcessDocumentTapAsync(host, person.ContactId);
        Assert.NotNull((await MessageByIdAsync(host, tap)).AssistantProcessedAtUtc);
        if (access == "allowed")
        {
            var repeated = await TapAsync(host, person.ContactId, other.Id, other.Title);
            await ProcessDocumentTapAsync(host, person.ContactId);
            await AssertChoiceAsync(host, original, repeated, other.Title);
            Assert.Equal("Esa pregunta ya cambió. Usá la del último documento.", (await ReplyAsync(host, person.ContactId, repeated)).Body);
        }

        var after = await DetailAsync();
        var document = after.GetProperty("document");
        using var missing = await reviewer.GetAsync("/api/forms/missing-requests", Ct);
        Assert.Equal(HttpStatusCode.OK, missing.StatusCode);
        var requests = (await missing.ReadJsonAsync()).GetProperty("totalRequests").GetInt32();
        if (access != "allowed")
        {
            Assert.True(JsonElement.DeepEquals(before, after));
            Assert.Equal(0, requests);
            Assert.Equal(0, await AnswersAsync(host, tap));
            await AssertChoiceAsync(host, original, tap, null);
            Assert.False(await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppOutgoingMessage>()
                .AnyAsync(row => row.ContactId == person.ContactId && row.Id != question.Id, Ct)));
            return;
        }
        Assert.Equal(("unclassified", 2L), (document.GetProperty("state").GetString(), document.GetProperty("revision").GetInt64()));
        Assert.Equal(["received", "choseOther"], after.GetProperty("history").EnumerateArray().Select(step => step.GetProperty("kind").GetString()));
        Assert.Equal(1, requests);
        Assert.Equal(1, await AnswersAsync(host, tap));
        Assert.Equal("Listo, lo dejé para que lo revise el equipo. Si hace falta, te escriben por acá.", (await ReplyAsync(host, person.ContactId, tap)).Body);
    }

    [Fact]
    public async Task An_unavailable_operation_without_a_choice_leaves_the_real_question_open()
    {
        var probe = new WhatsAppDocumentProbe { Bytes = Pdf() };
        await using var host = await CreateWithInboxAsync(probe);
        await DisableHandoffAsync(host);
        var (person, operation, proposal) = await StartDocumentAsync(host, probe, doubt: true);
        await CompleteAsync(host, person, operation, proposal);
        var original = await ReferenceAsync(host, operation.RequestId);
        var question = await OutgoingAsync(host, original.OutgoingId!.Value);
        var option = question.QuickReplies[1];
        var first = await TapAsync(host, person.ContactId, option.Id, option.Title);
        host.Operations.UnavailableRequestId = operation.RequestId;
        await ProcessDocumentTapAsync(host, person.ContactId);
        host.Operations.UnavailableRequestId = null;
        Assert.Equal("No pude preparar el formulario. Lo dejé para que lo revise el equipo.", (await ReplyAsync(host, person.ContactId, first)).Body);
        await AssertChoiceAsync(host, original, first, null);

        var second = await TapAsync(host, person.ContactId, option.Id, option.Title);
        await ProcessDocumentTapAsync(host, person.ContactId);
        Assert.Equal("No pude cargar tu documento por WhatsApp.", (await ReplyAsync(host, person.ContactId, second)).Body);
        await AssertChoiceAsync(host, original, first, option.Title);
    }

    private static Task ProcessDocumentTapAsync(WhatsAppAssistantScenario host, Guid contactId) => host.ScopeAsync(async services =>
        Assert.True((await services.GetRequiredService<IWhatsAppAssistantDocumentService>().ProcessTapAsync(contactId, Ct)).IsSuccess));

    private static async Task AssertChoiceAsync(WhatsAppAssistantScenario host, WhatsAppAssistantRequest original, Guid later, string? choice)
    {
        var state = await host.ScopeAsync(services => services.GetRequiredService<IWhatsAppAssistantReader>()
            .FindDocumentTapStateAsync(WhatsAppAssistantSuggestionPolicy.Reference(original), later, host.Clock.GetUtcNow().UtcDateTime, Ct));
        using var reader = host.Client(host.FirstOperator);
        var why = ThreadMessage(await ThreadAsync(reader, original.ContactId), original.AttachmentMessageId!.Value).GetProperty("document").GetProperty("why");
        Assert.Equal((choice is null ? WhatsAppAssistantDocumentTapState.Open : WhatsAppAssistantDocumentTapState.Answered, choice),
            (state, why.TryGetProperty("chosen", out var chosen) ? chosen.GetString() : null));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task An_unsendable_document_without_handoff_keeps_its_reason_and_retries_do_not_repeat_the_notice(bool tap, bool windowCloses)
    {
        var probe = new WhatsAppDocumentProbe { Bytes = Pdf() };
        var form = new StructuredDocumentFormChoice(Guid.NewGuid(), Guid.NewGuid(), "Pagos");
        var inbox = new CapturingStructuredDocumentChannel
        {
            ReadReply = tap
                ? new(null, StructuredDocumentReplyKind.Doubt) { Forms = [form, new(Guid.NewGuid(), Guid.NewGuid(), "Gastos")] }
                : new(null, StructuredDocumentReplyKind.NotSendable) { Forms = [form] },
            Preparation = new(StructuredDocumentSendState.NotSendable),
        };
        await using var host = await CreateAsync(probe, inbox);
        await DisableHandoffAsync(host);
        var person = await host.ContactAsync(Ct, automatic: true);
        var waMessageId = await ReceiveAsync(host, person, probe, "Cargalo");
        host.Clock.Advance(WhatsAppAssistantReplyPolicy.BurstLimit);
        var operation = await ReadAndInterpretAsync(host, waMessageId);
        var proposal = await CompleteAsync(host, person, operation);
        var outcome = await host.Operations.GetAsync(operation.Context, operation.RequestId, Ct);
        await host.CompleteOutcomeAsync(person.ContactId, outcome.Value, Ct);
        var answer = await ReferenceAsync(host, operation.RequestId);
        var worker = new WhatsAppOutgoingDriver(host.Host.Services);
        if (tap)
        {
            var question = await OutgoingAsync(host, answer.OutgoingId!.Value);
            await worker.ProcessContactAsync(person.ContactId, Ct);
            var tapId = await TapAsync(host, person.ContactId, question.QuickReplies[0].Id, form.Name);
            if (windowCloses) inbox.Prepare = _ =>
            {
                host.Clock.Advance(TimeSpan.FromHours(24));
                return inbox.Preparation;
            };
            for (var attempt = 0; attempt < 2; attempt++)
                Assert.True((await host.ScopeAsync(services =>
                    services.GetRequiredService<IWhatsAppAssistantDocumentService>().ProcessTapAsync(person.ContactId, Ct))).IsSuccess);
            Assert.NotNull((await MessageByIdAsync(host, tapId)).AssistantProcessedAtUtc);
            answer = await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppAssistantRequest>().AsNoTracking()
                .SingleAsync(row => row.ContactId == person.ContactId && row.SourceMessageId == tapId, Ct));
        }

        Assert.Single(inbox.Registrations);
        Assert.Equal(tap ? 2 : 1, inbox.Asked.Count);
        Assert.Equal(tap ? 1 : 0, inbox.Sends.Count);
        var contact = await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppContact>().AsNoTracking()
            .SingleAsync(row => row.Id == person.ContactId, Ct));
        Assert.Equal((WhatsAppConversationMode.Assistant, false), (contact.Mode, contact.NeedsPerson));
        var texts = await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppOutgoingMessage>().AsNoTracking()
            .Where(row => row.ContactId == person.ContactId && row.Kind == WhatsAppOutgoingMessageKind.Text).ToListAsync(Ct));
        const string reason = "No se puede enviar el formulario de este documento por WhatsApp.";
        if (windowCloses)
        {
            Assert.Empty(texts);
            Assert.Null(answer.OutgoingId);
            Assert.Equal(reason, WhatsAppAssistantReplyRecordCodec.Parse(answer.OutcomeJson)?.Reason);
            var original = await ReferenceAsync(host, operation.RequestId);
            var other = (await OutgoingAsync(host, original.OutgoingId!.Value)).QuickReplies[2];
            var later = await TapAsync(host, person.ContactId, other.Id, other.Title);
            await ProcessAsync(host);
            await AssertChoiceAsync(host, original, later, form.Name);
            Assert.Empty(inbox.Others);
            Assert.Equal(2, inbox.Asked.Count);
            Assert.Equal("Esa pregunta ya cambió. Usá la del último documento.", (await ReplyAsync(host, person.ContactId, later)).Body);
            return;
        }

        var notice = Assert.Single(texts);
        Assert.Equal((proposal.Id, notice.Id), (answer.ProposalId!.Value, answer.OutgoingId!.Value));
        Assert.Equal(reason, WhatsAppAssistantReplyRecordCodec.Parse(notice.AssistantReplyJson)?.Reason);
        host.Clock.Advance(WhatsAppDispatchPacing.RecipientWait);
        await worker.ProcessContactAsync(person.ContactId, Ct);
        await worker.ProcessContactAsync(person.ContactId, Ct);
        Assert.Equal("No pude cargar tu documento por WhatsApp.", Assert.Single(host.Cloud.Messages.OfType<WhatsAppTextMessage>()).Body);
        var sent = await OutgoingAsync(host, notice.Id);
        Assert.Equal(notice.AssistantReplyJson, (await MessageAsync(host, sent.WaMessageId!)).AssistantReplyJson);
        if (tap)
        {
            var original = await ReferenceAsync(host, operation.RequestId);
            var alternative = (await OutgoingAsync(host, original.OutgoingId!.Value)).QuickReplies[1];
            var later = await TapAsync(host, person.ContactId, alternative.Id, alternative.Title);
            await ProcessAsync(host);
            Assert.Equal("Esa pregunta ya cambió. Usá la del último documento.", (await ReplyAsync(host, person.ContactId, later)).Body);
            Assert.Equal((2, 1), (inbox.Asked.Count, inbox.Sends.Count));
            await AssertChoiceAsync(host, original, later, form.Name);
        }
    }

    [Theory]
    [InlineData(false, StructuredDocumentReplyKind.NotSendable)]
    [InlineData(true, StructuredDocumentReplyKind.NotSendable)]
    [InlineData(false, StructuredDocumentReplyKind.Unknown)]
    public async Task A_text_after_document_registration_replaces_the_turn_silently_and_keeps_only_the_unsent_reason_without_handoff(
        bool handoff, StructuredDocumentReplyKind kind)
    {
        var probe = new WhatsAppDocumentProbe { Bytes = Pdf() };
        var inbox = new CapturingStructuredDocumentChannel
        {
            ReadReply = new(null, kind) { Forms = [new(Guid.NewGuid(), Guid.NewGuid(), "Pagos")] },
        };
        await using var host = await CreateAsync(probe, inbox);
        if (!handoff) await DisableHandoffAsync(host);
        var person = await host.ContactAsync(Ct, automatic: true);
        var waMessageId = await ReceiveAsync(host, person, probe, "Cargalo");
        host.Clock.Advance(WhatsAppAssistantReplyPolicy.BurstLimit);
        var operation = await ReadAndInterpretAsync(host, waMessageId);
        Guid newer = default;
        inbox.AfterRegistration = async () => newer = await host.AddNewerSourceAsync(person, Ct);

        await CompleteAsync(host, person, operation);
        var outcome = await host.Operations.GetAsync(operation.Context, operation.RequestId, Ct);
        await host.CompleteOutcomeAsync(person.ContactId, outcome.Value, Ct);

        Assert.Single(inbox.Registrations);
        Assert.Single(inbox.Asked);
        Assert.Empty(inbox.Sends);
        await AssertReplacedAsync(host, person, operation.RequestId, newer, !handoff && kind == StructuredDocumentReplyKind.NotSendable);
    }

    private Task<WhatsAppAssistantScenario> CreateWithInboxAsync(WhatsAppDocumentProbe probe) =>
        WhatsAppAssistantScenario.CreateAsync(factory, Ct, builder => builder.ConfigureTestServices(services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IPrivateFileStore>(probe));
            services.Replace(ServiceDescriptor.Singleton<IWhatsAppMediaClient>(probe));
        }), realForms: true);

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    [InlineData(false, false, true)]
    [InlineData(false, false, false, true)]
    [InlineData(true, false, false, true)]
    public async Task Recovery_after_the_channel_rolls_back_keeps_only_the_displaced_documents_unsent_reason(
        bool retryClose, bool handoff, bool doubt, bool lostAccess = false)
    {
        var probe = new WhatsAppDocumentProbe { Bytes = Pdf() };
        await using var host = await CreateWithInboxAsync(probe);
        if (!handoff) await DisableHandoffAsync(host);
        var (person, operation, proposal) = await StartDocumentAsync(host, probe, doubt);
        var outcome = DocumentOutcome(operation, proposal);
        var newer = await RollBackCloseAsync(host, person, outcome, doubt);
        var pending = await ReferenceAsync(host, operation.RequestId);
        Assert.Equal(WhatsAppAssistantRequestState.Pending, pending.State);
        Assert.Null(pending.OutcomeJson);
        var source = pending.AttachmentMessageId!.Value.ToString("N");
        var other = await host.OperatorAsync(["formrecords.create"], Ct);
        if (lostAccess) await host.InTransactionAsync(services =>
            services.GetRequiredService<IUserRepository>().SetRolesAsync(person.RecipientId, [], Ct), Ct);
        await host.ScopeAsync(async services =>
        {
            var decisions = services.GetRequiredService<IStructuredDocumentDecisionSource>();
            Assert.Equal(!doubt && !lostAccess, await decisions.WasNotSendableAsync("whatsapp", source, person.RecipientId, operation.RequestId, Ct));
            Assert.False(await decisions.WasNotSendableAsync("whatsapp", source, person.RecipientId, Guid.NewGuid(), Ct));
            Assert.False(await decisions.WasNotSendableAsync("whatsapp", source, other, operation.RequestId, Ct));
            Assert.False(await decisions.WasNotSendableAsync("whatsapp", newer.ToString("N"), person.RecipientId, operation.RequestId, Ct));
            Assert.False(await decisions.WasNotSendableAsync("other", source, person.RecipientId, operation.RequestId, Ct));
        });

        await RecoverAsync(host, probe, person, outcome, newer, retryClose, !handoff && !doubt && !lostAccess);
    }

    private static async Task<(WhatsAppAssistantContact, AssistantOperationRequest, AssistantObservedProposal)> StartDocumentAsync(
        WhatsAppAssistantScenario host, WhatsAppDocumentProbe probe, bool doubt = false)
    {
        var person = await host.ContactAsync(Ct, automatic: true);
        var proposal = await host.Host.Services.GetRequiredService<SeedDocumentProposal>()(host.Host, host.FirstOperator, person.RecipientId, doubt, false, Ct);
        var message = await ReceiveAsync(host, person, probe, "Cargalo");
        host.Clock.Advance(WhatsAppAssistantReplyPolicy.BurstLimit);
        return (person, await ReadAndInterpretAsync(host, message), proposal);
    }

    private static AssistantOperationResponse DocumentOutcome(AssistantOperationRequest request, AssistantObservedProposal proposal) =>
        new(request.RequestId, "completed", proposal, new("http-fixture", 1, "http-fixture", 1, request.OccurredAtUtc, request.Context.ChannelId), null);

    private static async Task RecoverAsync(WhatsAppAssistantScenario host, WhatsAppDocumentProbe probe, WhatsAppAssistantContact person,
        AssistantOperationResponse outcome, Guid newer, bool retryClose, bool kept)
    {
        var before = (host.Operations.Calls.Count, probe.Reads);
        if (retryClose) await host.CompleteOutcomeAsync(person.ContactId, outcome, Ct);
        else await ReplacePendingAsync(host, person);
        var recovered = await ReferenceAsync(host, outcome.RequestId);
        Assert.Equal(WhatsAppAssistantRequestState.Blocked, recovered.State);
        await host.CompleteOutcomeAsync(person.ContactId, outcome, Ct);
        Assert.Equal(recovered.OutcomeJson, (await ReferenceAsync(host, outcome.RequestId)).OutcomeJson);
        await AssertReplacedAsync(host, person, outcome.RequestId, newer, kept);
        Assert.Equal(before, (host.Operations.Calls.Count, probe.Reads));
        Assert.Equal(1, probe.Downloads);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Only_the_turn_that_registered_the_unsendable_document_recovers_its_reason_when_a_text_shares_the_file(bool firstRegistered)
    {
        var probe = new WhatsAppDocumentProbe { Bytes = Pdf() };
        await using var host = await CreateWithInboxAsync(probe);
        await DisableHandoffAsync(host);
        var person = await host.ContactAsync(Ct, automatic: true);
        var proposal = await host.Host.Services.GetRequiredService<SeedDocumentProposal>()(host.Host, host.FirstOperator, person.RecipientId, false, false, Ct);
        host.Clock.Advance(WhatsAppAssistantSourcePolicy.PairingWindow);
        var message = await ReceiveAsync(host, person, probe, null);
        host.Clock.Advance(WhatsAppAssistantReplyPolicy.BurstLimit);
        var first = await ReadAndInterpretAsync(host, message);
        var file = (await MessageAsync(host, message)).Id;
        Assert.Equal(file, (await ReferenceAsync(host, first.RequestId)).SourceMessageId);
        var text = firstRegistered ? await RollBackCloseAsync(host, person, DocumentOutcome(first, proposal), false) : await host.AddNewerSourceAsync(person, Ct);
        await ReplacePendingAsync(host, person);
        var second = await AssertReplacedAsync(host, person, first.RequestId, text, firstRegistered);
        Assert.Equal(file, (await ReferenceAsync(host, second.RequestId)).AttachmentMessageId);
        Assert.Contains(new AssistantCapabilityReference("forms.documents.propose-entry", 1), second.Context.AllowedCapabilities);
        var outcome = DocumentOutcome(second, proposal);
        var last = firstRegistered ? await host.AddNewerSourceAsync(person, Ct) : await RollBackCloseAsync(host, person, outcome, false);
        await RecoverAsync(host, probe, person, outcome, last, retryClose: false, kept: !firstRegistered);
        using var reader = host.Client(host.FirstOperator);
        var thread = await ThreadAsync(reader, person.ContactId);
        var line = Assert.Single(thread.GetProperty("assistantEvents").EnumerateArray());
        Assert.Equal(firstRegistered ? first.RequestId : second.RequestId, line.GetProperty("id").GetGuid());
        using var reviewer = host.Client(await host.OperatorAsync(["formdocuments.read"], Ct));
        var item = await InboxItemAsync(reviewer, person);
        Assert.Equal(2, item.GetProperty("revision").GetInt64());
    }

    private static async Task<JsonElement> InboxItemAsync(HttpClient reviewer, WhatsAppAssistantContact person)
    {
        using var search = await reviewer.PostAsJsonAsync("/api/forms/documents/search", new { senderUserIds = new[] { person.RecipientId } }, Ct);
        Assert.Equal(HttpStatusCode.OK, search.StatusCode);
        return Assert.Single((await search.ReadJsonAsync()).GetProperty("items").EnumerateArray());
    }

    private static async Task ReplacePendingAsync(WhatsAppAssistantScenario host, WhatsAppAssistantContact person)
    {
        var resumed = await host.ScopeAsync(services => services.GetRequiredService<IWhatsAppAssistantDispatchService>().PrepareAsync(person.ContactId, Ct));
        Assert.Null(resumed.Value);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Reviewing_the_document_before_recovery_does_not_erase_the_displaced_turns_decision(bool retryClose, bool extract)
    {
        var probe = new WhatsAppDocumentProbe { Bytes = Pdf() };
        await using var host = await CreateWithInboxAsync(probe);
        await DisableHandoffAsync(host);
        var (person, operation, proposal) = await StartDocumentAsync(host, probe);
        var outcome = DocumentOutcome(operation, proposal);
        var newer = await RollBackCloseAsync(host, person, outcome, false);
        var reviewerId = await host.OperatorAsync(["formdocuments.read", "formdocuments.review"], Ct);
        using var reviewer = host.Client(reviewerId);
        var item = await InboxItemAsync(reviewer, person);
        Assert.True(item.GetProperty("forReview").GetBoolean());
        var revision = item.GetProperty("revision").GetInt64();
        var path = $"/api/forms/documents/{item.GetProperty("id").GetGuid()}";
        if (extract)
            await ExtractAsync(host, person, reviewer, reviewerId, path, revision);
        else
        {
            using var discarded = await reviewer.PostAsJsonAsync(path + "/discard", new { expectedRevision = revision }, Ct);
            using var reopened = await reviewer.PostAsJsonAsync(path + "/reopen", new { expectedRevision = revision + 1 }, Ct);
            Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (discarded.StatusCode, reopened.StatusCode));
        }
        var reviewed = await InboxItemAsync(reviewer, person);
        Assert.Equal(("proposed", revision + 2), (reviewed.GetProperty("state").GetString(), reviewed.GetProperty("revision").GetInt64()));
        await RecoverAsync(host, probe, person, outcome, newer, retryClose, kept: true);
        Assert.True(JsonElement.DeepEquals(reviewed, await InboxItemAsync(reviewer, person)));
        using var detail = await reviewer.GetAsync(path, Ct);
        var history = (await detail.ReadJsonAsync()).GetProperty("history");
        Assert.Equal("notSendable", Assert.Single(history.EnumerateArray(), e => e.GetProperty("kind").GetString() == "formChosen").GetProperty("detail").GetString());
        Assert.DoesNotContain(operation.RequestId.ToString(), history.GetRawText(), StringComparison.OrdinalIgnoreCase);
    }

    private static async Task ExtractAsync(WhatsAppAssistantScenario host, WhatsAppAssistantContact person, HttpClient reviewer,
        Guid reviewerId, string path, long revision)
    {
        var (definitionId, result) = await host.Host.Services.GetRequiredService<SeedDocumentExtraction>()(host.Host, host.FirstOperator, reviewerId, Ct);
        var requestId = Guid.NewGuid();
        using var started = await reviewer.PutAsJsonAsync(path + "/form", new { requestId, definitionId, expectedRevision = revision }, Ct);
        Assert.Equal(HttpStatusCode.Accepted, started.StatusCode);
        host.Operations.Complete(new(requestId, "completed", result, null, null) { Proposals = [result] });
        using var applied = await reviewer.GetAsync($"{path}/extraction?requestId={requestId}", Ct);
        Assert.Equal(HttpStatusCode.OK, applied.StatusCode);
        Assert.Equal(definitionId, (await InboxItemAsync(reviewer, person)).GetProperty("form").GetProperty("definitionId").GetGuid());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_file_kept_for_the_team_never_becomes_an_unsendable_turn_on_recovery(bool retryClose)
    {
        var probe = new WhatsAppDocumentProbe { Bytes = Pdf() };
        await using var host = await CreateWithInboxAsync(probe);
        await DisableHandoffAsync(host);
        var (person, operation, proposal) = await StartDocumentAsync(host, probe);
        var turn = WhatsAppAssistantSuggestionPolicy.Reference(await ReferenceAsync(host, operation.RequestId));
        var kept = await host.ScopeAsync(services => services.GetRequiredService<WhatsAppAssistantDocumentPolicy>()
            .KeepForTeamAsync(turn, proposal, "es", Ct));
        Assert.Equal(StructuredDocumentReplyKind.Sure, kept);
        var newer = await host.AddNewerSourceAsync(person, Ct);
        await RecoverAsync(host, probe, person, DocumentOutcome(operation, proposal), newer, retryClose, kept: false);
        using var reviewer = host.Client(await host.OperatorAsync(["formdocuments.read"], Ct));
        var item = await InboxItemAsync(reviewer, person);
        Assert.Equal((1L, true), (item.GetProperty("revision").GetInt64(), item.GetProperty("forReview").GetBoolean()));
        using var detail = await reviewer.GetAsync($"/api/forms/documents/{item.GetProperty("id").GetGuid()}", Ct);
        Assert.Equal("team", Assert.Single((await detail.ReadJsonAsync()).GetProperty("history").EnumerateArray()).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task A_displaced_attachment_without_a_registration_does_not_acquire_a_reason_or_register_on_retry()
    {
        var probe = new WhatsAppDocumentProbe { Bytes = Pdf() };
        var inbox = new CapturingStructuredDocumentChannel();
        await using var host = await CreateAsync(probe, inbox);
        await DisableHandoffAsync(host);
        var person = await host.ContactAsync(Ct, automatic: true);
        var waMessageId = await ReceiveAsync(host, person, probe, "Cargalo");
        host.Clock.Advance(WhatsAppAssistantReplyPolicy.BurstLimit);
        var operation = await ReadAndInterpretAsync(host, waMessageId);
        var newer = await host.AddNewerSourceAsync(person, Ct);
        await CompleteAsync(host, person, operation);
        await AssertReplacedAsync(host, person, operation.RequestId, newer, false);
        Assert.Empty(inbox.Asked);
        Assert.Empty(inbox.Sends);
    }

    private static Task<Guid> RollBackCloseAsync(WhatsAppAssistantScenario host, WhatsAppAssistantContact person, AssistantOperationResponse outcome,
        bool doubt) => host.ScopeAsync(async services =>
    {
        host.Operations.Complete(outcome);
        var prepared = await services.GetRequiredService<WhatsAppAssistantOutcomePreparationPolicy>()
            .PrepareAsync(person.ContactId, outcome.RequestId, Result.Success(outcome), Ct);
        var terminal = prepared.Value!.Terminal!.Value;
        if (doubt) Assert.Null(terminal!.HandOff);
        else Assert.Equal(WhatsAppAssistantDocumentPolicy.NotSendableCode, terminal!.HandOff!.ReasonCode);
        var newer = await host.AddNewerSourceAsync(person, Ct);
        // The inbox already committed. Run the channel's actual close, then force its transaction to roll back.
        var aborted = await services.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync<Result>(async token =>
        {
            var closed = await services.GetRequiredService<WhatsAppAssistantTurnClosingPolicy>()
                .CloseAsync(person.ContactId, outcome.RequestId, prepared.Value, token);
            Assert.True(closed.IsSuccess);
            return WhatsAppAssistantErrors.StateConflict;
        }, CommitPolicy.OnSuccess, Ct);
        Assert.True(aborted.IsFailure);
        return newer;
    });

    private static async Task<AssistantOperationRequest> AssertReplacedAsync(WhatsAppAssistantScenario host, WhatsAppAssistantContact person, Guid requestId, Guid newer, bool kept)
    {
        var replaced = await ReferenceAsync(host, requestId);
        Assert.Equal(WhatsAppAssistantRequestState.Blocked, replaced.State);
        Assert.Null(replaced.OutgoingId);
        var contact = await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppContact>().AsNoTracking()
            .SingleAsync(row => row.Id == person.ContactId, Ct));
        Assert.Equal((WhatsAppConversationMode.Assistant, false), (contact.Mode, contact.NeedsPerson));
        using var reader = host.Client(host.FirstOperator);
        var thread = await ThreadAsync(reader, person.ContactId);
        Assert.Empty(thread.GetProperty("outgoing").EnumerateArray());
        var incoming = await MessageByIdAsync(host, newer);
        Assert.Equal("Un pedido posterior.", incoming.Body);
        Assert.Null(incoming.AssistantProcessedAtUtc);
        Assert.Null(incoming.AssistantReplyJson);
        if (kept)
        {
            const string reason = "No se puede enviar el formulario de este documento por WhatsApp.";
            Assert.Equal(reason, WhatsAppAssistantReplyRecordCodec.Parse(replaced.OutcomeJson)?.Reason);
            var line = Assert.Single(thread.GetProperty("assistantEvents").EnumerateArray());
            Assert.Equal(requestId, line.GetProperty("id").GetGuid());
            var reply = line.GetProperty("reply");
            Assert.Equal(("NoReply", reason), (reply.GetProperty("kind").GetString(), reply.GetProperty("reason").GetString()));
        }
        else Assert.Null(replaced.OutcomeJson);

        host.Clock.Advance(WhatsAppAssistantReplyPolicy.BurstLimit);
        var next = await host.ScopeAsync(services => services.GetRequiredService<IWhatsAppAssistantDispatchService>().PrepareAsync(person.ContactId, Ct));
        var pending = await ReferenceAsync(host, Assert.IsType<WhatsAppAssistantWorkResponse>(next.Value).RequestId);
        Assert.Equal((newer, WhatsAppAssistantRequestState.Pending), (pending.SourceMessageId, pending.State));
        Assert.Null(pending.OutcomeJson);
        return Assert.IsType<AssistantOperationRequest>(next.Value!.Operation);
    }

    private static Task<bool> DisableHandoffAsync(WhatsAppAssistantScenario host) => host.InTransactionAsync(services =>
    {
        var agent = WhatsAppAssistantAgent.Create("es");
        Assert.True(agent.Update(new("Asistente", "", "", "", "", new("Te paso con una persona.", null)), [],
            WhatsAppAssistantAgentLimits.DefaultLimits with { AllowedActions = [WhatsAppAssistantActionKind.DraftedReply] }).IsSuccess);
        services.GetRequiredService<ApplicationDbContext>().Add(agent);
        return Task.FromResult(true);
    }, Ct);

    [Fact]
    public async Task A_document_not_recognized_offers_the_list_kept_with_its_button()
    {
        var probe = new WhatsAppDocumentProbe { Bytes = Pdf() };
        var forms = Enumerable.Range(1, 3).Select(index => new StructuredDocumentFormChoice(Guid.NewGuid(), Guid.NewGuid(), "Formulario " + index)).ToArray();
        var inbox = new CapturingStructuredDocumentChannel { ReadReply = new(null, StructuredDocumentReplyKind.Unknown) { Forms = forms } };
        await using var host = await CreateAsync(probe, inbox);
        var person = await host.ContactAsync(Ct, automatic: true);
        var waMessageId = await ReceiveAsync(host, person, probe, "Cargalo");

        var operation = await ReadAndInterpretAsync(host, waMessageId);
        await CompleteAsync(host, person, operation);

        var list = await OutgoingAsync(host, (await ReferenceAsync(host, operation.RequestId)).OutgoingId!.Value);
        Assert.Equal((WhatsAppOutgoingMessageKind.List, "Elegir formulario", "No reconocí este documento. ¿Qué querés cargar con él?"),
            (list.Kind, list.ListButton, list.Body));
        Assert.Equal(["Formulario 1", "Formulario 2", "Formulario 3", "Otro"], list.QuickReplies.Select(row => row.Title));
    }

    // Review of task 9: a candidate chosen sends its form, which goes out although the person once declined that form as an offer (it
    // answers the document the person sent), and is captured with Meta simulated: the response names the inbox's document. The question is
    // answered once: a later tap is told it changed and asks the inbox nothing.
    [Fact]
    public async Task A_chosen_candidate_sends_its_form_which_is_captured_with_the_document_and_a_later_tap_changes_nothing()
    {
        var probe = new WhatsAppDocumentProbe { Bytes = Pdf() };
        var inbox = new CapturingStructuredDocumentChannel();
        await using var host = await CreateAsync(probe, inbox, capture: true);
        var visit = new StructuredDocumentFormChoice(host.Forms.Form.DefinitionId, host.Forms.Form.VersionId, "Registrar visita");
        var maintenance = new StructuredDocumentFormChoice(host.Forms.AlternativeForm.DefinitionId, host.Forms.AlternativeForm.VersionId, "Registrar mantenimiento");
        inbox.ReadReply = new(null, StructuredDocumentReplyKind.Doubt) { Forms = [visit, maintenance] };
        inbox.Preparation = Prepared(host);
        var person = await host.ContactAsync(Ct, automatic: true);
        await DeclineAsync(host, person, host.Forms.Form.DefinitionId);
        var waMessageId = await ReceiveAsync(host, person, probe, "Cargalo");
        var operation = await ReadAndInterpretAsync(host, waMessageId);
        await CompleteAsync(host, person, operation);
        var question = await OutgoingAsync(host, (await ReferenceAsync(host, operation.RequestId)).OutgoingId!.Value);

        var tap = await TapAsync(host, person.ContactId, question.QuickReplies[0].Id, "Registrar visita");
        await ProcessAsync(host);

        var flow = await ReplyAsync(host, person.ContactId, tap);
        Assert.Equal((WhatsAppOutgoingMessageKind.Flow, "Listo: te preparé el formulario con el documento. Revisalo y confirmalo."), (flow.Kind, flow.Body));
        var sent = await DispatchFlowAsync(host);
        await WhatsAppAssistantCaptureFixture.ReplyAsync(host, person, sent, host.Forms.FieldId, Ct);
        var capture = host.Host.Services.GetRequiredService<CapturingStructuredRecordPort>().Captures[^1];
        var document = await MessageAsync(host, waMessageId);
        Assert.Equal((inbox.DocumentOf("whatsapp", document.Id.ToString("N")), StructuredRecordSenderKind.Assistant), (capture.Origin!.Document, capture.Origin.SenderKind));

        var asked = (inbox.Asked.Count, inbox.Sends.Count);
        var later = await TapAsync(host, person.ContactId, question.QuickReplies[1].Id, "Registrar mantenimiento");
        await ProcessAsync(host);

        Assert.Equal("Esa pregunta ya cambió. Usá la del último documento.", (await ReplyAsync(host, person.ContactId, later)).Body);
        Assert.Equal(asked, (inbox.Asked.Count, inbox.Sends.Count));
    }

    // Review of task 9: a tap after an operator took over the conversation changes nothing: the inbox is not asked and nothing is said.
    [Fact]
    public async Task A_tap_after_an_operator_took_over_changes_nothing()
    {
        var probe = new WhatsAppDocumentProbe { Bytes = Pdf() };
        var inbox = new CapturingStructuredDocumentChannel
        {
            ReadReply = new(null, StructuredDocumentReplyKind.Unknown) { Forms = [new(Guid.NewGuid(), Guid.NewGuid(), "Gastos")] },
        };
        await using var host = await CreateAsync(probe, inbox);
        var person = await host.ContactAsync(Ct, automatic: true);
        var waMessageId = await ReceiveAsync(host, person, probe, "Cargalo");
        var operation = await ReadAndInterpretAsync(host, waMessageId);
        await CompleteAsync(host, person, operation);
        var question = await OutgoingAsync(host, (await ReferenceAsync(host, operation.RequestId)).OutgoingId!.Value);
        await host.InTransactionAsync(async services =>
        {
            var contact = await services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppContact>().SingleAsync(item => item.Id == person.ContactId, Ct);
            contact.ChangeMode(WhatsAppConversationMode.Manual, null, DateTime.UnixEpoch);
            return true;
        }, Ct);
        var asked = inbox.Asked.Count;

        var tap = await TapAsync(host, person.ContactId, question.QuickReplies[^1].Id, "Otro");
        Assert.True((await host.ScopeAsync(services => services.GetRequiredService<IWhatsAppAssistantDocumentService>().ProcessTapAsync(person.ContactId, Ct))).IsSuccess);

        Assert.Equal((asked, 0), (inbox.Asked.Count, inbox.Others.Count));
        Assert.False(await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppAssistantRequest>().AsNoTracking()
            .AnyAsync(row => row.ContactId == person.ContactId && row.SourceMessageId == tap, Ct)));
        Assert.NotNull((await MessageByIdAsync(host, tap)).AssistantProcessedAtUtc);
    }

    // Review of task 9: a tap on a document question that was only answered is no turn of the conversation, so a text still being
    // interpreted keeps its interpretation instead of being replaced by it.
    [Fact]
    public async Task An_answered_tap_does_not_replace_a_text_still_being_interpreted()
    {
        var probe = new WhatsAppDocumentProbe { Bytes = Pdf() };
        var inbox = new CapturingStructuredDocumentChannel
        {
            ReadReply = new(null, StructuredDocumentReplyKind.Unknown) { Forms = [new(Guid.NewGuid(), Guid.NewGuid(), "Gastos")] },
        };
        await using var host = await CreateAsync(probe, inbox);
        var person = await host.ContactAsync(Ct, automatic: true);
        var waMessageId = await ReceiveAsync(host, person, probe, "Cargalo");
        var operation = await ReadAndInterpretAsync(host, waMessageId);
        await CompleteAsync(host, person, operation);
        var question = await OutgoingAsync(host, (await ReferenceAsync(host, operation.RequestId)).OutgoingId!.Value);
        host.Clock.Advance(TimeSpan.FromMinutes(1));
        var text = await InboundAsync(host, person.ContactId, WhatsAppMessageKind.Text, "¿Me avisás cuando lo vean?", null);
        await ProcessAsync(host);
        var pending = host.Operations.SubmitRequests[^1];
        Assert.Equal(text, (await ReferenceAsync(host, pending.RequestId)).SourceMessageId);

        var tap = await TapAsync(host, person.ContactId, question.QuickReplies[^1].Id, "Otro");
        await ProcessAsync(host);

        Assert.Equal("Listo, lo dejé para que lo revise el equipo. Si hace falta, te escriben por acá.", (await ReplyAsync(host, person.ContactId, tap)).Body);
        Assert.Equal(WhatsAppAssistantRequestState.Pending, (await ReferenceAsync(host, pending.RequestId)).State);
    }

    // Review of task 9: under each document the chat says why the assistant did what it did: «Por qué lo propuso» (the form, the data read
    // with doubts and, only with formrecords.read, what it read) and «Por qué preguntó» (the forms of the list it sent and the one chosen),
    // and the body of a form sent for a document, which may say what was read, is hidden without formrecords.read. The thread is the
    // `document-why-thread` of the whatsapp-audio-http cohort.
    [Fact]
    public async Task The_chat_says_why_it_proposed_and_why_it_asked_under_each_document()
    {
        var probe = new WhatsAppDocumentProbe { Bytes = Pdf() };
        var inbox = new CapturingStructuredDocumentChannel();
        await using var host = await CreateAsync(probe, inbox);
        var person = await host.ContactAsync(Ct, automatic: true);
        inbox.ReadReply = new(null, StructuredDocumentReplyKind.Sure)
            { Forms = [new(host.Forms.Form.DefinitionId, host.Forms.Form.VersionId, "Registrar visita")], Summary = "Recibí una visita a Sucursal Norte. ¿La cargo?" };
        inbox.Preparation = Prepared(host);
        var proposedId = await ReceiveAsync(host, person, probe, "Cargalo");
        await CompleteAsync(host, person, await ReadAndInterpretAsync(host, proposedId));
        host.Clock.Advance(TimeSpan.FromMinutes(11));
        var forms = new[] { "Pagos de clientes", "Pagos a proveedores", "Gastos de viaje", "Comprobantes de transferencia bancaria" }
            .Select(name => new StructuredDocumentFormChoice(Guid.NewGuid(), Guid.NewGuid(), name)).ToArray();
        inbox.ReadReply = new(null, StructuredDocumentReplyKind.Unknown) { Forms = forms };
        var other = new WhatsAppDocumentProbe { Bytes = Pdf() };
        probe.Bytes = other.Bytes;
        var askedId = await ReceiveAsync(host, person, probe, "Y este");
        var asked = await ReadAndInterpretAsync(host, askedId, readings: 2);
        await CompleteAsync(host, person, asked);
        var list = await OutgoingAsync(host, (await ReferenceAsync(host, asked.RequestId)).OutgoingId!.Value);
        Assert.Equal(WhatsAppOutgoingMessageKind.List, list.Kind);
        await TapAsync(host, person.ContactId, list.QuickReplies[1].Id, list.QuickReplies[1].Title);
        await ProcessAsync(host);

        using var reader = host.Client(host.FirstOperator);
        using var thread = await reader.GetAsync($"/api/whatsapp/chats/{person.ContactId}/messages", Ct);
        Assert.Equal(HttpStatusCode.OK, thread.StatusCode);
        var body = await thread.ReadJsonAsync();
        var proposed = await MessageAsync(host, proposedId);
        var askedDocument = await MessageAsync(host, askedId);
        var messages = body.GetProperty("messages").EnumerateArray().ToArray();
        var proposedWhy = messages.Single(message => message.GetProperty("id").GetGuid() == proposed.Id).GetProperty("document").GetProperty("why");
        Assert.Equal(("proposed", "Registrar visita", 1), (proposedWhy.GetProperty("kind").GetString(), proposedWhy.GetProperty("forms")[0].GetString(),
            proposedWhy.GetProperty("doubtful").GetInt32()));
        Assert.Equal(("Lugar", "Sucursal Norte"), (proposedWhy.GetProperty("fields")[0].GetProperty("label").GetString(),
            proposedWhy.GetProperty("fields")[0].GetProperty("displayValue").GetString()));
        var askedWhy = messages.Single(message => message.GetProperty("id").GetGuid() == askedDocument.Id).GetProperty("document").GetProperty("why");
        Assert.Equal(("asked", "Pagos a proveedores"), (askedWhy.GetProperty("kind").GetString(), askedWhy.GetProperty("chosen").GetString()));
        Assert.Equal(forms.Select(form => form.Name), askedWhy.GetProperty("forms").EnumerateArray().Select(name => name.GetString()));
        var outgoing = body.GetProperty("outgoing").EnumerateArray().ToArray();
        var listRow = outgoing.Single(row => row.GetProperty("id").GetGuid() == list.Id);
        Assert.Equal(("QuickReplies", 5, "Elegir formulario"), (listRow.GetProperty("kind").GetString(), listRow.GetProperty("quickReplies").GetArrayLength(),
            listRow.GetProperty("listButton").GetString()));
        var flowId = await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppAssistantRequest>().AsNoTracking()
            .Where(row => row.ContactId == person.ContactId && row.AttachmentMessageId == proposed.Id && row.OutgoingId != null)
            .Select(row => row.OutgoingId!.Value).SingleAsync(Ct));
        var flowRow = outgoing.Single(row => row.GetProperty("id").GetGuid() == flowId);
        Assert.Equal(("Recibí una visita a Sucursal Norte. ¿La cargo?", true, false), (flowRow.GetProperty("body").GetString(), flowRow.GetProperty("loadsFile").GetBoolean(),
            flowRow.TryGetProperty("listButton", out _)));
        await WhatsAppAudioContractCapture.WriteAsync(thread, "document-why-thread", Ct);

        using var restricted = host.Client(host.RestrictedOperator);
        using var hidden = await restricted.GetAsync($"/api/whatsapp/chats/{person.ContactId}/messages", Ct);
        var withoutValues = await hidden.ReadJsonAsync();
        var hiddenWhy = withoutValues.GetProperty("messages").EnumerateArray().Single(message => message.GetProperty("id").GetGuid() == proposed.Id)
            .GetProperty("document").GetProperty("why");
        Assert.Equal((1, false), (hiddenWhy.GetProperty("doubtful").GetInt32(), hiddenWhy.TryGetProperty("fields", out _)));
        Assert.Equal(JsonValueKind.Null, withoutValues.GetProperty("outgoing").EnumerateArray().Single(row => row.GetProperty("id").GetGuid() == flowId)
            .GetProperty("body").ValueKind);
    }

    // Review of task 9: the forms of a document not recognized, with names longer than a row, go out through the outgoing worker to Meta's
    // double as rows of 24 characters with the full name under each, and the chat reads the list back as it went, queued and once sent:
    // its titles and the label of its button.
    [Fact]
    public async Task A_list_of_long_form_names_goes_out_to_meta_and_reads_back_in_the_chat_with_its_button()
    {
        var probe = new WhatsAppDocumentProbe { Bytes = Pdf() };
        string[] names = ["Comprobantes de transferencia bancaria", "Pagos a proveedores del exterior", "Rendición de viáticos del personal",
            "Facturas de servicios públicos", "Recibos de sueldo firmados por el personal"];
        var forms = names.Select(name => new StructuredDocumentFormChoice(Guid.NewGuid(), Guid.NewGuid(), name)).ToArray();
        var inbox = new CapturingStructuredDocumentChannel { ReadReply = new(null, StructuredDocumentReplyKind.Unknown) { Forms = forms } };
        await using var host = await CreateAsync(probe, inbox);
        var person = await host.ContactAsync(Ct, automatic: true);
        var waMessageId = await ReceiveAsync(host, person, probe, "Cargalo");
        var operation = await ReadAndInterpretAsync(host, waMessageId);
        await CompleteAsync(host, person, operation);
        var list = await OutgoingAsync(host, (await ReferenceAsync(host, operation.RequestId)).OutgoingId!.Value);
        using var reader = host.Client(host.FirstOperator);

        var queued = ThreadOutgoing(await ThreadAsync(reader, person.ContactId), list.Id);
        Assert.Equal(("QuickReplies", "Elegir formulario", 6), (queued.GetProperty("kind").GetString(), queued.GetProperty("listButton").GetString(),
            queued.GetProperty("quickReplies").GetArrayLength()));

        var worker = new WhatsAppOutgoingDriver(host.Host.Services);
        for (var round = 0; round < 5 && !host.Cloud.Messages.OfType<WhatsAppListMessage>().Any(); round++) await worker.ProcessNextAsync(Ct);
        var sent = Assert.Single(host.Cloud.Messages.OfType<WhatsAppListMessage>());
        Assert.Equal(("No reconocí este documento. ¿Qué querés cargar con él?", "Elegir formulario", 6), (sent.Body, sent.Button, sent.Rows.Count));
        Assert.All(sent.Rows.Take(5), row => Assert.Equal(24, row.Title.Length));
        Assert.Equal(names, sent.Rows.Take(5).Select(row => row.Description));
        Assert.Equal(("Otro", (string?)null), (sent.Rows[^1].Title, sent.Rows[^1].Description));

        var thread = await ThreadAsync(reader, person.ContactId);
        var message = ThreadMessageOfKind(thread, "Interactive");
        Assert.Equal(sent.Rows.Select(row => row.Title), message.GetProperty("quickReplies").EnumerateArray().Select(title => title.GetString()));
        Assert.Equal(("Elegir formulario", false), (message.GetProperty("listButton").GetString(), message.TryGetProperty("loadsFile", out _)));
        Assert.DoesNotContain(thread.GetProperty("outgoing").EnumerateArray(), row => row.GetProperty("id").GetGuid() == list.Id);
    }

    // Review of task 9: a form with a location question opens with its location request, which is what the reference keeps. «Por qué lo
    // propuso» still shows under the document, and the Flow that follows the location, whose body says what was read, carries the mark of
    // a file and hides that body without formrecords.read, queued and once it went out; the location request carries no mark.
    [Fact]
    public async Task A_form_that_opens_with_its_location_request_says_why_it_proposed_and_marks_the_flow_that_follows()
    {
        const string summary = "Recibí una visita a Sucursal Norte. ¿La cargo?";
        var probe = new WhatsAppDocumentProbe { Bytes = Pdf() };
        var inbox = new CapturingStructuredDocumentChannel();
        await using var host = await CreateAsync(probe, inbox, withLocation: true);
        var person = await host.ContactAsync(Ct, automatic: true);
        inbox.ReadReply = new(null, StructuredDocumentReplyKind.Sure)
            { Forms = [new(host.Forms.Form.DefinitionId, host.Forms.Form.VersionId, "Registrar visita")], Summary = summary };
        inbox.Preparation = Prepared(host);
        var waMessageId = await ReceiveAsync(host, person, probe, "Cargalo");
        var operation = await ReadAndInterpretAsync(host, waMessageId);
        await CompleteAsync(host, person, operation);
        Assert.Equal(WhatsAppOutgoingMessageKind.LocationRequest, (await OutgoingAsync(host, (await ReferenceAsync(host, operation.RequestId)).OutgoingId!.Value)).Kind);
        var worker = new WhatsAppOutgoingDriver(host.Host.Services);
        await worker.ProcessNextAsync(Ct);
        Assert.IsType<WhatsAppLocationRequestMessage>(Assert.Single(host.Cloud.Messages));
        await LocationAsync(host, person.ContactId);
        Assert.Equal(1, (await host.ScopeAsync(services => services.GetRequiredService<IWhatsAppFlowLocationService>().ProcessAsync(person.ContactId, Ct))).Value);
        var flowId = await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppOutgoingMessage>().AsNoTracking()
            .Where(row => row.ContactId == person.ContactId && row.Kind == WhatsAppOutgoingMessageKind.Flow).Select(row => row.Id).SingleAsync(Ct));
        var document = await MessageAsync(host, waMessageId);
        using var reader = host.Client(host.FirstOperator);
        using var restricted = host.Client(host.RestrictedOperator);

        var queued = await ThreadAsync(reader, person.ContactId);
        var why = ThreadMessage(queued, document.Id).GetProperty("document").GetProperty("why");
        Assert.Equal(("proposed", "Registrar visita", 1), (why.GetProperty("kind").GetString(), why.GetProperty("forms")[0].GetString(), why.GetProperty("doubtful").GetInt32()));
        Assert.Equal((summary, true), (ThreadOutgoing(queued, flowId).GetProperty("body").GetString(), ThreadOutgoing(queued, flowId).GetProperty("loadsFile").GetBoolean()));
        var hiddenQueued = ThreadOutgoing(await ThreadAsync(restricted, person.ContactId), flowId);
        Assert.Equal((JsonValueKind.Null, true), (hiddenQueued.GetProperty("body").ValueKind, hiddenQueued.GetProperty("loadsFile").GetBoolean()));

        await worker.ProcessNextAsync(Ct);
        Assert.IsType<WhatsAppFlowMessageResponse>(host.Cloud.Messages[1]);
        var sent = await ThreadAsync(reader, person.ContactId);
        Assert.Equal((summary, true), (ThreadMessageOfKind(sent, "Flow").GetProperty("body").GetString(), ThreadMessageOfKind(sent, "Flow").GetProperty("loadsFile").GetBoolean()));
        Assert.False(ThreadMessageOfKind(sent, "LocationRequest").TryGetProperty("loadsFile", out _));
        var hiddenSent = ThreadMessageOfKind(await ThreadAsync(restricted, person.ContactId), "Flow");
        Assert.Equal((JsonValueKind.Null, true), (hiddenSent.GetProperty("body").ValueKind, hiddenSent.GetProperty("loadsFile").GetBoolean()));
    }

    // Review of task 9: the option chosen is the first tap on each question, resolved per question, so a person with two hundred answered
    // taps on older questions still sees, under the latest document, the one chosen there.
    [Fact]
    public async Task The_option_chosen_shows_under_the_latest_document_after_two_hundred_answered_taps_on_older_questions()
    {
        var probe = new WhatsAppDocumentProbe { Bytes = Pdf() };
        var forms = new[] { "Pagos de clientes", "Pagos a proveedores", "Gastos de viaje", "Comprobantes de transferencia bancaria" }
            .Select(name => new StructuredDocumentFormChoice(Guid.NewGuid(), Guid.NewGuid(), name)).ToArray();
        var inbox = new CapturingStructuredDocumentChannel { ReadReply = new(null, StructuredDocumentReplyKind.Unknown) { Forms = forms } };
        await using var host = await CreateAsync(probe, inbox);
        var person = await host.ContactAsync(Ct, automatic: true);
        await OlderTapsAsync(host, person, 200);
        var waMessageId = await ReceiveAsync(host, person, probe, "Cargalo");
        var operation = await ReadAndInterpretAsync(host, waMessageId);
        await CompleteAsync(host, person, operation);
        var list = await OutgoingAsync(host, (await ReferenceAsync(host, operation.RequestId)).OutgoingId!.Value);
        await TapAsync(host, person.ContactId, list.QuickReplies[1].Id, list.QuickReplies[1].Title);
        await ProcessAsync(host);
        using var reader = host.Client(host.FirstOperator);

        var why = ThreadMessage(await ThreadAsync(reader, person.ContactId), (await MessageAsync(host, waMessageId)).Id).GetProperty("document").GetProperty("why");

        Assert.Equal(("asked", "Pagos a proveedores"), (why.GetProperty("kind").GetString(), why.GetProperty("chosen").GetString()));
    }

    // Closing task 9: an answered tap is no turn when the processor looks for whom to process either: a text sent just before tapping an
    // older question (with a main agent, its burst still waits when the tap is answered) is found again and interpreted.
    [Fact]
    public async Task A_text_sent_before_an_answered_tap_is_found_again_and_interpreted()
    {
        var probe = new WhatsAppDocumentProbe { Bytes = Pdf() };
        var inbox = new CapturingStructuredDocumentChannel
        {
            ReadReply = new(null, StructuredDocumentReplyKind.Unknown) { Forms = [new(Guid.NewGuid(), Guid.NewGuid(), "Gastos")] },
        };
        await using var host = await CreateAsync(probe, inbox);
        var person = await host.ContactAsync(Ct, automatic: true);
        var waMessageId = await ReceiveAsync(host, person, probe, "Cargalo");
        var operation = await ReadAndInterpretAsync(host, waMessageId);
        await CompleteAsync(host, person, operation);
        var question = await OutgoingAsync(host, (await ReferenceAsync(host, operation.RequestId)).OutgoingId!.Value);
        host.Clock.Advance(TimeSpan.FromMinutes(1));
        var text = await InboundAsync(host, person.ContactId, WhatsAppMessageKind.Text, "¿Me avisás cuando lo vean?", null);
        var tap = await TapAsync(host, person.ContactId, question.QuickReplies[^1].Id, "Otro");
        // The tap's pass answers it while the text waits.
        Assert.True((await host.ScopeAsync(services => services.GetRequiredService<IWhatsAppAssistantDocumentService>().ProcessTapAsync(person.ContactId, Ct))).IsSuccess);
        Assert.NotNull((await MessageByIdAsync(host, tap)).AssistantProcessedAtUtc);

        await ProcessAsync(host);

        var interpreted = await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppAssistantRequest>().AsNoTracking()
            .SingleOrDefaultAsync(row => row.ContactId == person.ContactId && row.SourceMessageId == text, Ct));
        Assert.NotNull(interpreted);
        Assert.Contains(host.Operations.SubmitRequests, request => request.RequestId == interpreted.RequestId);
    }

    // Closing task 9: a form chosen from the list of a document not recognized continues the operation: the tap is its source with the
    // document its reference carries, the interpretation fixes that form, the inbox recognizes the document for it with the new proposal, and
    // the Flow that follows goes out to Meta's double and is captured with the document.
    [Fact]
    public async Task A_form_chosen_from_the_list_is_interpreted_with_the_document_and_its_flow_is_captured_with_it()
    {
        var probe = new WhatsAppDocumentProbe { Bytes = Pdf() };
        var inbox = new CapturingStructuredDocumentChannel();
        await using var host = await CreateAsync(probe, inbox, capture: true);
        var visit = new StructuredDocumentFormChoice(host.Forms.Form.DefinitionId, host.Forms.Form.VersionId, "Registrar visita");
        inbox.ReadReply = new(null, StructuredDocumentReplyKind.Unknown) { Forms = [visit, new(Guid.NewGuid(), Guid.NewGuid(), "Gastos")] };
        inbox.Preparation = Prepared(host);
        var person = await host.ContactAsync(Ct, automatic: true);
        var waMessageId = await ReceiveAsync(host, person, probe, "Cargalo");
        var operation = await ReadAndInterpretAsync(host, waMessageId);
        await CompleteAsync(host, person, operation);
        var list = await OutgoingAsync(host, (await ReferenceAsync(host, operation.RequestId)).OutgoingId!.Value);
        Assert.Equal(WhatsAppOutgoingMessageKind.List, list.Kind);

        var tap = await TapAsync(host, person.ContactId, list.QuickReplies[0].Id, list.QuickReplies[0].Title);
        await ProcessAsync(host);

        var document = await MessageAsync(host, waMessageId);
        var continuation = await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppAssistantRequest>().AsNoTracking()
            .SingleAsync(row => row.ContactId == person.ContactId && row.SourceMessageId == tap, Ct));
        Assert.Equal(((Guid?)operation.RequestId, (Guid?)document.Id), (continuation.PreviousRequestId, continuation.AttachmentMessageId));
        var focused = host.Operations.SubmitRequests.Last(request => request.RequestId == continuation.RequestId);
        Assert.Equal(("Registrar visita", (Guid?)operation.RequestId, $"whatsapp/documents/{document.Id:N}.pdf", (Guid?)visit.DefinitionId),
            (focused.Text, focused.PreviousRequestId, focused.Attachment!.StorageKey, focused.Context.FocusDefinitionId));

        inbox.ReadReply = new(null, StructuredDocumentReplyKind.Sure) { Forms = [visit] };
        var proposal = await CompleteAsync(host, person, focused);

        var recognized = inbox.Asked[^1];
        Assert.Equal(((Guid?)visit.DefinitionId, proposal.Id), (recognized.FocusDefinitionId, recognized.Proposal!.Id));
        var flow = await ReplyAsync(host, person.ContactId, tap);
        Assert.Equal((WhatsAppOutgoingMessageKind.Flow, "Recibí un documento para «Registrar visita». ¿Lo cargo?"), (flow.Kind, flow.Body));
        var sent = await DispatchFlowAsync(host);
        await WhatsAppAssistantCaptureFixture.ReplyAsync(host, person, sent, host.Forms.FieldId, Ct);
        var capture = host.Host.Services.GetRequiredService<CapturingStructuredRecordPort>().Captures[^1];
        Assert.Equal((inbox.DocumentOf("whatsapp", document.Id.ToString("N")), StructuredRecordSenderKind.Assistant), (capture.Origin!.Document, capture.Origin.SenderKind));
    }

    // Closing task 9: only a tap whose choice was applied is the option chosen: a tap on a question that was no longer the latest is told it
    // changed, and its document shows no option chosen.
    [Fact]
    public async Task A_tap_told_the_question_changed_is_not_the_option_chosen()
    {
        var probe = new WhatsAppDocumentProbe { Bytes = Pdf() };
        var inbox = new CapturingStructuredDocumentChannel
        {
            ReadReply = new(null, StructuredDocumentReplyKind.Unknown) { Forms = [new(Guid.NewGuid(), Guid.NewGuid(), "Gastos")] },
        };
        await using var host = await CreateAsync(probe, inbox);
        var person = await host.ContactAsync(Ct, automatic: true);
        var firstId = await ReceiveAsync(host, person, probe, "Cargalo");
        var first = await ReadAndInterpretAsync(host, firstId);
        await CompleteAsync(host, person, first);
        var older = await OutgoingAsync(host, (await ReferenceAsync(host, first.RequestId)).OutgoingId!.Value);
        host.Clock.Advance(TimeSpan.FromMinutes(11));
        probe.Bytes = Pdf();
        var secondId = await ReceiveAsync(host, person, probe, "Y este");
        await CompleteAsync(host, person, await ReadAndInterpretAsync(host, secondId, readings: 2));

        var tap = await TapAsync(host, person.ContactId, older.QuickReplies[0].Id, older.QuickReplies[0].Title);
        await ProcessAsync(host);

        Assert.Equal("Esa pregunta ya cambió. Usá la del último documento.", (await ReplyAsync(host, person.ContactId, tap)).Body);
        using var reader = host.Client(host.FirstOperator);
        var why = ThreadMessage(await ThreadAsync(reader, person.ContactId), (await MessageAsync(host, firstId)).Id).GetProperty("document").GetProperty("why");
        Assert.Equal("asked", why.GetProperty("kind").GetString());
        Assert.False(why.TryGetProperty("chosen", out var chosen) && chosen.ValueKind != JsonValueKind.Null);
    }

    // Closing task 9: a tap the inbox could not take now says so and closes nothing: the next tap on the same question is taken as a choice,
    // not told the question changed.
    [Fact]
    public async Task A_tap_the_inbox_could_not_take_leaves_the_question_open_for_the_next_one()
    {
        var probe = new WhatsAppDocumentProbe { Bytes = Pdf() };
        var unknown = new StructuredDocumentRegistration(null, StructuredDocumentReplyKind.Unknown) { Forms = [new(Guid.NewGuid(), Guid.NewGuid(), "Gastos")] };
        var inbox = new CapturingStructuredDocumentChannel { ReadReply = unknown };
        await using var host = await CreateAsync(probe, inbox);
        var person = await host.ContactAsync(Ct, automatic: true);
        var waMessageId = await ReceiveAsync(host, person, probe, "Cargalo");
        var operation = await ReadAndInterpretAsync(host, waMessageId);
        await CompleteAsync(host, person, operation);
        var original = await ReferenceAsync(host, operation.RequestId);
        var list = await OutgoingAsync(host, original.OutgoingId!.Value);
        // A silent reference that kept no proposal is not a choice either.
        await OlderTapsAsync(host, person, 1, list.QuickReplies[0].Id);
        // Without a reply to read, the capturing inbox answers «Otro» as unavailable.
        inbox.ReadReply = null;
        var failed = await TapAsync(host, person.ContactId, list.QuickReplies[^1].Id, "Otro");
        await ProcessAsync(host);
        Assert.Equal("No pude preparar el formulario. Lo dejé para que lo revise el equipo.", (await ReplyAsync(host, person.ContactId, failed)).Body);

        inbox.ReadReply = unknown;
        var again = await TapAsync(host, person.ContactId, list.QuickReplies[^1].Id, "Otro");
        await AssertChoiceAsync(host, original, again, null);
        await ProcessAsync(host);

        Assert.Equal("Listo, lo dejé para que lo revise el equipo. Si hace falta, te escriben por acá.", (await ReplyAsync(host, person.ContactId, again)).Body);
        await AssertChoiceAsync(host, original, failed, "Otro");
    }

    // Task 9c of the documents: a reply that a fixed validation rejects is answered, in the unit of work that records the rejection, with
    // the reason and the form again in a new send that opens with what the person sent and the mark; it goes out to Meta as the assistant's
    // (a reference of its own on the reply, which carries the document), is no offer, and its corrected reply is captured with its own receipt.
    [Fact]
    public async Task A_reply_a_fixed_validation_rejects_queues_its_reason_and_the_form_again_with_what_was_sent_and_its_mark()
    {
        var probe = new WhatsAppDocumentProbe { Bytes = Pdf() };
        var inbox = new CapturingStructuredDocumentChannel();
        await using var host = await CreateAsync(probe, inbox, capture: true);
        var person = await host.ContactAsync(Ct, automatic: true);
        var sent = await SendFormAsync(host, person, probe, inbox);
        var captures = host.Host.Services.GetRequiredService<CapturingStructuredRecordPort>();
        captures.Next.Enqueue(new("Rejected", null, null, "Forms.Record.BankAccountInvalid", host.Forms.FieldId) { FixedValidation = true });
        var offers = await OffersAsync(host, person.ContactId);

        // What the person writes differs from what was read («Sucursal Norte»), so the new send shows it opens with what they sent.
        var reply = await MessageAsync(host, await WhatsAppAssistantCaptureFixture.AnswerAsync(host, sent, host.Forms.FieldId, Ct, value: "Sucursal Sur"));

        Assert.Equal((WhatsAppFlowCaptureState.Rejected, "Forms.Record.BankAccountInvalid"), (reply.FlowCaptureState, reply.FlowCaptureErrorCode));
        var again = await ReplyAsync(host, person.ContactId, reply.Id);
        Assert.Equal((WhatsAppOutgoingMessageKind.Flow, WhatsAppMessageOrigin.Assistant, false), (again.Kind, again.Origin, again.IsResend));
        Assert.StartsWith("Revisá la cuenta: los números no dan. Copiala del comprobante. Corregilo en el formulario «", again.Body);
        Assert.NotEqual(reply.FlowSessionId, again.FlowSessionId);
        var content = await host.ScopeAsync(async services =>
        {
            var session = await services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppFlowSession>().AsNoTracking().SingleAsync(row => row.Id == again.FlowSessionId, Ct);
            return services.GetRequiredService<IWhatsAppFlowSessionProtector>().ReadAssistant(session.Id, session.ContactId, session.UserId, session.VersionId,
                session.ProtectedAssistantContent);
        });
        var answer = Assert.Single(content.Answers!);
        Assert.Equal((host.Forms.FieldId, "Sucursal Sur"), (answer.FieldId, answer.Value));
        var mark = Assert.Single(content.Server!.Marks!);
        Assert.Equal((host.Forms.FieldId, StructuredDocumentMarkKind.Invalid, "Forms.Record.BankAccountInvalid", true),
            (mark.FieldId, mark.Kind, mark.ErrorCode, content.Server.Correction));
        Assert.NotNull(content.Origin.Document);
        Assert.Equal(offers, await OffersAsync(host, person.ContactId));
        // Review of task 9c: the reference that answers carries the document too, but «Por qué lo propuso» is still the one of the send
        // that proposed the form, with its doubt, not the new send's (whose only mark is the validation).
        var document = await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppMessage>().AsNoTracking()
            .SingleAsync(row => row.ContactId == person.ContactId && row.Kind == WhatsAppMessageKind.ReceivedDocument, Ct));
        using (var reader = host.Client(host.FirstOperator))
        {
            var why = ThreadMessage(await ThreadAsync(reader, person.ContactId), document.Id).GetProperty("document").GetProperty("why");
            Assert.Equal(("proposed", 1), (why.GetProperty("kind").GetString(), why.GetProperty("doubtful").GetInt32()));
        }

        var worker = new WhatsAppOutgoingDriver(host.Host.Services);
        for (var round = 0; round < 5 && host.Cloud.Messages.OfType<WhatsAppFlowMessageResponse>().Count() < 2; round++) await worker.ProcessNextAsync(Ct);
        var resent = host.Cloud.Messages.OfType<WhatsAppFlowMessageResponse>().Last();
        Assert.Equal(again.Body, resent.Body);
        Assert.NotEqual(sent.FlowToken, resent.FlowToken);
        Assert.Equal("Sucursal Sur", resent.InitialValues.Where(screen => screen.Key.StartsWith("prefill_", StringComparison.Ordinal))
            .SelectMany(screen => screen.Value).Single(pair => pair.Key == "field_" + host.Forms.FieldId.ToString("N")).Value);

        var corrected = await WhatsAppAssistantCaptureFixture.ReplyAsync(host, person, resent, host.Forms.FieldId, Ct);
        Assert.Equal(again.FlowSessionId, corrected.SessionId);
        Assert.Equal(again.FlowSessionId, captures.Captures[^1].SourceReceiptId);
    }

    // Task 9c: a capture that repeats a response only gets its notice, with the date in numbers and the number, and no form again.
    [Fact]
    public async Task A_repeated_capture_only_queues_its_notice()
    {
        var probe = new WhatsAppDocumentProbe { Bytes = Pdf() };
        var inbox = new CapturingStructuredDocumentChannel();
        await using var host = await CreateAsync(probe, inbox, capture: true);
        var person = await host.ContactAsync(Ct, automatic: true);
        var sent = await SendFormAsync(host, person, probe, inbox);
        host.Host.Services.GetRequiredService<CapturingStructuredRecordPort>().Next.Enqueue(new("Rejected", null, null, "Forms.Record.Repeated")
        { Repetition = new("VIS-000012", new DateTime(2026, 10, 5, 15, 0, 0, DateTimeKind.Utc)) });

        var reply = await MessageAsync(host, await WhatsAppAssistantCaptureFixture.AnswerAsync(host, sent, host.Forms.FieldId, Ct));

        Assert.Equal((WhatsAppFlowCaptureState.Rejected, "Forms.Record.Repeated"), (reply.FlowCaptureState, reply.FlowCaptureErrorCode));
        var notice = await ReplyAsync(host, person.ContactId, reply.Id);
        Assert.Equal((WhatsAppOutgoingMessageKind.Text, WhatsAppMessageOrigin.Assistant, "Este comprobante ya se cargó el 05/10/2026 en VIS-000012. No lo cargo de nuevo."),
            (notice.Kind, notice.Origin, notice.Body));
        Assert.Equal(1, await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppOutgoingMessage>()
            .CountAsync(row => row.ContactId == person.ContactId && row.Kind == WhatsAppOutgoingMessageKind.Flow, Ct)));
    }

    // Review of task 9c: the unit of work that marks the rejected reply fails once after the owner kept its receipt (a transient error, a
    // deadlock, a deploy). The retry finds the receipt (a document's reply carries its file), which says the fixed validation or the
    // repetition again, so it still queues the form again or the notice, once, without capturing again.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_rejected_reply_whose_marking_failed_is_still_answered_once_by_its_retry(bool repeated)
    {
        var probe = new WhatsAppDocumentProbe { Bytes = Pdf() };
        var inbox = new CapturingStructuredDocumentChannel();
        var failures = new FailingFlowReplyStateService.Failures { Remaining = 1 };
        await using var host = await CreateAsync(probe, inbox, capture: true, failures: failures);
        var person = await host.ContactAsync(Ct, automatic: true);
        var sent = await SendFormAsync(host, person, probe, inbox);
        var captures = host.Host.Services.GetRequiredService<CapturingStructuredRecordPort>();
        captures.Next.Enqueue(repeated
            ? new("Rejected", null, null, "Forms.Record.Repeated") { Repetition = new("VIS-000012", new DateTime(2026, 10, 5, 15, 0, 0, DateTimeKind.Utc)) }
            : new("Rejected", null, null, "Forms.Record.BankAccountInvalid", host.Forms.FieldId) { FixedValidation = true });

        var wamid = await WhatsAppAssistantCaptureFixture.AnswerAsync(host, sent, host.Forms.FieldId, Ct);
        var failed = await MessageAsync(host, wamid);
        Assert.Equal((1, (WhatsAppFlowCaptureState?)null, (DateTime?)null), (failures.Failed, failed.FlowCaptureState, failed.ProcessedAtUtc));
        Assert.Equal(0, await AnswersAsync(host, failed.Id));
        host.Clock.Advance(TimeSpan.FromSeconds(31));
        await host.ScopeAsync(services => services.GetRequiredService<IWhatsAppFlowReplyService>().ProcessPendingAsync(Ct));
        await host.ScopeAsync(services => services.GetRequiredService<IWhatsAppFlowReplyService>().ProcessPendingAsync(Ct));

        var reply = await MessageAsync(host, wamid);
        Assert.Equal((WhatsAppFlowCaptureState.Rejected, true), (reply.FlowCaptureState, reply.ProcessedAtUtc.HasValue));
        Assert.Single(captures.Captures);
        Assert.Equal(1, await AnswersAsync(host, reply.Id));
        var answer = await ReplyAsync(host, person.ContactId, reply.Id);
        Assert.Equal(repeated ? WhatsAppOutgoingMessageKind.Text : WhatsAppOutgoingMessageKind.Flow, answer.Kind);
        if (repeated) Assert.Equal("Este comprobante ya se cargó el 05/10/2026 en VIS-000012. No lo cargo de nuevo.", answer.Body);
        else Assert.NotEqual(reply.FlowSessionId, answer.FlowSessionId);
    }

    // Review of task 9c: an assistant's form that does not answer a document is an offer, which counts; what answers its rejected capture
    // (a reference of its own, without a document, naming its own request as the proposal) is sent again and is no other offer.
    [Fact]
    public async Task An_offered_form_a_fixed_validation_rejects_is_sent_again_without_spending_another_offer()
    {
        await using var host = await CreateAsync(new WhatsAppDocumentProbe { Bytes = Pdf() }, new CapturingStructuredDocumentChannel(), capture: true);
        var person = await host.ContactAsync(Ct, automatic: true);
        var work = await host.ScopeAsync(services => services.GetRequiredService<IWhatsAppAssistantDispatchService>().PrepareAsync(person.ContactId, Ct));
        Assert.True(work.IsSuccess);
        await host.CompleteOutcomeAsync(person.ContactId, host.Outcome(person, Assert.IsType<WhatsAppAssistantWorkResponse>(work.Value), "ready"), Ct);
        var sent = await DispatchFlowAsync(host);
        var offers = await OffersAsync(host, person.ContactId);
        Assert.Equal(1, offers);
        host.Host.Services.GetRequiredService<CapturingStructuredRecordPort>().Next.Enqueue(
            new("Rejected", null, null, "Forms.Record.BankAccountInvalid", host.Forms.FieldId) { FixedValidation = true });

        var reply = await MessageAsync(host, await WhatsAppAssistantCaptureFixture.AnswerAsync(host, sent, host.Forms.FieldId, Ct));

        var reference = await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppAssistantRequest>().AsNoTracking()
            .SingleAsync(row => row.ContactId == person.ContactId && row.SourceMessageId == reply.Id, Ct));
        Assert.Equal((reference.RequestId, (Guid?)null), (reference.ProposalId!.Value, reference.AttachmentMessageId));
        var again = await OutgoingAsync(host, reference.OutgoingId!.Value);
        Assert.Equal((WhatsAppOutgoingMessageKind.Flow, WhatsAppMessageOrigin.Assistant), (again.Kind, again.Origin));
        Assert.StartsWith("Revisá la cuenta: los números no dan. Copiala del comprobante. Corregilo en el formulario «", again.Body);
        Assert.Equal(offers, await OffersAsync(host, person.ContactId));
    }

    // Review of task 9c: an operator's send without a proposal is sent again by the operator, with what the person sent and the mark; it
    // goes out to Meta with that prefill, and its corrected reply is captured with its Manual origin, from the operator.
    [Fact]
    public async Task An_operator_send_a_fixed_validation_rejects_is_sent_again_by_the_operator_and_its_correction_keeps_the_manual_origin()
    {
        await using var host = await CreateAsync(new WhatsAppDocumentProbe { Bytes = Pdf() }, new CapturingStructuredDocumentChannel(), capture: true);
        var person = await host.ContactAsync(Ct);
        var sent = await WhatsAppAssistantCaptureFixture.SendManualParentAsync(host, person, Ct);
        var captures = host.Host.Services.GetRequiredService<CapturingStructuredRecordPort>();
        captures.Next.Enqueue(new("Rejected", null, null, "Forms.Record.BankAccountInvalid", host.Forms.FieldId) { FixedValidation = true });

        var reply = await MessageAsync(host, await WhatsAppAssistantCaptureFixture.AnswerAsync(host, sent, host.Forms.FieldId, Ct, value: "Sucursal Sur"));

        var again = await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppOutgoingMessage>().AsNoTracking()
            .SingleAsync(row => row.ContactId == person.ContactId && row.RequestId == reply.Id, Ct));
        Assert.Equal((WhatsAppOutgoingMessageKind.Flow, WhatsAppMessageOrigin.Conversation, (Guid?)host.FirstOperator),
            (again.Kind, again.Origin, again.OperatorUserId));
        Assert.StartsWith("Revisá la cuenta: los números no dan. Copiala del comprobante. Corregilo en el formulario «", again.Body);
        var content = await host.ScopeAsync(async services =>
        {
            var session = await services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppFlowSession>().AsNoTracking().SingleAsync(row => row.Id == again.FlowSessionId, Ct);
            Assert.True(session.AssistantContentExpiresAtUtc > session.ExpiresAtUtc);
            return services.GetRequiredService<IWhatsAppFlowSessionProtector>().ReadAssistant(session.Id, session.ContactId, session.UserId, session.VersionId,
                session.ProtectedAssistantContent);
        });
        Assert.Equal((StructuredRecordSenderKind.Manual, (Guid?)host.FirstOperator, 0), (content.Origin.SenderKind, content.Origin.OperatorUserId, content.Origin.ProposedValues.Count));
        Assert.Equal((host.Forms.FieldId, "Sucursal Sur"), (Assert.Single(content.Answers!).FieldId, content.Answers![0].Value));
        var mark = Assert.Single(content.Server!.Marks!);
        Assert.Equal((host.Forms.FieldId, StructuredDocumentMarkKind.Invalid, true), (mark.FieldId, mark.Kind, content.Server.Correction));

        await new WhatsAppOutgoingDriver(host.Host.Services).ProcessNextAsync(Ct);
        var resent = Assert.IsType<WhatsAppFlowMessageResponse>(host.Cloud.Messages.Last());
        Assert.Equal(again.Body, resent.Body);
        Assert.NotEqual(sent.FlowToken, resent.FlowToken);
        Assert.Equal("Sucursal Sur", resent.InitialValues.Where(screen => screen.Key.StartsWith("prefill_", StringComparison.Ordinal))
            .SelectMany(screen => screen.Value).Single(pair => pair.Key == "field_" + host.Forms.FieldId.ToString("N")).Value);

        var corrected = await WhatsAppAssistantCaptureFixture.ReplyAsync(host, person, resent, host.Forms.FieldId, Ct);
        Assert.Equal(again.FlowSessionId, corrected.SessionId);
        var origin = captures.Captures[^1].Origin!;
        Assert.Equal((again.FlowSessionId!.Value, StructuredRecordSenderKind.Manual, (Guid?)host.FirstOperator, true),
            (captures.Captures[^1].SourceReceiptId, origin.SenderKind, origin.OperatorUserId, origin.Proposal is null));
    }

    // The references that answer a message (what answers a rejected capture is one, once).
    private static Task<int> AnswersAsync(WhatsAppAssistantScenario host, Guid messageId) => host.ScopeAsync(services =>
        services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppAssistantRequest>().CountAsync(row => row.SourceMessageId == messageId, Ct));

    // A document with its request, a doubt and the tap on the first form: its Flow goes out to Meta's double with what was read.
    private static async Task<WhatsAppFlowMessageResponse> SendFormAsync(WhatsAppAssistantScenario host, WhatsAppAssistantContact person,
        WhatsAppDocumentProbe probe, CapturingStructuredDocumentChannel inbox)
    {
        inbox.ReadReply = new(null, StructuredDocumentReplyKind.Doubt) { Forms = [
            new(host.Forms.Form.DefinitionId, host.Forms.Form.VersionId, "Registrar visita"),
            new(host.Forms.AlternativeForm.DefinitionId, host.Forms.AlternativeForm.VersionId, "Registrar mantenimiento")] };
        inbox.Preparation = Prepared(host);
        var operation = await ReadAndInterpretAsync(host, await ReceiveAsync(host, person, probe, "Cargalo"));
        await CompleteAsync(host, person, operation);
        var question = await OutgoingAsync(host, (await ReferenceAsync(host, operation.RequestId)).OutgoingId!.Value);
        await TapAsync(host, person.ContactId, question.QuickReplies[0].Id, "Registrar visita");
        await ProcessAsync(host);
        return await DispatchFlowAsync(host);
    }

    // The offers the automatic assistant counts for the person today.
    private static Task<int> OffersAsync(WhatsAppAssistantScenario host, Guid contactId) => host.ScopeAsync(services =>
        services.GetRequiredService<IWhatsAppAssistantReader>().CountOffersAsync(contactId, host.Clock.GetUtcNow().UtcDateTime.AddDays(-1),
            host.Clock.GetUtcNow().UtcDateTime.AddDays(1), Ct));

    // The form the inbox prepares for the scenario's published form: the place read, with doubts.
    private static StructuredDocumentSendPreparation Prepared(WhatsAppAssistantScenario host) => new(StructuredDocumentSendState.Ready)
    {
        Prefill = new(host.Forms.Form, 1, [new(host.Forms.FieldId, "field_" + host.Forms.FieldId.ToString("N"), "shortText", "Lugar", "Sucursal Norte", "Sucursal Norte")],
            [], "Leyó el documento.", "es"),
        Marks = [new(host.Forms.FieldId, StructuredDocumentMarkKind.Doubtful)],
    };

    // The person declined that form as an offer before (a durable decline of the automatic assistant).
    private static Task<bool> DeclineAsync(WhatsAppAssistantScenario host, WhatsAppAssistantContact person, Guid definitionId) => host.InTransactionAsync(async services =>
    {
        var db = services.GetRequiredService<ApplicationDbContext>();
        var contact = await db.Set<WhatsAppContact>().SingleAsync(item => item.Id == person.ContactId, Ct);
        var now = host.Clock.GetUtcNow().UtcDateTime;
        var source = WhatsAppMessage.Inbound(contact.Id, MetaWebhook.UniqueWaMessageId(), WhatsAppMessageKind.Text, "No, gracias.", null, now.AddMinutes(-30));
        source.Classify(WhatsAppMessagePurpose.Business); source.SetInboundSequence(contact.RegisterInboundMessage()); source.MarkProcessed(now);
        var declined = WhatsAppAssistantRequest.Create(Guid.NewGuid(), contact.Id, source.Id, person.RecipientId, person.RecipientId, WhatsAppAssistantRequestKind.Automatic,
            contact.ModeRevision, contact.LinkRevision, "{\"channelId\":\"fixture\"}", now.AddMinutes(-30), now.AddDays(30));
        Assert.True(declined.RecordDecline(definitionId, now.AddMinutes(-29)));
        db.AddRange(source, declined);
        return true;
    }, Ct);

    // The outgoing worker runs until the Flow goes out to Meta's double.
    private static async Task<WhatsAppFlowMessageResponse> DispatchFlowAsync(WhatsAppAssistantScenario host)
    {
        var worker = new WhatsAppOutgoingDriver(host.Host.Services);
        for (var round = 0; round < 5 && !host.Cloud.Messages.OfType<WhatsAppFlowMessageResponse>().Any(); round++) await worker.ProcessNextAsync(Ct);
        return Assert.Single(host.Cloud.Messages.OfType<WhatsAppFlowMessageResponse>());
    }

    // The document is downloaded and read, its reading completes and the interpretation of its request is submitted.
    private static async Task<AssistantOperationRequest> ReadAndInterpretAsync(WhatsAppAssistantScenario host, string waMessageId, int readings = 1)
    {
        host.Operations.AllowSubmit = true;
        await ProcessAsync(host);
        var reading = host.Operations.SubmitRequests.Where(request => request.Document is not null).ElementAt(readings - 1);
        Assert.Equal(readings, host.Operations.SubmitRequests.Count(request => request.Document is not null));
        Assert.NotNull(reading.Document);
        host.Operations.Complete(new AssistantOperationResponse(reading.RequestId, "completed", null, null, null) { DocumentReading = Reading });
        await ProcessAsync(host);
        Assert.Equal(WhatsAppDocumentState.Read, (await MessageAsync(host, waMessageId)).DocumentState);
        return host.Operations.SubmitRequests.Last(request => request.Document is null);
    }

    private static async Task<AssistantObservedProposal> CompleteAsync(WhatsAppAssistantScenario host, WhatsAppAssistantContact person, AssistantOperationRequest operation,
        AssistantObservedProposal? proposal = null)
    {
        proposal ??= new AssistantObservedProposal(Guid.NewGuid(), Guid.NewGuid(), new("forms.documents.propose-entry", 1), new EntryPayload(),
            AssistantCapabilityRole.DocumentEntry);
        var outcome = new AssistantOperationResponse(operation.RequestId, "completed", proposal,
            new("http-fixture", 1, "http-fixture", 1, operation.OccurredAtUtc, operation.Context.ChannelId), null);
        host.Operations.Complete(outcome);
        await host.CompleteOutcomeAsync(person.ContactId, outcome, Ct);
        return proposal;
    }

    private sealed record EntryPayload : AssistantCapabilityPayload;

    private Task<WhatsAppAssistantScenario> CreateAsync(WhatsAppDocumentProbe probe, CapturingStructuredDocumentChannel inbox, bool capture = false,
        bool withLocation = false, FailingFlowReplyStateService.Failures? failures = null) =>
        WhatsAppAssistantScenario.CreateAsync(factory, Ct, builder => builder.ConfigureTestServices(services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IPrivateFileStore>(probe));
            services.Replace(ServiceDescriptor.Singleton<IWhatsAppMediaClient>(probe));
            services.Replace(ServiceDescriptor.Singleton<IStructuredDocumentChannel>(inbox));
            services.Replace(ServiceDescriptor.Singleton<IStructuredDocumentDecisionSource>(inbox));
            if (capture) WhatsAppAssistantCaptureFixture.Configure(services);
            if (failures is not null) FailingFlowReplyStateService.Configure(services, failures);
        }), withLocation: withLocation);

    private static async Task<JsonElement> ThreadAsync(HttpClient client, Guid contactId)
    {
        using var response = await client.GetAsync($"/api/whatsapp/chats/{contactId}/messages", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadJsonAsync();
    }

    private static JsonElement ThreadMessage(JsonElement thread, Guid id) =>
        thread.GetProperty("messages").EnumerateArray().Single(message => message.GetProperty("id").GetGuid() == id);

    private static JsonElement ThreadOutgoing(JsonElement thread, Guid id) =>
        thread.GetProperty("outgoing").EnumerateArray().Single(row => row.GetProperty("id").GetGuid() == id);

    private static JsonElement ThreadMessageOfKind(JsonElement thread, string kind) =>
        thread.GetProperty("messages").EnumerateArray().Single(message => message.GetProperty("kind").GetString() == kind);

    // Earlier taps closed without a proposal, on older questions or on the question being tested.
    private static Task<bool> OlderTapsAsync(WhatsAppAssistantScenario host, WhatsAppAssistantContact person, int count, string? replyId = null) => host.InTransactionAsync(async services =>
    {
        var db = services.GetRequiredService<ApplicationDbContext>();
        var contact = await db.Set<WhatsAppContact>().SingleAsync(item => item.Id == person.ContactId, Ct);
        var now = host.Clock.GetUtcNow().UtcDateTime;
        for (var index = 0; index < count; index++)
        {
            var at = replyId is null ? now.AddMinutes(-60).AddSeconds(index) : now;
            var tap = WhatsAppMessage.Inbound(contact.Id, MetaWebhook.UniqueWaMessageId(), WhatsAppMessageKind.ButtonReply, "Gastos",
                replyId ?? WhatsAppAssistantDocumentReplyCodec.Encode(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()), at);
            tap.Classify(WhatsAppMessagePurpose.Business); tap.SetInboundSequence(contact.RegisterInboundMessage()); tap.MarkProcessed(at); tap.MarkAssistantProcessed(at);
            var answered = WhatsAppAssistantRequest.Create(Guid.NewGuid(), contact.Id, tap.Id, person.RecipientId, person.RecipientId, WhatsAppAssistantRequestKind.Automatic,
                contact.ModeRevision, contact.LinkRevision, "{\"channelId\":\"fixture\"}", at, now.AddDays(30));
            Assert.True(answered.FinishWithoutReply(false, at));
            db.AddRange(tap, answered);
        }
        return true;
    }, Ct);

    // The person sends a location some time after the request went out.
    private static Task<Guid> LocationAsync(WhatsAppAssistantScenario host, Guid contactId) => host.InTransactionAsync(async services =>
    {
        host.Clock.Advance(TimeSpan.FromSeconds(30));
        var db = services.GetRequiredService<ApplicationDbContext>();
        var contact = await db.Set<WhatsAppContact>().SingleAsync(item => item.Id == contactId, Ct);
        var now = host.Clock.GetUtcNow().UtcDateTime;
        var message = WhatsAppMessage.Inbound(contact.Id, MetaWebhook.UniqueWaMessageId(), WhatsAppMessageKind.Location, null, null, now);
        message.RecordLocation(-34.603722m, -58.381592m);
        message.Classify(WhatsAppMessagePurpose.Business); message.SetInboundSequence(contact.RegisterInboundMessage()); message.MarkProcessed(now);
        contact.RecordInbound(contact.WaId, contact.UserIdentifier, contact.ProfileName, now); db.Add(message);
        return message.Id;
    }, Ct);

    /// <summary>A one-page PDF with a title of its own, so no two documents repeat each other.</summary>
    internal static byte[] Pdf()
    {
        using var output = new MemoryStream();
        using (var pdf = SKDocument.CreatePdf(output, new SKDocumentPdfMetadata { Title = Guid.NewGuid().ToString("N") }))
        {
            using var paint = new SKPaint { Color = SKColors.Black };
            pdf.BeginPage(200, 200).DrawRect(10, 10, 40, 20, paint);
            pdf.EndPage();
            pdf.Close();
        }
        return output.ToArray();
    }

    private static async Task<string> ReceiveAsync(WhatsAppAssistantScenario host, WhatsAppAssistantContact person, WhatsAppDocumentProbe probe, string? caption)
    {
        var contact = await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppContact>().AsNoTracking()
            .SingleAsync(row => row.Id == person.ContactId, Ct));
        var waMessageId = MetaWebhook.UniqueWaMessageId();
        var body = MetaWebhook.Build(contacts: [MetaWebhook.Contact(contact.WaId, contact.UserIdentifier, contact.ProfileName)],
            messages: [MetaWebhook.Document(waMessageId, contact.WaId, contact.UserIdentifier, host.Clock.GetUtcNow().UtcDateTime, "comprobante.pdf",
                "application/pdf", caption, sha256: Convert.ToBase64String(SHA256.HashData(probe.Bytes)))]);
        using var client = host.Client();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/webhooks/whatsapp") { Content = new ByteArrayContent(body) };
        request.Headers.Add("X-Hub-Signature-256", MetaWebhook.Sign(body));
        using var response = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return waMessageId;
    }

    private static Task<Guid> TapAsync(WhatsAppAssistantScenario host, Guid contactId, string replyId, string title) =>
        InboundAsync(host, contactId, WhatsAppMessageKind.ButtonReply, title, replyId);

    private static Task<Guid> InboundAsync(WhatsAppAssistantScenario host, Guid contactId, WhatsAppMessageKind kind, string body, string? replyId) => host.InTransactionAsync(async services =>
    {
        var db = services.GetRequiredService<ApplicationDbContext>();
        var contact = await db.Set<WhatsAppContact>().SingleAsync(item => item.Id == contactId, Ct);
        var now = host.Clock.GetUtcNow().UtcDateTime;
        var message = WhatsAppMessage.Inbound(contact.Id, MetaWebhook.UniqueWaMessageId(), kind, body, replyId, now);
        message.Classify(WhatsAppMessagePurpose.Business); message.SetInboundSequence(contact.RegisterInboundMessage()); message.MarkProcessed(now);
        contact.RecordInbound(contact.WaId, contact.UserIdentifier, contact.ProfileName, now); db.Add(message);
        return message.Id;
    }, Ct);

    private static Task ProcessAsync(WhatsAppAssistantScenario host) =>
        host.Host.Services.GetRequiredService<WhatsAppInboundProcessor>().ProcessPendingAsync(Ct);

    private static Task<WhatsAppMessage> MessageAsync(WhatsAppAssistantScenario host, string waMessageId) =>
        host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppMessage>().AsNoTracking()
            .SingleAsync(row => row.WaMessageId == waMessageId, Ct));

    private static Task<WhatsAppMessage> MessageByIdAsync(WhatsAppAssistantScenario host, Guid id) =>
        host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppMessage>().AsNoTracking().SingleAsync(row => row.Id == id, Ct));

    private static Task<WhatsAppAssistantRequest> ReferenceAsync(WhatsAppAssistantScenario host, Guid requestId) => host.ScopeAsync(services =>
        services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppAssistantRequest>().AsNoTracking().SingleAsync(row => row.RequestId == requestId, Ct));

    private static Task<WhatsAppOutgoingMessage> OutgoingAsync(WhatsAppAssistantScenario host, Guid outgoingId) => host.ScopeAsync(services =>
        services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppOutgoingMessage>().AsNoTracking().SingleAsync(row => row.Id == outgoingId, Ct));

    // The reply to a tap is the outgoing of the reference whose source is that tap.
    private static async Task<WhatsAppOutgoingMessage> ReplyAsync(WhatsAppAssistantScenario host, Guid contactId, Guid tapId)
    {
        var reference = await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppAssistantRequest>().AsNoTracking()
            .SingleAsync(row => row.ContactId == contactId && row.SourceMessageId == tapId, Ct));
        return await OutgoingAsync(host, reference.OutgoingId!.Value);
    }
}
