using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.BusinessForms;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.BusinessForms;

// Cambiar un dato de las personas que filtra un formulario, con los usos que PostgreSQL lee del borrador y de la versión activa.
[Collection(ApiTestGroup.Name)]
public sealed class FormPersonAttributeInUseIntegrationTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_attribute_filtered_by_a_form_draft_keeps_its_type_source_and_activity()
    {
        await using var scenario = await FormRecipientScenario.CreateAsync(factory, Ct);
        using var client = scenario.Client();
        var path = $"/api/forms/person-attributes/{scenario.AttributeId}";

        Assert.Equal(new[] { (scenario.DefinitionId, "Pedir repuesto") }, await UsedByAsync(client, scenario));
        // Pasar a texto, aunque se confirme borrar los valores, o desactivarlo: el borrador lo usa.
        await AssertInUseAsync(await client.PutAsJsonAsync(path, Edit(scenario, type: "Text"), Ct));
        await AssertInUseAsync(await client.PutAsJsonAsync(path, Edit(scenario, isActive: false), Ct));
        await AssertStoredAsync(scenario, 1, "Zona");

        using var renamed = await client.PutAsJsonAsync(path, Edit(scenario, name: "Zona de atención"), Ct);
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        var attribute = await renamed.ReadJsonAsync();
        Assert.Equal(2, attribute.GetProperty("revision").GetInt64());
        Assert.Equal(new[] { (scenario.DefinitionId, "Pedir repuesto") }, Uses(attribute));
        await AssertStoredAsync(scenario, 2, "Zona de atención");
    }

    [Fact]
    public async Task An_attribute_filtered_only_by_the_active_version_is_still_in_use()
    {
        await using var scenario = await FormRecipientScenario.CreateAsync(factory, Ct);
        await scenario.PublishForPreparationAsync(factory, Ct);
        // El borrador deja de filtrar por la zona de la persona; la versión activa la sigue usando.
        await scenario.SaveDraftAsync(payload => FormRecipientScenario.DropMatch(payload, scenario.ZoneFieldId), Ct);
        using var client = scenario.Client();
        var path = $"/api/forms/person-attributes/{scenario.AttributeId}";

        Assert.Equal(new[] { (scenario.DefinitionId, "Pedir repuesto") }, await UsedByAsync(client, scenario));
        await AssertInUseAsync(await client.PutAsJsonAsync(path, Edit(scenario, sourceCatalogId: scenario.CatalogId), Ct));
        await AssertInUseAsync(await client.PutAsJsonAsync(path, Edit(scenario, type: "Text"), Ct));
        await AssertStoredAsync(scenario, 1, "Zona");
    }

    [Fact]
    public async Task Disabling_a_person_attribute_waits_for_a_draft_using_it_to_commit()
    {
        await using var scenario = await FormRecipientScenario.CreateAsync(factory, Ct);
        using var client = scenario.Client();
        var connectionString = await scenario.ScopeAsync(services => Task.FromResult(
            services.GetRequiredService<ApplicationDbContext>().Database.GetConnectionString()));
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using (var attributes = await connection.BeginTransactionAsync(Ct))
        {
            await using var attributeLock = new NpgsqlCommand("""
                SELECT pg_advisory_xact_lock(hashtextextended('forms:person-attributes', 0))
                """, connection, attributes);
            await attributeLock.ExecuteNonQueryAsync(Ct);
            await scenario.SaveDraftAsync(payload => FormRecipientScenario.DropMatch(payload, scenario.ZoneFieldId), Ct)
                .WaitAsync(TimeSpan.FromSeconds(15), Ct);
            await attributes.RollbackAsync(Ct);
        }
        Assert.Empty(await UsedByAsync(client, scenario));

        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using var rowLock = new NpgsqlCommand("""
            SELECT 1 FROM "FormDefinitions" WHERE "Id" = @definitionId FOR UPDATE
            """, connection, transaction);
        rowLock.Parameters.AddWithValue("definitionId", scenario.DefinitionId);
        Assert.Equal(1, await rowLock.ExecuteScalarAsync(Ct));

        var editing = scenario.SaveDraftAsync(payload => payload["draft"]!["fields"]![0]!["source"] = scenario.Source(), Ct);
        Task<HttpResponseMessage>? changingAttribute = null;
        try
        {
            var editingPid = await PostgresLockWait.FindBlockedBackendAsync(transaction, connection.ProcessID, editing, Ct);
            Assert.NotNull(editingPid);
            changingAttribute = client.PutAsJsonAsync($"/api/forms/person-attributes/{scenario.AttributeId}", Edit(scenario, isActive: false), Ct);
            await PostgresLockWait.FindBlockedBackendAsync(transaction, editingPid.Value, changingAttribute, Ct);
        }
        finally
        {
            await transaction.RollbackAsync(Ct);
        }

        await editing.WaitAsync(TimeSpan.FromSeconds(15), Ct);
        await AssertInUseAsync(await changingAttribute!.WaitAsync(TimeSpan.FromSeconds(15), Ct));
        await AssertStoredAsync(scenario, 1, "Zona");
    }

    // AB-360: guardar los datos de una persona, o el borrador de un formulario que filtra por ellos, sólo lee los atributos, así que
    // comparte su lock: otro que lee no lo demora, y quien cambia un atributo sí.
    [Fact]
    public async Task Saving_a_persons_data_or_a_draft_filtered_by_it_waits_for_an_attribute_change_but_not_for_another_reader()
    {
        await using var scenario = await FormRecipientScenario.CreateAsync(factory, Ct);
        // El borrador deja de filtrar por la zona, para volver a filtrar mientras otro comparte el lock.
        await scenario.SaveDraftAsync(payload => FormRecipientScenario.DropMatch(payload, scenario.ZoneFieldId), Ct);
        using var client = scenario.Client();
        var connectionString = await scenario.ScopeAsync(services => Task.FromResult(
            services.GetRequiredService<ApplicationDbContext>().Database.GetConnectionString()));
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        var path = $"/api/forms/person-data/{scenario.MissingId}";
        object Values(Guid option, long? revision) => new
        {
            expectedRevision = revision,
            values = new Dictionary<string, string> { [scenario.AttributeId.ToString("D")] = option.ToString("D") },
        };

        await using (var reading = await connection.BeginTransactionAsync(Ct))
        {
            await using (var sharedLock = new NpgsqlCommand(SharedAttributesLock, connection, reading))
            {
                await sharedLock.ExecuteNonQueryAsync(Ct);
            }

            using var saved = await client.PutAsJsonAsync(path, Values(scenario.CentralId, null), Ct).WaitAsync(TimeSpan.FromSeconds(15), Ct);
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            await scenario.SaveDraftAsync(payload => payload["draft"]!["fields"]![0]!["source"] = scenario.Source(), Ct)
                .WaitAsync(TimeSpan.FromSeconds(15), Ct);
            await reading.RollbackAsync(Ct);
        }

        await using var changing = await connection.BeginTransactionAsync(Ct);
        await using (var attributeLock = new NpgsqlCommand(AttributesLock, connection, changing))
        {
            await attributeLock.ExecuteNonQueryAsync(Ct);
        }

        var saving = client.PutAsJsonAsync(path, Values(scenario.SouthId, 1), Ct);
        try
        {
            Assert.NotNull(await PostgresLockWait.FindBlockedBackendAsync(changing, connection.ProcessID, saving, Ct));
        }
        finally
        {
            await changing.RollbackAsync(Ct);
        }

        using var waited = await saving.WaitAsync(TimeSpan.FromSeconds(15), Ct);
        Assert.Equal(HttpStatusCode.OK, waited.StatusCode);
        Assert.Equal(new[] { (scenario.DefinitionId, "Pedir repuesto") }, await UsedByAsync(client, scenario));
    }

    private const string SharedAttributesLock = "SELECT pg_advisory_xact_lock_shared(hashtextextended('forms:person-attributes', 0))";
    private const string AttributesLock = "SELECT pg_advisory_xact_lock(hashtextextended('forms:person-attributes', 0))";

    // Lo guardado del dato Zona (fuente Zonas, salvo otra o texto), con lo que cambie cada caso; confirma borrar los valores para que sólo el uso lo frene.
    private static object Edit(FormRecipientScenario scenario, string type = "Catalog", Guid? sourceCatalogId = null, bool isActive = true, string name = "Zona") => new
    {
        expectedRevision = 1, name = new { es = name, en = "Zone" }, type,
        sourceCatalogId = type == "Text" ? null : sourceCatalogId ?? (Guid?)scenario.ZoneCatalogId, position = 0, isActive, confirmValueRemoval = true,
    };

    private static async Task AssertInUseAsync(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal(FormPersonDataErrors.AttributeInUse.Code, (await response.ReadJsonAsync()).GetProperty("code").GetString());
        }
    }

    private static async Task<(Guid, string)[]> UsedByAsync(HttpClient client, FormRecipientScenario scenario)
    {
        using var response = await client.GetAsync("/api/forms/person-attributes", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return Uses((await response.ReadJsonAsync()).GetProperty("items").EnumerateArray().Single(item => item.GetProperty("id").GetGuid() == scenario.AttributeId));
    }

    private static (Guid, string)[] Uses(JsonElement attribute) => attribute.GetProperty("usedBy").EnumerateArray()
        .Select(use => (use.GetProperty("definitionId").GetGuid(), use.GetProperty("name").GetString()!)).ToArray();

    // Tipo, fuente y actividad no cambian, y Juan y María conservan su zona sin otra revisión.
    private static async Task AssertStoredAsync(FormRecipientScenario scenario, long revision, string name) => await scenario.ScopeAsync(async services =>
    {
        var db = services.GetRequiredService<ApplicationDbContext>();
        var attribute = await db.Set<BusinessFormPersonAttribute>().AsNoTracking().SingleAsync(value => value.Id == scenario.AttributeId, Ct);
        Assert.Equal((revision, BusinessFormPersonAttributeType.Catalog, (Guid?)scenario.ZoneCatalogId, true), (attribute.Revision, attribute.Type, attribute.SourceCatalogId, attribute.IsActive));
        Assert.Equal(name, JsonSerializer.Deserialize<Dictionary<string, string>>(attribute.NameJson)!["es"]);
        var people = await db.Set<BusinessFormPersonData>().AsNoTracking().Where(value => value.UserId == scenario.FirstId || value.UserId == scenario.SecondId)
            .ToDictionaryAsync(value => value.UserId, Ct);
        foreach (var (person, option) in new[] { (scenario.FirstId, scenario.CentralId), (scenario.SecondId, scenario.SouthId) })
        {
            Assert.Equal(1, people[person].Revision);
            Assert.Equal(option.ToString("D"), JsonSerializer.Deserialize<Dictionary<string, string>>(people[person].ValuesJson)![scenario.AttributeId.ToString("D")]);
        }
        return true;
    });
}
