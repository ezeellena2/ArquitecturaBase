using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Files;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SkiaSharp;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

// AB-338, E6: the load conversed by WhatsApp from end to end, with Meta and the engine simulated and Formularios real. A form only
// conversing is created and published by HTTP; its capture, its proposal and its reading are the owner's, reached through the neutral
// ports. The person writes and taps through the signed webhook and the real inbound processor; the engine answers the load's proposal
// with the FieldIds of the published version, and what the load says goes to Meta through the real outgoing processor. The load is
// seeded with the domain, with the definition and the version published, so every walk starts at the load.
[Collection(ApiTestGroup.Name)]
public sealed class WhatsAppConversationalLoadCompositionTests(ApiFactory factory)
{
    private const string Replaced = "Ese resumen ya cambió. Usá los botones del último.";
    private const string What = "Se rompió la persiana del depósito";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Rules 3 and 4: what is missing is asked one at a time and «Confirmar» only comes with nothing required missing; what the
    // assistant deduced («urgente» → Alta) is marked to review with the person's words. What reached Meta is checked at the end.
    [Fact]
    public async Task Texts_fill_the_load_and_the_summary_with_its_three_buttons_comes_only_with_every_required_question_answered()
    {
        await using var host = await CreateHostAsync();
        var form = await PublishFormAsync(host);
        var person = await PersonAsync(host, form);
        var started = await LoadAsync(host, person.LoadId);

        var first = await SayAsync(host, person, What, WhatsAppConversationalLoadIntents.Change, Change(form.What, What, null));
        Assert.Equal(What, first.Text);
        var asked = await LoadAsync(host, person.LoadId);
        Assert.Equal((WhatsAppConversationalLoadState.InProgress, started.Revision + 1), (asked.State, asked.Revision));
        Assert.Equal(What, asked.Values[form.WhatKey]);
        Assert.False(asked.Values.ContainsKey(form.PriorityKey));
        var question = await NewOutgoingAsync(host, person, 0);
        Assert.DoesNotContain(question.SelectMany(message => message.QuickReplies), reply => WhatsAppConversationalLoadReplyCodec.TryParse(reply.Id, out _, out _, out _));
        var options = Assert.Single(question, message => message.QuickReplies.Count > 0);
        Assert.Equal(["Baja", "Media", "Alta"], options.QuickReplies.Select(reply => reply.Title));
        Assert.All(options.QuickReplies, reply => Assert.StartsWith(WhatsAppConversationalLoadReplyCodec.AnswerPrefix, reply.Id, StringComparison.Ordinal));
        await DeliverAsync(host, person);

        var sent = (await OutgoingAsync(host, person)).Count;
        await SayAsync(host, person, "Es urgente", WhatsAppConversationalLoadIntents.Change, Change(form.Priority, "Alta", "urgente"));
        var summarized = await LoadAsync(host, person.LoadId);
        Assert.Equal((WhatsAppConversationalLoadState.InProgress, asked.Revision + 1), (summarized.State, summarized.Revision));
        Assert.Equal(What, summarized.Values[form.WhatKey]);
        Assert.True(summarized.Values.ContainsKey(form.PriorityKey));
        Assert.Contains(form.Priority, summarized.ReviewFieldIds);
        var summary = Assert.Single(await NewOutgoingAsync(host, person, sent));
        Assert.Equal(WhatsAppOutgoingMessageKind.QuickReplies, summary.Kind);
        Assert.Contains("Alta", summary.Body, StringComparison.Ordinal);
        Assert.Contains("urgente", summary.Body, StringComparison.Ordinal);
        Assert.Equal(SummaryIds(summarized), summary.QuickReplies.Select(reply => reply.Id));
        await DeliverAsync(host, person);

        Assert.Empty(await RecordsAsync(host, form));

        // Meta got the question with its options and the summary with its three buttons, with the ids the load answers.
        var delivered = new List<(WhatsAppOutgoingMessageState State, string? FailureCode)>();
        foreach (var message in new[] { options, summary })
        {
            var row = await OutgoingAsync(host, message.Id);
            delivered.Add((row.State, row.FailureCode));
        }
        (WhatsAppOutgoingMessageState State, string? FailureCode)[] accepted =
            [(WhatsAppOutgoingMessageState.Accepted, null), (WhatsAppOutgoingMessageState.Accepted, null)];
        Assert.Equal(accepted, delivered);
        foreach (var message in new[] { options, summary })
            Assert.Contains(AtMeta(host, person).OfType<WhatsAppReplyButtonsMessage>(),
                buttons => buttons.Buttons.Select(button => button.Id).SequenceEqual(message.QuickReplies.Select(reply => reply.Id)));
    }

    // Rule 4: another text that changes a value is another revision with its own summary; «Confirmar» of the one before is an old
    // button, answered with its fixed text, and saves nothing.
    [Fact]
    public async Task A_correction_is_another_revision_and_confirm_of_the_previous_summary_answers_that_it_changed_without_saving()
    {
        await using var host = await CreateHostAsync();
        var form = await PublishFormAsync(host);
        var person = await PersonAsync(host, form);
        var (before, old) = await ToSummaryAsync(host, person, form);

        var sent = (await OutgoingAsync(host, person)).Count;
        await SayAsync(host, person, "Mejor ponele prioridad media", WhatsAppConversationalLoadIntents.Change, Change(form.Priority, "Media", "media"));
        var corrected = await LoadAsync(host, person.LoadId);
        Assert.Equal((WhatsAppConversationalLoadState.InProgress, before.Revision + 1), (corrected.State, corrected.Revision));
        Assert.NotEqual(before.Values[form.PriorityKey], corrected.Values[form.PriorityKey]);
        Assert.NotEqual(before.ReceiptId, corrected.ReceiptId);
        var latest = Assert.Single(await NewOutgoingAsync(host, person, sent));
        Assert.Equal(SummaryIds(corrected), latest.QuickReplies.Select(reply => reply.Id));
        await DeliverAsync(host, person);

        var tap = await TapAsync(host, person, old.QuickReplies[0]);
        var reply = await ReplyAsync(host, person, tap);
        Assert.Equal(Replaced, reply.Body);
        Assert.Empty(await RecordsAsync(host, form));
        var kept = await LoadAsync(host, person.LoadId);
        Assert.Equal((WhatsAppConversationalLoadState.InProgress, corrected.Revision, corrected.ReceiptId), (kept.State, kept.Revision, kept.ReceiptId));
        Assert.Equal(corrected.Values[form.PriorityKey], kept.Values[form.PriorityKey]);
        await DeliverAsync(host, person);
        await AssertTextAtMetaAsync(host, person, reply.Id);
    }

    // Rules 4 and 6: «Confirmar» of the latest summary saves once through the owner's capture, with the receipt of its revision; the
    // response reads in the app with its values and its origin, and a second tap answers the same without another response.
    [Fact]
    public async Task Confirm_of_the_latest_summary_saves_one_response_the_app_reads_and_a_second_tap_answers_the_same()
    {
        await using var host = await CreateHostAsync();
        var form = await PublishFormAsync(host);
        var person = await PersonAsync(host, form);
        var (summarized, summary) = await ToSummaryAsync(host, person, form);

        var first = await TapAsync(host, person, summary.QuickReplies[0]);
        var saved = await ReplyAsync(host, person, first);
        await DeliverAsync(host, person);
        var second = await TapAsync(host, person, summary.QuickReplies[0]);
        var again = await ReplyAsync(host, person, second);
        await DeliverAsync(host, person);

        var confirmed = await LoadAsync(host, person.LoadId);
        Assert.Equal((WhatsAppConversationalLoadState.Confirmed, summarized.Revision, summarized.ReceiptId), (confirmed.State, confirmed.Revision, confirmed.ReceiptId));
        Assert.Null(confirmed.ValuesJson);
        Assert.Null(confirmed.FilesJson);
        Assert.False(string.IsNullOrWhiteSpace(saved.Body));
        Assert.Equal(saved.Body, again.Body);
        Assert.True(await MarkedAsync(host, first) && await MarkedAsync(host, second));

        var record = Assert.Single(await RecordsAsync(host, form));
        var recordId = Assert.NotNull(confirmed.RecordId);
        Assert.Equal(recordId, record.GetProperty("id").GetGuid());
        var detail = await DetailAsync(host, form, recordId);
        Assert.Equal((form.DefinitionId, form.VersionId, "phone"),
            (detail.GetProperty("definitionId").GetGuid(), detail.GetProperty("versionId").GetGuid(), detail.GetProperty("channel").GetString()));
        var origin = detail.GetProperty("origin");
        Assert.Equal((summarized.ReceiptId, "phone", "Assistant", person.Contact.ContactId),
            (origin.GetProperty("sourceReceiptId").GetGuid(), origin.GetProperty("channelId").GetString(), origin.GetProperty("senderKind").GetString(),
                origin.GetProperty("conversationId").GetGuid()));
        var values = detail.GetProperty("values").EnumerateArray().ToDictionary(value => value.GetProperty("fieldId").GetGuid());
        Assert.Equal(What, Value(values[form.What]).GetString());
        Assert.Equal("Alta", Value(values[form.Priority]).GetProperty("label").GetString());
        Assert.True(!values.TryGetValue(form.When, out var when) || Value(when).ValueKind is JsonValueKind.Null or JsonValueKind.Undefined);

        await AssertTextAtMetaAsync(host, person, saved.Id);
        await AssertTextAtMetaAsync(host, person, again.Id);
    }

    // Rule 2 and CC-D6: cancelling with the button or with words ends the load, empties its values and saves nothing.
    [Fact]
    public async Task Cancelling_with_the_button_or_with_words_ends_the_load_without_values_and_saves_nothing()
    {
        await using var host = await CreateHostAsync();
        var form = await PublishFormAsync(host);
        var person = await PersonAsync(host, form);
        var (_, summary) = await ToSummaryAsync(host, person, form);

        var tap = await TapAsync(host, person, summary.QuickReplies[2]);
        var byButton = await LoadAsync(host, person.LoadId);
        Assert.Equal(WhatsAppConversationalLoadState.Cancelled, byButton.State);
        Assert.Null(byButton.ValuesJson);
        var cancelled = await ReplyAsync(host, person, tap);
        await DeliverAsync(host, person);
        await AssertTextAtMetaAsync(host, person, cancelled.Id);

        // Another load of the same conversation, cancelled with words after its first value.
        var other = person with { LoadId = (await StartLoadAsync(host, person.Contact, form)).Id };
        await SayAsync(host, other, "Se cortó la luz en la oficina", WhatsAppConversationalLoadIntents.Change, Change(form.What, "Se cortó la luz en la oficina", null));
        Assert.True((await LoadAsync(host, other.LoadId)).Values.ContainsKey(form.WhatKey));
        await DeliverAsync(host, other);
        var sent = (await OutgoingAsync(host, other)).Count;
        await SayAsync(host, other, "Cancelá, ya no hace falta", WhatsAppConversationalLoadIntents.Cancel);
        var byWords = await LoadAsync(host, other.LoadId);
        Assert.Equal(WhatsAppConversationalLoadState.Cancelled, byWords.State);
        Assert.Null(byWords.ValuesJson);
        var told = Assert.Single(await NewOutgoingAsync(host, other, sent));
        Assert.Equal(WhatsAppOutgoingMessageKind.Text, told.Kind);
        await DeliverAsync(host, other);
        await AssertTextAtMetaAsync(host, other, told.Id);

        Assert.Empty(await RecordsAsync(host, form));
    }

    // B3 with IPublicOrigin: the saved text and a repeated tap include the installation's public URL to the response in the app.
    [Fact]
    public async Task Confirm_with_public_origin_includes_the_app_link_on_first_and_repeated_taps()
    {
        await using var host = await CreateHostAsync(publicOrigin: new Uri("https://app.example/"));
        var form = await PublishFormAsync(host);
        var person = await PersonAsync(host, form);
        var (_, summary) = await ToSummaryAsync(host, person, form);

        var first = await TapAsync(host, person, summary.QuickReplies[0]);
        var saved = await ReplyAsync(host, person, first);
        await DeliverAsync(host, person);
        var second = await TapAsync(host, person, summary.QuickReplies[0]);
        var again = await ReplyAsync(host, person, second);
        await DeliverAsync(host, person);

        var confirmed = await LoadAsync(host, person.LoadId);
        var recordId = Assert.NotNull(confirmed.RecordId);
        var expectedUrl = $"https://app.example/formularios/{form.DefinitionId:D}/respuestas/{recordId:D}";
        Assert.Contains(expectedUrl, saved.Body, StringComparison.Ordinal);
        Assert.Equal(saved.Body, again.Body);
        await AssertTextAtMetaAsync(host, person, saved.Id);
        await AssertTextAtMetaAsync(host, person, again.Id);
    }

    // E5 in real composition: a required photo question stays missing until a photo arrives by webhook; the processor stores and attaches
    // it without the model, shows the summary, and «Confirmar» seals the photo into the response read by HTTP.
    [Fact]
    public async Task A_photo_sent_to_a_form_with_a_photo_question_is_attached_and_saved_in_the_response()
    {
        var probe = new WhatsAppDocumentProbe { Bytes = Jpeg() };
        await using var host = await CreateHostAsync(probe: probe);
        var form = await PublishFormAsync(host, withPhotos: true);
        var person = await PersonAsync(host, form);

        await SayAsync(host, person, What, WhatsAppConversationalLoadIntents.Change, Change(form.What, What, null));
        await DeliverAsync(host, person);
        var sentAfterText = (await OutgoingAsync(host, person)).Count;
        await SayAsync(host, person, "Prioridad alta", WhatsAppConversationalLoadIntents.Change, Change(form.Priority, "Alta", "alta"));
        var askPhoto = Assert.Single(await NewOutgoingAsync(host, person, sentAfterText));
        Assert.Contains("Mandame *Fotos* por acá.", askPhoto.Body, StringComparison.Ordinal);
        Assert.DoesNotContain(askPhoto.QuickReplies, reply => WhatsAppConversationalLoadReplyCodec.TryParse(reply.Id, out _, out _, out _));
        await DeliverAsync(host, person);

        var beforePhotoSubmits = host.Operations.SubmitRequests.Count;
        var beforePhotoOutgoing = (await OutgoingAsync(host, person)).Count;
        host.Clock.Advance(TimeSpan.FromMinutes(11));
        var sha = Convert.ToBase64String(SHA256.HashData(probe.Bytes));
        await WebhookAsync(host, person, MetaWebhook.Image(MetaWebhook.UniqueWaMessageId(), person.WaId, person.UserIdentifier,
            host.Clock.GetUtcNow().UtcDateTime, caption: null, sha256: sha));
        host.Clock.Advance(TimeSpan.FromMinutes(1));
        for (var round = 0; round < 4 && (await OutgoingAsync(host, person)).Count == beforePhotoOutgoing; round++)
            await ProcessInboundAsync(host);

        Assert.Equal(beforePhotoSubmits, host.Operations.SubmitRequests.Count);
        var loaded = await LoadAsync(host, person.LoadId);
        Assert.Single(loaded.Files);
        var summary = Assert.Single(await NewOutgoingAsync(host, person, beforePhotoOutgoing));
        Assert.StartsWith("Sumé la foto a *Fotos* (1 de 3).", summary.Body, StringComparison.Ordinal);
        Assert.Equal(SummaryIds(loaded), summary.QuickReplies.Select(reply => reply.Id));
        await DeliverAsync(host, person);

        var tap = await TapAsync(host, person, summary.QuickReplies[0]);
        var saved = await ReplyAsync(host, person, tap);
        await DeliverAsync(host, person);
        await AssertTextAtMetaAsync(host, person, saved.Id);

        var confirmed = await LoadAsync(host, person.LoadId);
        var recordId = Assert.NotNull(confirmed.RecordId);
        var detail = await DetailAsync(host, form, recordId);
        var values = detail.GetProperty("values").EnumerateArray().ToDictionary(value => value.GetProperty("fieldId").GetGuid());
        var photos = Value(values[Assert.NotNull(form.Photos)]).EnumerateArray().ToArray();
        var savedPhoto = Assert.Single(photos);
        Assert.Equal(("image/jpeg", (long)probe.Bytes.Length),
            (savedPhoto.GetProperty("contentType").GetString(), savedPhoto.GetProperty("size").GetInt64()));
    }

    private async Task<WhatsAppAssistantScenario> CreateHostAsync(Uri? publicOrigin = null, WhatsAppDocumentProbe? probe = null)
    {
        Assert.SkipUnless(factory.Services.GetService<IStructuredFormPublicationDriver>() is not null,
            "The optional structured form publisher must be installed for this composition test.");
        var host = await WhatsAppAssistantScenario.CreateAsync(factory, Ct, builder => builder.ConfigureTestServices(services =>
        {
            // Until WhatsApp registers its own (E6), a form can only take the conversation with a channel that carries it.
            services.AddScoped<IStructuredConversationChannel, WhatsAppConversationChannelDouble>();
            if (publicOrigin is not null)
                services.Replace(ServiceDescriptor.Singleton<IPublicOrigin>(new FixedPublicOrigin(publicOrigin)));
            // The copies of the chat in a private store in memory: the tests' own is off.
            services.RemoveAll<IPrivateFileStore>();
            services.AddSingleton<IPrivateFileStore>(new MemoryConversationFiles());
            if (probe is not null)
                services.Replace(ServiceDescriptor.Singleton<IWhatsAppMediaClient>(probe));
        }));
        // The engine is the double: every turn is submitted, and the test completes it with the load's proposal.
        host.Operations.AllowSubmit = true;
        return host;
    }

    // «Reporte de incidencia», only conversing, created and published by HTTP by an author of its own.
    private static async Task<IncidentForm> PublishFormAsync(WhatsAppAssistantScenario host, bool withPhotos = false)
    {
        var author = await AuthorAsync(host);
        using var client = host.Client(author);
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("es");
        var draftFieldsList = new List<object>
        {
            new { localId = "what", type = "shortText", required = true, maxLength = 300, label = new { es = "Qué pasó", en = "What happened" } },
            new
            {
                localId = "priority", type = "choice", required = true, label = new { es = "Prioridad", en = "Priority" },
                options = new[]
                {
                    new { localId = "low", label = new { es = "Baja", en = "Low" } },
                    new { localId = "medium", label = new { es = "Media", en = "Medium" } },
                    new { localId = "high", label = new { es = "Alta", en = "High" } },
                },
            },
            new { localId = "when", type = "date", required = false, label = new { es = "Cuándo pasó", en = "When it happened" } },
        };
        if (withPhotos)
            draftFieldsList.Add(new
            {
                localId = "photos", type = "photo", required = true, label = new { es = "Fotos", en = "Photos" },
                files = new { minFiles = 1, maxFiles = 3, photoSource = "cameraOrGallery" },
            });
        using var created = await client.PostAsJsonAsync("/api/forms/definitions", new
        {
            requestId = Guid.NewGuid(), name = new { es = "Reporte de incidencia", en = "Incident report" },
            prefix = "IN" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), offerWhen = "Cuando alguien cuenta una incidencia.",
            draft = new
            {
                format = 1, culture = "es", submitLabel = new { es = "Enviar", en = "Send" }, channelModes = new[] { "conversation" },
                fields = draftFieldsList.ToArray(),
            },
        }, Ct);
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        var definition = (await created.ReadJsonAsync()).GetProperty("definition");
        var definitionId = definition.GetProperty("id").GetGuid();
        var fields = definition.GetProperty("draft").GetProperty("fields").EnumerateArray().ToArray();

        var attempt = JsonNode.Parse(definition.GetRawText())!.AsObject();
        foreach (var key in new[] { "id", "prefixLocked", "revision", "offerWhen", "conversationProblems" }) attempt.Remove(key);
        attempt["expectedRevision"] = definition.GetProperty("revision").GetInt64();
        var draftFields = attempt["draft"]!["fields"]!.AsArray();
        for (var index = 0; index < draftFields.Count; index++)
        {
            draftFields[index]!["localId"] = "field-" + index;
            draftFields[index]!.AsObject().Remove("key");
            draftFields[index]!.AsObject().Remove("replacesFieldId");
            if (draftFields[index]!["options"] is JsonArray choices)
                for (var option = 0; option < choices.Count; option++) choices[option]!["localId"] = "option-" + option;
        }
        using var check = await client.PostAsJsonAsync($"/api/forms/definitions/{definitionId}/publication-checks", attempt, Ct);
        Assert.True(check.StatusCode == HttpStatusCode.OK, await check.Content.ReadAsStringAsync(Ct));
        var checkedBody = await check.ReadJsonAsync();
        Assert.True(checkedBody.GetProperty("canAccept").GetBoolean(), checkedBody.GetRawText());
        attempt["requestId"] = Guid.NewGuid().ToString();
        attempt["checkToken"] = checkedBody.GetProperty("checkToken").GetString();
        using var accepted = await client.PostAsJsonAsync($"/api/forms/definitions/{definitionId}/publications", attempt, Ct);
        Assert.True(accepted.StatusCode == HttpStatusCode.Accepted, await accepted.Content.ReadAsStringAsync(Ct));
        var receipt = await accepted.ReadJsonAsync();
        // Only conversing: it publishes at once, without a Flow nor Meta.
        Assert.Equal("Published", receipt.GetProperty("state").GetString());

        return new(author, definitionId, receipt.GetProperty("versionId").GetGuid(),
            fields[0].GetProperty("fieldId").GetGuid(), fields[0].GetProperty("key").GetString()!,
            fields[1].GetProperty("fieldId").GetGuid(), fields[1].GetProperty("key").GetString()!,
            fields[2].GetProperty("fieldId").GetGuid(),
            withPhotos ? fields[3].GetProperty("fieldId").GetGuid() : null);
    }

    // An author with the core's repositories: builds, publishes and reads the responses, and the chat of their origin.
    private static Task<Guid> AuthorAsync(WhatsAppAssistantScenario host) => host.InTransactionAsync(async services =>
    {
        var role = "conversation-author-" + Guid.NewGuid().ToString("N");
        await services.GetRequiredService<IRoleRepository>().CreateAsync(role, null,
            ["formtemplates.read", "formtemplates.manage", "formtemplates.publish", "formrecords.read", WhatsAppPermissions.Read], Ct);
        var users = services.GetRequiredService<IUserRepository>();
        var user = await users.CreateAsync(Email.Create(role + "@example.com").Value, null, false, "Autora ficticia", "es", Ct);
        await users.SetRolesAsync(user.Id, [role], Ct);
        return user.Id;
    }, Ct);

    // A linked person in Atención automática (formrecords.create) with the load of the published version in course.
    private static async Task<Person> PersonAsync(WhatsAppAssistantScenario host, IncidentForm form)
    {
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await StartLoadAsync(host, contact, form);
        var row = await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppContact>().AsNoTracking()
            .SingleAsync(item => item.Id == contact.ContactId, Ct));
        return new(contact, row.WaId!, row.UserIdentifier, row.ProfileName, load.Id);
    }

    // The load starts as the proposal of the form starts it (B1), with its definition and its published version.
    private static Task<WhatsAppConversationalLoad> StartLoadAsync(WhatsAppAssistantScenario host, WhatsAppAssistantContact contact, IncidentForm form) =>
        host.InTransactionAsync(async services =>
        {
            var db = services.GetRequiredService<ApplicationDbContext>();
            var row = await db.Set<WhatsAppContact>().SingleAsync(item => item.Id == contact.ContactId, Ct);
            var now = host.Clock.GetUtcNow().UtcDateTime;
            var load = WhatsAppConversationalLoad.Start(row.Id, form.DefinitionId, form.VersionId, contact.RecipientId, row.LinkRevision, "es", now, 24);
            db.Add(load);
            // What the person wrote before the load was attended by the turn that started it.
            foreach (var message in await db.Set<WhatsAppMessage>().Where(item => item.ContactId == row.Id && item.Direction == WhatsAppMessageDirection.Inbound
                && item.Kind != WhatsAppMessageKind.ButtonReply && item.AssistantProcessedAtUtc == null).ToListAsync(Ct)) message.MarkAssistantProcessed(now);
            return load;
        }, Ct);

    // Turn 1 gives «Qué pasó» and turn 2 the priority: the summary of the load, with its buttons.
    private static async Task<(WhatsAppConversationalLoad Load, WhatsAppOutgoingMessage Summary)> ToSummaryAsync(WhatsAppAssistantScenario host,
        Person person, IncidentForm form)
    {
        await SayAsync(host, person, What, WhatsAppConversationalLoadIntents.Change, Change(form.What, What, null));
        await DeliverAsync(host, person);
        var sent = (await OutgoingAsync(host, person)).Count;
        await SayAsync(host, person, "Es urgente", WhatsAppConversationalLoadIntents.Change, Change(form.Priority, "Alta", "urgente"));
        var load = await LoadAsync(host, person.LoadId);
        var summary = Assert.Single(await NewOutgoingAsync(host, person, sent));
        Assert.Equal(SummaryIds(load), summary.QuickReplies.Select(reply => reply.Id));
        await DeliverAsync(host, person);
        return (load, summary);
    }

    // The person writes through the signed webhook; the inbound round sends the load's turn to the engine, which proposes on the load
    // and the revision it read; the next round reads the answer and the load applies it.
    private static async Task<AssistantOperationRequest> SayAsync(WhatsAppAssistantScenario host, Person person, string text, string intent,
        params WhatsAppConversationalLoadProposedChange[] changes)
    {
        var submitted = host.Operations.SubmitRequests.Count;
        host.Clock.Advance(TimeSpan.FromSeconds(10));
        await WebhookAsync(host, person, MetaWebhook.Text(MetaWebhook.UniqueWaMessageId(), person.WaId, person.UserIdentifier,
            host.Clock.GetUtcNow().UtcDateTime, text));
        await ProcessInboundAsync(host);
        Assert.Equal(submitted + 1, host.Operations.SubmitRequests.Count);
        var operation = host.Operations.SubmitRequests[^1];
        Assert.Equal([WhatsAppAssistantAccessPolicy.LoadProposal], operation.Context.AllowedCapabilities);
        var load = await LoadAsync(host, person.LoadId);
        var outcome = new AssistantOperationResponse(operation.RequestId, "completed",
            new AssistantObservedProposal(Guid.NewGuid(), Guid.NewGuid(), WhatsAppAssistantAccessPolicy.LoadProposal,
                new WhatsAppConversationalLoadProposalPayload(load.Id, load.Revision, intent, changes)),
            new("http-fixture", 1, "http-fixture", 1, operation.OccurredAtUtc, operation.Context.ChannelId), null);
        host.Operations.Complete(outcome);
        await ProcessInboundAsync(host);
        return operation;
    }

    // A tap on a button, as Meta sends it, attended by the inbound round.
    private static async Task<Guid> TapAsync(WhatsAppAssistantScenario host, Person person, WhatsAppOutgoingQuickReply button)
    {
        host.Clock.Advance(TimeSpan.FromSeconds(10));
        var waMessageId = MetaWebhook.UniqueWaMessageId();
        await WebhookAsync(host, person, MetaWebhook.ButtonReply(waMessageId, person.WaId, person.UserIdentifier, host.Clock.GetUtcNow().UtcDateTime,
            button.Id, button.Title));
        await ProcessInboundAsync(host);
        return await host.ScopeAsync(async services => (await services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppMessage>().AsNoTracking()
            .SingleAsync(row => row.WaMessageId == waMessageId, Ct)).Id);
    }

    private static async Task WebhookAsync(WhatsAppAssistantScenario host, Person person, JsonObject message)
    {
        var body = MetaWebhook.Build(contacts: [MetaWebhook.Contact(person.WaId, person.UserIdentifier, person.ProfileName)], messages: [message]);
        using var client = host.Client();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/webhooks/whatsapp") { Content = new ByteArrayContent(body) };
        request.Headers.Add("X-Hub-Signature-256", MetaWebhook.Sign(body));
        using var response = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static Task ProcessInboundAsync(WhatsAppAssistantScenario host) =>
        host.Host.Services.GetRequiredService<WhatsAppInboundProcessor>().ProcessPendingAsync(Ct);

    // The person's queue to Meta, as the round of their contact sends it, until nothing is left.
    private static async Task DeliverAsync(WhatsAppAssistantScenario host, Person person)
    {
        var driver = new WhatsAppOutgoingDriver(host.Host.Services);
        for (var round = 0; round < 20; round++)
            if (!await driver.ProcessContactAsync(person.Contact.ContactId, Ct)) return;
        Assert.Fail("The outgoing queue of the person did not empty.");
    }

    private static WhatsAppOutboundMessage[] AtMeta(WhatsAppAssistantScenario host, Person person) =>
        [.. host.Cloud.Messages.Where(message => message.To.Value == "+" + person.WaId)];

    private static async Task AssertTextAtMetaAsync(WhatsAppAssistantScenario host, Person person, Guid outgoingId)
    {
        var outgoing = await OutgoingAsync(host, outgoingId);
        Assert.Equal((WhatsAppOutgoingMessageState.Accepted, (string?)null), (outgoing.State, outgoing.FailureCode));
        Assert.Contains(AtMeta(host, person).OfType<WhatsAppTextMessage>(), message => message.Body == outgoing.Body);
    }

    // A value the engine proposes for a question, by the FieldId of the published version, and the words it heard.
    private static WhatsAppConversationalLoadProposedChange Change(Guid fieldId, string? value, string? heard) => new(fieldId, value, heard);

    // «Confirmar», «Cambiar algo» and «Cancelar» of the load and its revision.
    private static string[] SummaryIds(WhatsAppConversationalLoad load) =>
    [
        WhatsAppConversationalLoadReplyCodec.Encode(load.Id, load.Revision, WhatsAppConversationalLoadReplyCodec.Confirm),
        WhatsAppConversationalLoadReplyCodec.Encode(load.Id, load.Revision, WhatsAppConversationalLoadReplyCodec.Change),
        WhatsAppConversationalLoadReplyCodec.Encode(load.Id, load.Revision, WhatsAppConversationalLoadReplyCodec.Cancel),
    ];

    private static Task<WhatsAppConversationalLoad> LoadAsync(WhatsAppAssistantScenario host, Guid loadId) => host.ScopeAsync(services =>
        services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppConversationalLoad>().AsNoTracking().SingleAsync(item => item.Id == loadId, Ct));

    private static Task<List<WhatsAppOutgoingMessage>> OutgoingAsync(WhatsAppAssistantScenario host, Person person) => host.ScopeAsync(services =>
        services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppOutgoingMessage>().AsNoTracking()
            .Where(row => row.ContactId == person.Contact.ContactId).OrderBy(row => row.RequestedAtUtc).ThenBy(row => row.Id).ToListAsync(Ct));

    private static async Task<WhatsAppOutgoingMessage[]> NewOutgoingAsync(WhatsAppAssistantScenario host, Person person, int before) =>
        [.. (await OutgoingAsync(host, person)).Skip(before)];

    private static Task<WhatsAppOutgoingMessage> OutgoingAsync(WhatsAppAssistantScenario host, Guid outgoingId) => host.ScopeAsync(services =>
        services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppOutgoingMessage>().AsNoTracking().SingleAsync(row => row.Id == outgoingId, Ct));

    // What the load answered to a tap: the outgoing of the reference the tap left.
    private static async Task<WhatsAppOutgoingMessage> ReplyAsync(WhatsAppAssistantScenario host, Person person, Guid tapId)
    {
        var reference = await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppAssistantRequest>().AsNoTracking()
            .SingleOrDefaultAsync(row => row.ContactId == person.Contact.ContactId && row.SourceMessageId == tapId, Ct));
        return await OutgoingAsync(host, Assert.NotNull(reference?.OutgoingId));
    }

    private static Task<bool> MarkedAsync(WhatsAppAssistantScenario host, Guid tapId) => host.ScopeAsync(async services =>
        (await services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppMessage>().AsNoTracking().SingleAsync(item => item.Id == tapId, Ct))
            .AssistantProcessedAtUtc is not null);

    // The responses of the form as the app lists them.
    private static async Task<JsonElement[]> RecordsAsync(WhatsAppAssistantScenario host, IncidentForm form)
    {
        using var client = host.Client(form.Author);
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("es");
        using var sheet = await client.PostAsJsonAsync($"/api/forms/definitions/{form.DefinitionId}/records/search", new { }, Ct);
        Assert.True(sheet.StatusCode == HttpStatusCode.OK, await sheet.Content.ReadAsStringAsync(Ct));
        return [.. (await sheet.ReadJsonAsync()).GetProperty("records").GetProperty("items").EnumerateArray()];
    }

    // A response as the app opens it.
    private static async Task<JsonElement> DetailAsync(WhatsAppAssistantScenario host, IncidentForm form, Guid recordId)
    {
        using var client = host.Client(form.Author);
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("es");
        using var detail = await client.GetAsync($"/api/forms/records/{recordId}", Ct);
        Assert.True(detail.StatusCode == HttpStatusCode.OK, await detail.Content.ReadAsStringAsync(Ct));
        return await detail.ReadJsonAsync();
    }

    private static JsonElement Value(JsonElement answer) => answer.TryGetProperty("value", out var value) ? value : default;

    private static byte[] Jpeg()
    {
        using var bitmap = new SKBitmap(8, 8);
        bitmap.Erase(SKColors.Gray);
        using var image = SKImage.FromBitmap(bitmap);
        return image.Encode(SKEncodedImageFormat.Jpeg, 80).ToArray();
    }

    private sealed class FixedPublicOrigin(Uri value) : IPublicOrigin
    {
        public Uri? Value => value;
    }

    private sealed class MemoryConversationFiles : IPrivateFileStore
    {
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte[]> objects = new(StringComparer.Ordinal);
        public bool IsAvailable => true;

        public async IAsyncEnumerable<ArquitecturaBase.Application.Models.Files.PrivateFileObjectRow> ListAsync(DateTime olderThanUtc,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.CompletedTask;
            yield break;
        }

        public async Task<bool> WriteOnceAsync(string key, Stream content, string contentType, CancellationToken cancellationToken)
        {
            using var buffer = new MemoryStream();
            await content.CopyToAsync(buffer, cancellationToken);
            return objects.TryAdd(key, buffer.ToArray());
        }

        public async Task WriteAsync(string key, Stream content, string contentType, CancellationToken cancellationToken)
        {
            using var buffer = new MemoryStream();
            await content.CopyToAsync(buffer, cancellationToken);
            objects[key] = buffer.ToArray();
        }

        public Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken) =>
            Task.FromResult<Stream?>(objects.TryGetValue(key, out var bytes) ? new MemoryStream(bytes, writable: false) : null);

        public Task<ArquitecturaBase.Application.Models.Files.PrivateFileHeader?> ReadHeaderAsync(string key, int headerBytes, CancellationToken cancellationToken) =>
            Task.FromResult(objects.TryGetValue(key, out var bytes)
                ? new ArquitecturaBase.Application.Models.Files.PrivateFileHeader(bytes.LongLength, bytes[..Math.Min(bytes.Length, headerBytes)])
                : null);

        public Task DeleteAsync(string key, CancellationToken cancellationToken)
        {
            objects.TryRemove(key, out _);
            return Task.CompletedTask;
        }

        public Task DeleteIfUnchangedAsync(string key, string version, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed record IncidentForm(Guid Author, Guid DefinitionId, Guid VersionId, Guid What, string WhatKey, Guid Priority, string PriorityKey,
        Guid When, Guid? Photos = null);

    private sealed record Person(WhatsAppAssistantContact Contact, string WaId, string? UserIdentifier, string? ProfileName, Guid LoadId);
}
