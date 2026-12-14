using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.BusinessForms;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.BusinessForms;

// CC1-A and regla 8 (AB-338, E3): a form says how a channel completes it, publishes with its modes and each reader of versions
// follows them. Its intact bodies go to forms-http/conversation for the front; the check is not exported because it carries a ticket.
public sealed partial class FormPublicationEndpointsTests
{
    [Fact]
    public async Task Without_a_channel_that_carries_the_conversation_the_mode_is_refused_and_not_offered()
    {
        using var client = await OperatorAsync([BusinessFormsPermissions.Read, BusinessFormsPermissions.Manage, BusinessFormsPermissions.Publish]);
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
        var read = await host.Services.CreateAsyncScope().ServiceProvider.ReadFormsAsync(id, version.Id, Ct);
        Assert.Null(read.Selection);
        Assert.DoesNotContain(read.List, row => row.DefinitionId == id);
        Assert.Empty(read.SuggestionTargets);
        Assert.Contains(read.Assistant, row => row.DefinitionId == id && row.Modes == FormChannelModes.Conversation);
        Assert.Contains(read.ChannelForms, row => row.DefinitionId == id);
        Assert.True(read.Exists);
        Assert.DoesNotContain(read.AppOnly, row => row.DefinitionId == id);
        Assert.DoesNotContain(read.ReadingForms, row => row.DefinitionId == id);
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
        var read = await host.Services.CreateAsyncScope().ServiceProvider.ReadFormsAsync(id, version.Id, Ct);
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
        IReadOnlyList<ArquitecturaBase.Application.Modules.BusinessForms.Models.FormDocumentFormRow> ReadingForms)>
        ReadFormsAsync(this IServiceProvider services, Guid definitionId, Guid versionId, CancellationToken cancellationToken)
    {
        var selection = services.GetRequiredService<IFormSelectionReader>();
        var sent = await selection.FindAsync(definitionId, versionId, cancellationToken);
        var list = await selection.ListAsync("es", new() { PageSize = 100 }, cancellationToken);
        var targets = await selection.ListSuggestionTargetsAsync([definitionId], cancellationToken);
        var assistant = await selection.ListAssistantAsync(cancellationToken);
        var channelForms = await selection.ListChannelFormsAsync("es", cancellationToken);
        var exists = await selection.ExistsAsync(cancellationToken);
        var appOnly = await services.GetRequiredService<IFormMissingRequestReader>().ListAppOnlyFormsAsync(cancellationToken);
        var reading = await services.GetRequiredService<IFormReceivedDocumentReader>().ListReadingFormsAsync(cancellationToken);
        return (sent, list.Items, targets.Cast<object>().ToArray(), assistant, channelForms, exists, appOnly, reading);
    }
}
