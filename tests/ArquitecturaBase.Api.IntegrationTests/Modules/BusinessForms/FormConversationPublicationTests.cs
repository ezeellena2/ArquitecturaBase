using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.BusinessForms;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Modules.BusinessForms.Documents;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.BusinessForms;

// CC1-A and regla 8 (AB-338, E3): a form says how a channel completes it, publishes with its modes and each reader of versions
// follows them. Its intact bodies go to forms-http/conversation for the front; the check is not exported because it carries a ticket.
public sealed partial class FormPublicationEndpointsTests
{
    [Fact]
    public async Task With_the_whatsapp_module_the_installation_offers_the_conversation()
    {
        using var client = Factory.CreateClient();

        using var presentation = await client.GetAsync("/api/settings/presentation", Ct);

        var features = (await presentation.ReadJsonAsync()).GetProperty("installedFeatures").EnumerateArray().Select(value => value.GetString()).ToArray();
        Assert.Contains("whatsapp", features);
        Assert.Contains("form-conversation", features);
    }

    [Fact]
    public async Task Without_a_channel_that_carries_the_conversation_the_mode_is_refused_and_not_offered()
    {
        using var credentials = await OperatorAsync([BusinessFormsPermissions.Read, BusinessFormsPermissions.Manage, BusinessFormsPermissions.Publish]);
        await using var host = WithoutConversationHost();
        using var client = InHost(host, credentials);
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("es");
        var form = Payload("No conversation " + Guid.NewGuid().ToString("N")[..10]); form["draft"]!["channelModes"] = new JsonArray("conversation");

        using var refused = await client.PostAsJsonAsync("/api/forms/definitions", form, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.True((await refused.ReadJsonAsync()).GetProperty("errors").TryGetProperty("draft.channelModes", out _));
        using var presentation = await client.GetAsync("/api/settings/presentation", Ct);
        Assert.DoesNotContain("form-conversation", (await presentation.ReadJsonAsync()).GetProperty("installedFeatures").EnumerateArray().Select(value => value.GetString()));
    }

    [Fact]
    public async Task A_form_only_conversing_publishes_at_once_and_no_reader_of_the_channel_form_offers_it()
    {
        using var credentials = await OperatorAsync([BusinessFormsPermissions.Read, BusinessFormsPermissions.Manage, BusinessFormsPermissions.Publish,
            BusinessFormsPermissions.RecordsCreate, BusinessFormsPermissions.RecordsRead]);
        await using var host = ConversationHost();
        using var client = InHost(host, credentials);
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("es");
        var form = Payload("Conversation " + Guid.NewGuid().ToString("N")[..10]); form["draft"]!["channelModes"] = new JsonArray("conversation");
        form["offerWhen"] = "Cuando alguien cuenta un problema.";
        using var created = await client.PostAsJsonAsync("/api/forms/definitions", form, Ct);
        var saved = await CaptureContractAsync(created, HttpStatusCode.Created, "conversation", "created");
        var id = saved.GetProperty("definition").GetProperty("id").GetGuid();
        Assert.Equal(["conversation"], saved.GetProperty("definition").GetProperty("draft").GetProperty("channelModes").EnumerateArray().Select(value => value.GetString()!).ToArray());

        using var check = await client.PostAsJsonAsync($"/api/forms/definitions/{id}/publication-checks", CheckPayload(saved), Ct);
        var checkedResult = await check.ReadJsonAsync();
        Assert.True(checkedResult.GetProperty("canAccept").GetBoolean());
        Assert.Empty(checkedResult.GetProperty("channels").EnumerateArray());
        Assert.Empty(checkedResult.GetProperty("issues").EnumerateArray());
        var attempt = CheckPayload(saved); attempt["requestId"] = Guid.NewGuid().ToString();
        attempt["checkToken"] = checkedResult.GetProperty("checkToken").GetString();
        using var accepted = await client.PostAsJsonAsync($"/api/forms/definitions/{id}/publications", attempt, Ct);
        var receipt = await CaptureContractAsync(accepted, HttpStatusCode.Accepted, "conversation", "accepted");
        Assert.Equal("Published", receipt.GetProperty("state").GetString());
        using var replay = await client.PostAsJsonAsync($"/api/forms/definitions/{id}/publications", attempt, Ct);
        Assert.Equal(receipt.GetRawText(), (await replay.ReadJsonAsync()).GetRawText());
        using var status = await client.GetAsync(receipt.GetProperty("recoveryPath").GetString(), Ct);
        var state = await CaptureContractAsync(status, HttpStatusCode.OK, "conversation", "status-es");
        Assert.NotEmpty(state.GetProperty("cultures").EnumerateArray());

        using var detail = await client.GetAsync($"/api/forms/definitions/{id}", Ct);
        var loaded = await CaptureContractAsync(detail, HttpStatusCode.OK, "conversation", "detail-es");
        var active = loaded.GetProperty("publication").GetProperty("activeVersion");
        Assert.Equal(["conversation"], active.GetProperty("channelModes").EnumerateArray().Select(value => value.GetString()!).ToArray());
        Assert.False(active.TryGetProperty("appOnly", out _));
        Assert.False(loaded.GetProperty("capabilities").GetProperty("canPreview").GetBoolean());

        var version = await factory.ExecuteDbContextAsync(db => db.Set<BusinessFormVersion>().AsNoTracking().SingleAsync(value => value.DefinitionId == id, Ct));
        Assert.Equal((false, FormChannelModes.Conversation, (string?)null), (version.AppOnly, version.ChannelModes, version.DocumentReadingJson));
        Assert.NotEmpty(version.PublishedCultures!);

        // The table of regla 8, row by row.
        var name = saved.GetProperty("definition").GetProperty("name").GetProperty("es").GetString()!;
        var read = await host.Services.CreateAsyncScope().ServiceProvider.ReadFormsAsync(id, version.Id, name, Ct);
        Assert.Null(read.Selection);
        Assert.DoesNotContain(read.List, row => row.DefinitionId == id);
        Assert.Empty(read.SuggestionTargets);
        // AB-338, B1 (E4): a version conversed is a candidate of the assistant, which starts a load with it instead of sending a form.
        Assert.Contains(read.Assistant, row => row.DefinitionId == id && row.Converses);
        Assert.NotNull(read.AssistantCandidate);
        Assert.Contains(read.ChannelForms, row => row.DefinitionId == id);
        await AssertOnlyOfferedWithAChannelFormAsync(host, id, version.Id);
        Assert.DoesNotContain(read.AppOnly, row => row.DefinitionId == id);
        Assert.DoesNotContain(read.ReadingForms, row => row.DefinitionId == id);

        // Its responses read in the sheet and the detail like any other.
        var fieldId = saved.GetProperty("definition").GetProperty("draft").GetProperty("fields")[0].GetProperty("fieldId").GetGuid();
        using var sent = await client.PostAsync($"/api/forms/entries/{id}", new MultipartFormDataContent
        {
            { new StringContent(Guid.NewGuid().ToString("D")), "requestId" },
            { new StringContent(version.Id.ToString("D")), "versionId" },
            { new StringContent(JsonSerializer.Serialize(new[] { new { fieldId, value = "Ana Ruiz" } }, JsonSerializerOptions.Web)), "answers" },
        }, Ct);
        Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
        var recordId = (await sent.ReadJsonAsync()).GetProperty("recordId").GetGuid();
        using var sheet = await client.PostAsJsonAsync($"/api/forms/definitions/{id}/records/search", new { }, Ct);
        var rows = await sheet.ReadJsonAsync();
        Assert.Equal(version.Id, Assert.Single(rows.GetProperty("versions").EnumerateArray()).GetProperty("id").GetGuid());
        using var record = await client.GetAsync($"/api/forms/records/{recordId}", Ct);
        Assert.Equal(HttpStatusCode.OK, record.StatusCode);
    }

    [Fact]
    public async Task With_both_modes_the_form_publishes_through_the_channel_and_is_offered_both_ways()
    {
        using var credentials = await OperatorAsync([BusinessFormsPermissions.Read, BusinessFormsPermissions.Manage, BusinessFormsPermissions.Publish]);
        await using var host = ConversationHost();
        using var client = InHost(host, credentials);
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("es");
        var form = Payload("Both " + Guid.NewGuid().ToString("N")[..10]); form["draft"]!["channelModes"] = new JsonArray("channelForm", "conversation");
        var (id, version) = await PublishThroughChannelAsync(host, client, form);

        Assert.Equal(FormChannelModes.ChannelForm | FormChannelModes.Conversation, version.ChannelModes);
        var read = await host.Services.CreateAsyncScope().ServiceProvider.ReadFormsAsync(id, version.Id, form["name"]!["es"]!.GetValue<string>(), Ct);
        Assert.NotNull(read.Selection);
        Assert.Contains(read.List, row => row.DefinitionId == id);
    }

    [Fact]
    public async Task With_the_form_checked_a_question_that_does_not_load_by_chatting_warns_and_the_conversation_is_not_sealed()
    {
        using var credentials = await OperatorAsync([BusinessFormsPermissions.Read, BusinessFormsPermissions.Manage, BusinessFormsPermissions.Publish]);
        await using var host = ConversationHost();
        using var client = InHost(host, credentials);
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("es");
        var form = Payload("Warns " + Guid.NewGuid().ToString("N")[..10]); form["draft"]!["channelModes"] = new JsonArray("channelForm", "conversation");
        form["draft"]!["fields"]![0]!["type"] = "longText"; form["draft"]!["fields"]![0]!["maxLength"] = 4000;
        using var created = await client.PostAsJsonAsync("/api/forms/definitions", form, Ct);
        var saved = await CaptureContractAsync(created, HttpStatusCode.Created, "conversation", "created-too-large");
        var problem = Assert.Single(saved.GetProperty("definition").GetProperty("conversationProblems").EnumerateArray());
        Assert.Equal("Forms.Conversation.ReadingTooLarge", problem.GetProperty("code").GetString());
        var id = saved.GetProperty("definition").GetProperty("id").GetGuid();

        using var check = await client.PostAsJsonAsync($"/api/forms/definitions/{id}/publication-checks", CheckPayload(saved), Ct);
        Assert.True(check.IsSuccessStatusCode, await check.Content.ReadAsStringAsync(Ct));
        var checkedResult = await check.ReadJsonAsync();
        Assert.True(checkedResult.GetProperty("canAccept").GetBoolean());
        Assert.Equal("Forms.Conversation.ReadingTooLarge", Assert.Single(checkedResult.GetProperty("warnings").EnumerateArray()).GetProperty("code").GetString());
        var version = await AcceptAsync(host, client, id, saved, checkedResult);
        Assert.Equal(FormChannelModes.ChannelForm, version.ChannelModes);

        var only = EditPayload(saved); only["draft"]!["channelModes"] = new JsonArray("conversation");
        using var edited = await client.PutAsJsonAsync($"/api/forms/definitions/{id}/draft", only, Ct);
        var current = await edited.ReadJsonAsync();
        using var blocked = await client.PostAsJsonAsync($"/api/forms/definitions/{id}/publication-checks", CheckPayload(current), Ct);
        var blockedResult = await blocked.ReadJsonAsync();
        Assert.False(blockedResult.GetProperty("canAccept").GetBoolean());
        Assert.Equal("Forms.Conversation.ReadingTooLarge", Assert.Single(blockedResult.GetProperty("issues").EnumerateArray()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task The_replay_of_a_confirmed_save_answers_without_the_channel_and_a_new_save_is_refused()
    {
        using var credentials = await OperatorAsync([BusinessFormsPermissions.Read, BusinessFormsPermissions.Manage]);
        await using var host = ConversationHost();
        using var client = InHost(host, credentials);
        var saved = await CreateAsync(client, Payload("Replay " + Guid.NewGuid().ToString("N")[..10]));
        var id = saved.GetProperty("definition").GetProperty("id").GetGuid();
        var edit = EditPayload(saved); edit["draft"]!["channelModes"] = new JsonArray("channelForm", "conversation");
        using var updated = await client.PutAsJsonAsync($"/api/forms/definitions/{id}/draft", edit, Ct);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);

        await using var without = WithoutConversationHost();
        using var plain = InHost(without, credentials);
        using var replay = await plain.PutAsJsonAsync($"/api/forms/definitions/{id}/draft", edit, Ct);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        var next = EditPayload((await updated.ReadJsonAsync())); 
        using var refused = await plain.PutAsJsonAsync($"/api/forms/definitions/{id}/draft", next, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.True((await refused.ReadJsonAsync()).GetProperty("errors").TryGetProperty("draft.channelModes", out _));
    }

    [Fact]
    public async Task A_draft_with_the_conversation_and_no_channel_to_carry_it_is_a_problem_and_is_not_accepted()
    {
        using var credentials = await OperatorAsync([BusinessFormsPermissions.Read, BusinessFormsPermissions.Manage, BusinessFormsPermissions.Publish]);
        await using var host = ConversationHost();
        using var client = InHost(host, credentials);
        var form = Payload("Gone " + Guid.NewGuid().ToString("N")[..10]); form["draft"]!["channelModes"] = new JsonArray("conversation");
        var saved = await CreateAsync(client, form);
        var id = saved.GetProperty("definition").GetProperty("id").GetGuid();
        var attempt = await PublicationAttemptAsync(client, id, saved);

        await using var without = WithoutConversationHost();
        using var plain = InHost(without, credentials);
        using var check = await plain.PostAsJsonAsync($"/api/forms/definitions/{id}/publication-checks", CheckPayload(saved), Ct);
        var checkedResult = await check.ReadJsonAsync();
        Assert.False(checkedResult.GetProperty("canAccept").GetBoolean());
        Assert.Equal("Forms.Conversation.Unavailable", Assert.Single(checkedResult.GetProperty("issues").EnumerateArray()).GetProperty("code").GetString());
        using var accepted = await plain.PostAsJsonAsync($"/api/forms/definitions/{id}/publications", attempt, Ct);
        Assert.Equal("Forms.Conversation.Unavailable", (await accepted.ReadJsonAsync()).GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("conversation")]
    [InlineData("channelForm,conversation")]
    public async Task Without_a_form_channel_a_form_asking_for_the_conversation_publishes_only_in_the_app(string modes)
    {
        using var credentials = await OperatorAsync([BusinessFormsPermissions.Read, BusinessFormsPermissions.Manage, BusinessFormsPermissions.Publish]);
        await using var host = ConversationHost().WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.RemoveAll<IStructuredFormChannel>()));
        using var client = InHost(host, credentials);
        var form = Payload("No form channel " + Guid.NewGuid().ToString("N")[..10]);
        form["draft"]!["channelModes"] = new JsonArray(modes.Split(',').Select(mode => (JsonNode)mode).ToArray());
        var saved = await CreateAsync(client, form);
        var id = saved.GetProperty("definition").GetProperty("id").GetGuid();
        var attempt = await PublicationAttemptAsync(client, id, saved);
        using var accepted = await client.PostAsJsonAsync($"/api/forms/definitions/{id}/publications", attempt, Ct);

        Assert.Equal("Published", (await accepted.ReadJsonAsync()).GetProperty("state").GetString());
        var version = await factory.ExecuteDbContextAsync(db => db.Set<BusinessFormVersion>().AsNoTracking().SingleAsync(value => value.DefinitionId == id, Ct));
        Assert.Equal((true, FormChannelModes.None), (version.AppOnly, version.ChannelModes));
    }

    // A version with a Flow replaced by one only conversing leaves the Flow to be deprecated; so does one only in the app.
    [Fact]
    public async Task Publishing_without_the_channel_form_tells_the_channel_to_retire_what_it_replaces()
    {
        using var credentials = await OperatorAsync([BusinessFormsPermissions.Read, BusinessFormsPermissions.Manage, BusinessFormsPermissions.Publish]);
        var signal = new CountingRetirementSignal();
        await using var host = ConversationHost().WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<IStructuredFormRetirementSignal>(signal)));
        using var client = InHost(host, credentials);
        var form = Payload("Retire " + Guid.NewGuid().ToString("N")[..10]); form["draft"]!["channelModes"] = new JsonArray("conversation");
        var saved = await CreateAsync(client, form);
        var id = saved.GetProperty("definition").GetProperty("id").GetGuid();
        var attempt = await PublicationAttemptAsync(client, id, saved);
        var before = signal.Count;
        using var accepted = await client.PostAsJsonAsync($"/api/forms/definitions/{id}/publications", attempt, Ct);

        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        Assert.True(signal.Count > before);
    }

    // SA4-A for the conversation: a suggestion to a form that moved to conversing only stays unavailable with its own state; its
    // options go to forms-http/conversation for the front.
    [Fact]
    public async Task A_suggestion_to_a_form_that_moved_to_conversing_stays_unavailable_with_its_state()
    {
        using var credentials = await OperatorAsync([BusinessFormsPermissions.Read, BusinessFormsPermissions.Manage, BusinessFormsPermissions.Publish]);
        await using var host = ConversationHost();
        using var client = InHost(host, credentials);
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("es");
        var name = "Moved to chat " + Guid.NewGuid().ToString("N")[..8];
        var target = await PublishSuggestionFormAsync(host, client, name + " destino");
        var source = await PublishSuggestionFormAsync(host, client, name + " origen");
        using var manager = await OperatorAsync([BusinessFormsPermissions.SuggestionsManage]);
        manager.DefaultRequestHeaders.AcceptLanguage.ParseAdd("es");
        var field = target.Saved.GetProperty("definition").GetProperty("draft").GetProperty("fields")[0].GetProperty("fieldId").GetGuid();
        await SaveDeactivationSuggestionsAsync(manager, source.Id, 0, DeactivationSuggestion(target.Id, field));
        var moved = EditPayload(target.Saved); moved["draft"]!["channelModes"] = new JsonArray("conversation");
        using var saved = await client.PutAsJsonAsync($"/api/forms/definitions/{target.Id}/draft", moved, Ct);
        var current = await saved.ReadJsonAsync();
        var attempt = await PublicationAttemptAsync(client, target.Id, current);
        using var accepted = await client.PostAsJsonAsync($"/api/forms/definitions/{target.Id}/publications", attempt, Ct);
        Assert.Equal("Published", (await accepted.ReadJsonAsync()).GetProperty("state").GetString());

        using var options = await manager.GetAsync($"/api/forms/definitions/{source.Id}/suggestions/options", Ct);
        var body = await CaptureContractAsync(options, HttpStatusCode.OK, "conversation", "suggestion-options-es");
        Assert.DoesNotContain(body.GetProperty("destinations").EnumerateArray(), row => row.GetProperty("definitionId").GetGuid() == target.Id);
        var unavailable = Assert.Single(body.GetProperty("unavailableDestinations").EnumerateArray());
        Assert.Equal("ConversationOnly", unavailable.GetProperty("state").GetString());
        using var detail = await client.GetAsync($"/api/forms/definitions/{target.Id}", Ct);
        Assert.False((await detail.ReadJsonAsync()).GetProperty("lifecycle").TryGetProperty("publishedOnlyInApp", out _));
    }

    // The readers that need something set on the published version: each leaves a version only conversing out and takes it with the
    // channel form, so it is the modes that decide. The other forms of the shared database are deactivated inside a transaction
    // that is rolled back.
    private async Task AssertOnlyOfferedWithAChannelFormAsync(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> host,
        Guid definitionId, Guid versionId)
    {
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var services = scope.ServiceProvider;
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(Ct);
            var now = factory.Clock.GetUtcNow().UtcDateTime;
            var actor = Guid.NewGuid();
            await db.Database.ExecuteSqlAsync($"""
                UPDATE "FormDefinitions" SET "DeactivatedAtUtc" = {now}, "DeactivatedBy" = {actor}
                WHERE "Id" <> {definitionId} AND "DeactivatedAtUtc" IS NULL
                """, Ct);
            var reading = """{"enabled":true,"recognition":"Un reporte.","lookups":[]}""";
            await db.Database.ExecuteSqlAsync($"""UPDATE "BusinessFormVersions" SET "DocumentReadingJson" = CAST({reading} AS jsonb) WHERE "Id" = {versionId}""", Ct);
            var proposal = FormDocumentProposal.Request(Guid.NewGuid(), actor, "es", "UTC", null, [Guid.NewGuid()], now).Value;
            db.Add(proposal);
            db.Entry(proposal).Property(x => x.DefinitionId).CurrentValue = definitionId;
            db.Entry(proposal).Property(x => x.PendingRereadIds).CurrentValue = [Guid.NewGuid()];
            db.Entry(proposal).Property(x => x.RereadAfterUtc).CurrentValue = now.AddHours(1);
            await db.SaveChangesAsync(Ct);
            var due = now.AddHours(2);

            foreach (var (modes, offered) in new[] { ((int)FormChannelModes.Conversation, false), ((int)FormChannelModes.ChannelForm, true) })
            {
                await db.Database.ExecuteSqlAsync($"""UPDATE "BusinessFormVersions" SET "ChannelModes" = {modes} WHERE "Id" = {versionId}""", Ct);
                var selection = services.GetRequiredService<IFormSelectionReader>();
                var documents = services.GetRequiredService<IFormReceivedDocumentReader>();
                Assert.Equal(offered, await selection.ExistsAsync(Ct));
                Assert.Equal(offered, await documents.ExistsReadingFormAsync(Ct));
                Assert.Equal(offered, (await documents.ListReadingFormNamesAsync(Ct)).Any(row => row.DefinitionId == definitionId));
                Assert.Equal(offered, (await services.GetRequiredService<IFormDocumentProposalReader>().ListRereadsDueAsync(due, 100, Ct)).Contains(proposal.Id));
                Assert.Equal(offered, await services.GetRequiredService<IFormDocumentProposalRepository>().ExistsRereadHeldAsync(actor, Guid.NewGuid(), now, Ct));
            }
            await transaction.RollbackAsync(Ct);
        });
    }

    private sealed class CountingRetirementSignal : IStructuredFormRetirementSignal
    {
        private int _count;
        public int Count => _count;
        public void NotifyUnused() => Interlocked.Increment(ref _count);
    }

    // WhatsApp carries the conversation (E6): without its channel, as in an installation without the module.
    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> WithoutConversationHost() =>
        PublicationHost().WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.RemoveAll<IStructuredConversationChannel>()));

    // The test form channel publishes, and a test channel carries the conversation.
    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> ConversationHost() =>
        PublicationHost().WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddScoped<IStructuredConversationChannel, TestConversationChannel>()));

    private async Task<(Guid Id, BusinessFormVersion Version)> PublishThroughChannelAsync(
        Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> host, HttpClient client, JsonObject form)
    {
        var saved = await CreateAsync(client, form);
        var id = saved.GetProperty("definition").GetProperty("id").GetGuid();
        using var check = await client.PostAsJsonAsync($"/api/forms/definitions/{id}/publication-checks", CheckPayload(saved), Ct);
        var checkedResult = await check.ReadJsonAsync();
        Assert.True(checkedResult.GetProperty("canAccept").GetBoolean());
        return (id, await AcceptAsync(host, client, id, saved, checkedResult));
    }

    // The channel of the tests publishes on a later step, as the worker would.
    private async Task<BusinessFormVersion> AcceptAsync(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> host, HttpClient client,
        Guid id, JsonElement saved, JsonElement checkedResult)
    {
        var attempt = CheckPayload(saved); attempt["requestId"] = Guid.NewGuid().ToString();
        attempt["checkToken"] = checkedResult.GetProperty("checkToken").GetString();
        using var accepted = await client.PostAsJsonAsync($"/api/forms/definitions/{id}/publications", attempt, Ct);
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        var versionId = await CompletePublicationAsync(host, (await accepted.ReadJsonAsync()).GetProperty("operationId").GetGuid(), id);
        return await factory.ExecuteDbContextAsync(db => db.Set<BusinessFormVersion>().AsNoTracking().SingleAsync(value => value.Id == versionId, Ct));
    }
}

file static class ConversationReaders
{
    public static async Task<(object? Selection, IReadOnlyList<ArquitecturaBase.Application.Models.StructuredData.StructuredFormSelectionRow> List,
        IReadOnlyList<object> SuggestionTargets, IReadOnlyList<ArquitecturaBase.Application.Modules.BusinessForms.Models.FormAssistantCandidateRow> Assistant,
        IReadOnlyList<ArquitecturaBase.Application.Modules.BusinessForms.Models.FormAssistantCandidateRow> ChannelForms, bool Exists,
        IReadOnlyList<ArquitecturaBase.Application.Modules.BusinessForms.Models.FormAppOnlyRow> AppOnly,
        IReadOnlyList<ArquitecturaBase.Application.Modules.BusinessForms.Models.FormDocumentFormRow> ReadingForms,
        object? AssistantCandidate)>
        ReadFormsAsync(this IServiceProvider services, Guid definitionId, Guid versionId, string name, CancellationToken cancellationToken)
    {
        var selection = services.GetRequiredService<IFormSelectionReader>();
        var sent = await selection.FindAsync(definitionId, versionId, cancellationToken);
        var list = await selection.ListAsync("es", new() { Search = name }, cancellationToken);
        var targets = await selection.ListSuggestionTargetsAsync([definitionId], cancellationToken);
        var assistant = await selection.ListAssistantAsync(cancellationToken);
        var channelForms = await selection.ListChannelFormsAsync("es", cancellationToken);
        var exists = await selection.ExistsAsync(cancellationToken);
        var appOnly = await services.GetRequiredService<IFormMissingRequestReader>().ListAppOnlyFormsAsync(cancellationToken);
        var reading = await services.GetRequiredService<IFormReceivedDocumentReader>().ListReadingFormsAsync(cancellationToken);
        var candidate = await selection.FindAssistantAsync(definitionId, versionId, cancellationToken);
        return (sent, list.Items, targets.Cast<object>().ToArray(), assistant, channelForms, exists, appOnly, reading, candidate);
    }
}
