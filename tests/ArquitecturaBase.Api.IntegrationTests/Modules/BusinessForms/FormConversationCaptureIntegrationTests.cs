using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.BusinessForms;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.BusinessForms.Services;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.BusinessForms;

// AB-338, regla 6: the capture conversing through the neutral port, with the versions seeded (nothing writes their modes yet).
public sealed partial class FormResponseEndpointsTests
{
    [Theory]
    [InlineData("conversation", null)]
    [InlineData("both", null)]
    [InlineData("sealedBeforeTheModes", "Forms.Record.ConversationUnavailable")]
    [InlineData("channelForm", "Forms.Record.ConversationUnavailable")]
    [InlineData("appOnly", "Forms.Record.ConversationUnavailable")]
    [InlineData("deactivated", "Forms.Record.ConversationUnavailable")]
    [InlineData("deleted", "Forms.Record.ConversationUnavailable")]
    [InlineData("replaced", "Forms.Record.ConversationUnavailable")]
    [InlineData("newVersion", null)]
    public async Task A_conversation_saves_only_a_version_still_offered_to_converse(string state, string? expected)
    {
        var actorId = await ConversationActorAsync();
        var field = Field("shortText", required: true);
        var modes = state switch
        {
            "sealedBeforeTheModes" or "appOnly" => (FormChannelModes?)null,
            "channelForm" => FormChannelModes.ChannelForm,
            "both" => FormChannelModes.ChannelForm | FormChannelModes.Conversation,
            _ => FormChannelModes.Conversation,
        };
        var form = await SeedConversationFormAsync(actorId, [field], modes, appOnly: state == "appOnly");
        var versionId = form.VersionId;
        if (state is "deactivated" or "deleted" or "replaced" or "newVersion")
        {
            var next = await ChangeConversationFormAsync(actorId, form.DefinitionId, field, state);
            if (state == "newVersion") versionId = next!.Value;
        }
        var request = Conversation(actorId, form.DefinitionId, versionId, new() { [field.Key] = "answer" });

        var response = await ConverseAsync(request);
        var replay = await ConverseAsync(request);

        Assert.Equal(expected, response.ErrorCode);
        Assert.Equal(expected is null ? "Completed" : "Rejected", response.State);
        Assert.Equal(response, replay);
        Assert.Equal(expected is null ? 1 : 0, await factory.ExecuteDbContextAsync(db =>
            db.Set<BusinessFormRecord>().IgnoreQueryFilters().CountAsync(row => row.DefinitionId == form.DefinitionId, Ct)));
    }

    // The replay is answered before the vigencia: what was saved stays saved, and says the same number.
    [Theory]
    [InlineData("deactivated")]
    [InlineData("replaced")]
    [InlineData("replacedByAppOnly")]
    public async Task A_retry_returns_the_saved_response_after_the_version_stops_being_offered(string change)
    {
        var actorId = await ConversationActorAsync();
        var field = Field("shortText", required: true);
        var form = await SeedConversationFormAsync(actorId, [field], FormChannelModes.Conversation);
        var request = Conversation(actorId, form.DefinitionId, form.VersionId, new() { [field.Key] = "answer" });
        var saved = await ConverseAsync(request);

        await ChangeConversationFormAsync(actorId, form.DefinitionId, field, change);
        var retry = await ConverseAsync(request);
        var next = await ConverseAsync(request with { SourceReceiptId = Guid.NewGuid() });

        Assert.Equal("Completed", saved.State);
        Assert.Equal(saved, retry);
        Assert.Equal(FormRecordErrors.ConversationUnavailable.Code, next.ErrorCode);
    }

    [Theory]
    [InlineData("replaced", true)]
    [InlineData("replacedByAppOnly", false)]
    [InlineData("deactivated", false)]
    public async Task A_load_moves_to_the_version_conversed_now(string change, bool moves)
    {
        var actorId = await ConversationActorAsync();
        var field = Field("shortText", required: true);
        var form = await SeedConversationFormAsync(actorId, [field], FormChannelModes.Conversation);
        var next = await ChangeConversationFormAsync(actorId, form.DefinitionId, field, change);
        using var scope = factory.Services.CreateScope();

        var move = await scope.ServiceProvider.GetRequiredService<IStructuredRecordSink>().FindConversationMoveAsync(
            form.DefinitionId, form.VersionId, new Dictionary<string, string> { [field.Key] = "answer" }, [], Ct);

        if (!moves) Assert.Null(move);
        else
        {
            Assert.Equal(next, move!.VersionId);
            Assert.Equal("answer", move.Answers[field.Key]);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    public async Task The_database_keeps_only_known_channel_modes(int modes)
    {
        var actorId = await ConversationActorAsync();
        var form = await SeedConversationFormAsync(actorId, [Field("shortText", required: false)], FormChannelModes.Conversation);

        var failed = await Assert.ThrowsAsync<PostgresException>(() => factory.ExecuteDbContextAsync(async db =>
        {
            await db.Database.ExecuteSqlAsync($"UPDATE \"BusinessFormVersions\" SET \"ChannelModes\" = {modes} WHERE \"Id\" = {form.VersionId}", Ct);
        }));

        Assert.Equal("CK_BusinessFormVersions_ChannelModes", failed.ConstraintName);
    }

    [Fact]
    public async Task A_conversation_saves_one_response_with_its_number_its_rules_and_its_actions()
    {
        var actorId = await ConversationActorAsync();
        var field = Field("shortText", required: true);
        using var manager = await OperatorAsync([BusinessFormsPermissions.ApprovalsDecide]);
        var managerId = Guid.Parse(manager.DefaultRequestHeaders.GetValues(TestAuthHandler.UserIdHeader).Single());
        var roleId = await factory.ExecuteDbContextAsync(db => db.UserRoles.Where(link => link.UserId == managerId)
            .Select(link => link.RoleId).SingleAsync(Ct));
        var rule = new FormRule(Guid.NewGuid(), "Received", [],
        [
            new FormRuleAction(Guid.NewGuid(), "NotifyAuthor", null, new Dictionary<string, string> { ["es"] = "Recibimos {número}" }, false),
            new FormRuleAction(Guid.NewGuid(), "RequestApproval", roleId, null, false),
        ]);
        var form = await SeedConversationFormAsync(actorId, [field], FormChannelModes.Conversation, rules: [rule]);
        var request = Conversation(actorId, form.DefinitionId, form.VersionId, new() { [field.Key] = "answer" });

        var response = await ConverseAsync(request);
        var replay = await ConverseAsync(request);

        Assert.Equal("Completed", response.State);
        Assert.Equal(1, response.Number);
        Assert.Equal(response, replay);
        var record = await factory.ExecuteDbContextAsync(db => db.Set<BusinessFormRecord>().SingleAsync(row => row.DefinitionId == form.DefinitionId, Ct));
        Assert.Equal((response.RecordId, request.SourceReceiptId, false, "es"),
            (record.Id, record.SourceReceiptId, record.EnteredInApp, record.PresentationCulture));
        Assert.NotNull(record.RuleSetId);
        Assert.Equal(["NotifyAuthor", "RequestApproval"], await factory.ExecuteDbContextAsync(db => db.Set<BusinessFormActionRun>()
            .Where(run => run.RecordId == record.Id).OrderBy(run => run.Kind).Select(run => run.Kind).ToListAsync(Ct)));
        Assert.Equal(1, await factory.ExecuteDbContextAsync(db => db.Set<BusinessFormCaptureReceipt>()
            .CountAsync(row => row.SourceReceiptId == request.SourceReceiptId, Ct)));
    }

    [Fact]
    public async Task A_retry_returns_the_same_number_after_the_catalog_changed_and_a_new_receipt_names_the_question()
    {
        var actorId = await ConversationActorAsync();
        var catalog = BusinessFormCatalog.CreateManual("es", new Dictionary<string, string> { ["es"] = "Opciones", ["en"] = "Options" },
            new Dictionary<string, string> { ["es"] = "Lista", ["en"] = "List" });
        var item = BusinessFormCatalogItem.Create(catalog.Id, "ONE", "Una", "One", null, null, 0);
        await factory.ExecuteDbContextAsync(async db =>
        {
            db.Set<BusinessFormCatalog>().Add(catalog);
            db.Set<BusinessFormCatalogItem>().Add(item);
            await db.SaveChangesAsync(Ct);
        });
        var field = Field("choice", true) with { Source = new(catalog.Id) };
        var form = await SeedConversationFormAsync(actorId, [field], FormChannelModes.Conversation);
        // What the channel sends as offer is ignored: another revision and a text the catalog never had.
        var forged = new StructuredFormCatalogOffer(field.FieldId, field.Key, "Forged", catalog.Id, 99, "Manual", "Forged",
            [new(item.Id, "Forged option", null)], null, "Text");
        var request = Conversation(actorId, form.DefinitionId, form.VersionId, new() { [field.Key] = item.Id.ToString("D") }) with
        { PresentationCulture = "en", Catalogs = [forged] };

        var saved = await ConverseAsync(request);
        await factory.ExecuteDbContextAsync(async db =>
        {
            await db.Database.ExecuteSqlAsync($"UPDATE \"BusinessFormCatalogItems\" SET \"IsActive\" = false WHERE \"Id\" = {item.Id}", Ct);
        });
        var retry = await ConverseAsync(request);
        var next = request with { SourceReceiptId = Guid.NewGuid() };
        var rejected = await ConverseAsync(next);
        var rejectedAgain = await ConverseAsync(next);

        Assert.Equal("Completed", saved.State);
        Assert.Equal(saved, retry);
        var reference = await factory.ExecuteDbContextAsync(db => db.Set<BusinessFormRecordReference>()
            .SingleAsync(value => value.RecordId == saved.RecordId, Ct));
        Assert.Equal((catalog.Id, item.Id, "One", 1L), (reference.CatalogId, reference.ItemId, reference.Text, reference.CatalogRevision));
        Assert.Equal((FormRecordErrors.CatalogItemInactive.Code, (Guid?)field.FieldId), (rejected.ErrorCode, rejected.RejectedFieldId));
        Assert.Equal(rejected, rejectedAgain);
        Assert.Equal(1, await factory.ExecuteDbContextAsync(db => db.Set<BusinessFormRecord>().CountAsync(row => row.DefinitionId == form.DefinitionId, Ct)));
    }

    [Fact]
    public async Task A_permission_revoked_before_confirming_saves_nothing()
    {
        var actorId = await ConversationActorAsync();
        var field = Field("shortText", required: true);
        var form = await SeedConversationFormAsync(actorId, [field], FormChannelModes.Conversation);
        await factory.InTransactionAsync(async services =>
        {
            await services.GetRequiredService<IUserRepository>().SetRolesAsync(actorId, [], Ct);
            return true;
        });

        var response = await ConverseAsync(Conversation(actorId, form.DefinitionId, form.VersionId, new() { [field.Key] = "answer" }));

        Assert.Equal(FormRecordErrors.AuthorizationChanged.Code, response.ErrorCode);
        Assert.False(await factory.ExecuteDbContextAsync(db => db.Set<BusinessFormRecord>().AnyAsync(row => row.DefinitionId == form.DefinitionId, Ct)));
    }

    private async Task<Guid> ConversationActorAsync()
    {
        using var actor = await OperatorAsync([BusinessFormsPermissions.RecordsCreate]);
        return Guid.Parse(actor.DefaultRequestHeaders.GetValues(TestAuthHandler.UserIdHeader).Single());
    }

    private StructuredRecordCaptureRequest Conversation(Guid actorId, Guid definitionId, Guid versionId, Dictionary<string, string> answers) =>
        new(Guid.NewGuid(), definitionId, versionId, actorId, factory.Clock.GetUtcNow().UtcDateTime, answers) { PresentationCulture = "es" };

    private async Task<StructuredRecordCaptureResponse> ConverseAsync(StructuredRecordCaptureRequest request)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IStructuredRecordSink>().CaptureConversationAsync(request, Ct);
    }

    private async Task<(Guid DefinitionId, Guid VersionId)> SeedConversationFormAsync(Guid actor, CanonicalFormField[] fields,
        FormChannelModes? modes, bool appOnly = false, FormRule[]? rules = null)
    {
        var definition = BusinessFormDefinition.Create();
        Assert.True(definition.SetDraft(1, "Conversado", "{\"es\":\"Conversado\",\"en\":\"Conversed\"}", "C" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(), "es",
            "{\"es\":\"Enviar\",\"en\":\"Submit\"}", JsonSerializer.Serialize(new FormQuestionSchema(1, fields), SerializerOptions), fields.Length, true).IsSuccess);
        var version = ConversationVersion(definition.Id, 1, fields, modes, appOnly);
        var operation = FormPublishedVersionFixture.Create(factory, definition, version, actor, ["es", "en"]);
        await factory.ExecuteDbContextAsync(async db =>
        {
            db.Set<BusinessFormDefinition>().Add(definition);
            foreach (var field in fields) db.Set<BusinessFormField>().Add(BusinessFormField.Register(field.FieldId, definition.Id, field.Key, field.Type));
            await db.SaveChangesAsync(Ct);
            db.Set<BusinessFormVersion>().Add(version);
            db.Set<BusinessFormPublicationOperation>().Add(operation);
            await db.SaveChangesAsync(Ct);
            Assert.True(definition.ActivateVersion(null, version.Id).IsSuccess);
            if (rules is not null)
            {
                var ruleSet = BusinessFormRuleSet.Create(definition.Id, 1, "es", FormDraftPolicy.Serialize(rules), hasApproval: true, version.SchemaJson);
                db.Set<BusinessFormRuleSet>().Add(ruleSet);
                await db.SaveChangesAsync(Ct);
                definition.SetActiveRuleSetId(ruleSet.Id);
            }
            await db.SaveChangesAsync(Ct);
        });
        return (definition.Id, version.Id);
    }

    private static BusinessFormVersion ConversationVersion(Guid definitionId, long number, CanonicalFormField[] fields, FormChannelModes? modes, bool appOnly)
    {
        var version = BusinessFormVersion.Create(definitionId, number, new string('a', 64));
        version.SealSchema(JsonSerializer.Serialize(new FormVersionSchema(1, fields), SerializerOptions));
        version.SealPresentation("{\"es\":\"Conversado\",\"en\":\"Conversed\"}", "{\"es\":\"Enviar\",\"en\":\"Submit\"}", "es", fields.Length);
        if (appOnly) version.MarkAppOnly();
        if (modes is { } sealedModes) version.SealChannelModes(sealedModes);
        return version;
    }

    // Deactivates or deletes the form, or publishes another version that is loaded conversing; returns that version.
    private async Task<Guid?> ChangeConversationFormAsync(Guid actor, Guid definitionId, CanonicalFormField field, string change) =>
        await factory.ExecuteDbContextAsync(async db =>
        {
            var definition = await db.Set<BusinessFormDefinition>().SingleAsync(row => row.Id == definitionId, Ct);
            if (change == "deactivated") Assert.True(definition.Deactivate(definition.Revision, actor, factory.Clock.GetUtcNow().UtcDateTime).IsSuccess);
            else if (change == "deleted") db.Remove(definition);
            else
            {
                var appOnly = change == "replacedByAppOnly";
                var next = ConversationVersion(definitionId, 2, [field], appOnly ? null : FormChannelModes.Conversation, appOnly);
                db.Set<BusinessFormVersion>().Add(next);
                db.Set<BusinessFormPublicationOperation>().Add(FormPublishedVersionFixture.Create(factory, definition, next, actor, ["es", "en"]));
                await db.SaveChangesAsync(Ct);
                Assert.True(definition.ActivateVersion(definition.ActiveVersionId, next.Id).IsSuccess);
                await db.SaveChangesAsync(Ct);
                return next.Id;
            }
            await db.SaveChangesAsync(Ct);
            return (Guid?)null;
        });
}
