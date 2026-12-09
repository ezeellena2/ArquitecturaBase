using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.BusinessForms;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.BusinessForms;

// Los candidatos del asistente con un formulario que filtra por un dato de la persona, leídos de PostgreSQL.
[Collection(ApiTestGroup.Name)]
public sealed class FormAssistantRecipientDataIntegrationTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Thirty_candidates_sharing_three_catalogs_use_at_most_twelve_SQL_commands()
    {
        await using var scenario = await FormRecipientScenario.CreateAsync(factory, Ct);
        await scenario.SaveDraftAsync(payload => payload["offerWhen"] = "Cuando se pide", Ct);
        var sampleVersion = await scenario.PublishForPreparationAsync(factory, Ct);
        var extraId = await scenario.ScopeAsync(async services =>
        {
            var db = services.GetRequiredService<ApplicationDbContext>();
            var sample = await db.Set<BusinessFormVersion>().SingleAsync(version => version.Id == sampleVersion, Ct);
            var json = JsonSerializerOptions.Web;
            var sampleField = Assert.Single(JsonSerializer.Deserialize<FormVersionSchema>(sample.SchemaJson, json)!.Questions);
            var name = new Dictionary<string, string> { ["es"] = "Tema", ["en"] = "Topic" };
            var nameJson = JsonSerializer.Serialize(name);
            const string submit = """{"es":"Enviar","en":"Submit"}""";
            var extra = BusinessFormCatalog.CreateManual("es", name, name);
            var extraItem = BusinessFormCatalogItem.Create(extra.Id, "SAMPLE", "Otro", "Other", null, null, 0);
            db.AddRange(extra, extraItem);
            var catalogSources = new[] { sampleField.Source!, new FormQuestionSource(scenario.ZoneCatalogId), new FormQuestionSource(extra.Id) };
            var published = new List<(BusinessFormDefinition Definition, BusinessFormVersion Version)>();
            for (var index = 1; index < 30; index++)
            {
                var fieldId = Guid.NewGuid();
                var field = sampleField with { FieldId = fieldId, Key = "field_" + fieldId.ToString("N"),
                    Label = name, Source = catalogSources[index % catalogSources.Length] };
                var definition = BusinessFormDefinition.Create();
                var prefix = "B" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
                Assert.True(definition.SetDraft(1, "Tema", nameJson, prefix, "es", submit,
                    JsonSerializer.Serialize(new FormQuestionSchema(1, [field]), json), 1, true, offerWhen: "Cuando se pide").IsSuccess);
                db.Add(definition);
                db.Add(BusinessFormField.Register(field.FieldId, definition.Id, field.Key, field.Type));
                var version = BusinessFormVersion.Create(definition.Id, 1, new string('a', 64));
                version.SealSchema(JsonSerializer.Serialize(new FormVersionSchema(1, [field]), json));
                version.SealPresentation(nameJson, submit, "es", 1);
                published.Add((definition, version));
            }
            await db.SaveChangesAsync(Ct);
            foreach (var (definition, version) in published)
            {
                db.Add(version);
                db.Add(FormPublishedVersionFixture.Create(factory, definition, version, scenario.ManagerId, ["es", "en"]));
            }
            await db.SaveChangesAsync(Ct);
            foreach (var (definition, version) in published)
                Assert.True(definition.ActivateVersion(null, version.Id).IsSuccess);
            await db.SaveChangesAsync(Ct);
            return extra.Id;
        });

        using var sql = factory.CaptureSqlCommands();
        var read = await ReadAsync(scenario, scenario.FirstId);

        sql.AssertMaxCommands(12);
        Assert.Equal(30, read.Forms.Count);
        Assert.True(read.IsComplete);
        var byCatalog = read.Forms.Select(form => Assert.Single(form.Questions)).ToLookup(question => question.CatalogId);
        Assert.Equal(10, byCatalog[scenario.CatalogId].Count());
        Assert.Equal(10, byCatalog[scenario.ZoneCatalogId].Count());
        Assert.Equal(10, byCatalog[extraId].Count());
        Assert.All(byCatalog[scenario.CatalogId], question => Assert.Equal(scenario.FirstItemId, Assert.Single(question.Choices).Id));
    }

    [Fact]
    public async Task Assistant_candidates_respect_the_recipient_filter_and_omit_the_form_for_a_person_without_the_data()
    {
        await using var scenario = await FormRecipientScenario.CreateAsync(factory, Ct);
        await scenario.SaveDraftAsync(payload => payload["offerWhen"] = "Cuando pide un repuesto", Ct);
        var versionId = await scenario.PublishForPreparationAsync(factory, Ct);

        // Juan es de la zona Centro: el formulario está y la pregunta ofrece sólo el proveedor de su zona y del tipo fijo.
        var first = await ReadAsync(scenario, scenario.FirstId);
        var form = Assert.Single(first.Forms, value => value.DefinitionId == scenario.DefinitionId);
        Assert.Equal(versionId, form.VersionId);
        var question = Assert.Single(form.Questions);
        Assert.Equal((scenario.QuestionId, (Guid?)scenario.CatalogId), (question.FieldId, question.CatalogId));
        Assert.Equal(scenario.FirstItemId, Assert.Single(question.Choices).Id);

        // Pablo no tiene la zona: la lectura sale bien y el formulario no está.
        var missing = await ReadAsync(scenario, scenario.MissingId);
        Assert.DoesNotContain(missing.Forms, value => value.DefinitionId == scenario.DefinitionId);

        Assert.Equal(0, await scenario.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>()
            .Set<BusinessFormRecord>().CountAsync(record => record.DefinitionId == scenario.DefinitionId, Ct)));
    }

    private static Task<FormAssistantCandidatesPayload> ReadAsync(FormRecipientScenario scenario, Guid subject) => scenario.ScopeAsync(async services =>
    {
        var source = Assert.Single(services.GetServices<IAssistantCapabilitySource>(),
            item => item.Definitions.Any(definition => definition.Id == "forms.assistant-candidates"));
        var context = new AssistantChannelContext("whatsapp-assistant", scenario.ManagerId, subject, "es", "America/Argentina/Buenos_Aires", new([], []),
            [new("forms.assistant-candidates", 1), new("forms.propose-registration", 1)], [new("assistant_proposal", 1)]);
        var read = await source.ExecuteAsync(new(Guid.CreateVersion7(), context, new("forms.assistant-candidates", 1), "{}", []), Ct);
        Assert.True(read.IsSuccess);
        return Assert.IsType<FormAssistantCandidatesPayload>(read.Value.Payload);
    });
}
