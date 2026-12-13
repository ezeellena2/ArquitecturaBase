using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.BusinessForms;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Domain.Authorization;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Readers;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.BusinessForms;

[Collection(ApiTestGroup.Name)]
public sealed class FormCatalogDeletionIntegrationTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_form_detail_only_shows_catalog_names_with_catalog_read_permission()
    {
        await using var scenario = await FormRecipientScenario.CreateAsync(factory, Ct);
        using var manager = await OperatorWithRecordsReadAsync(scenario);
        var (catalogId, _, _) = await CreateTargetCatalogAsync(manager, "Origen visible");
        var created = await CreateFormAsync(manager, SimpleDraft("Formulario con origen", "FCN", catalogId));
        var formId = created.GetProperty("definition").GetProperty("id").GetGuid();
        var path = $"/api/forms/definitions/{formId}";
        using var allowed = await manager.GetAsync(path, Ct);
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        var names = (await allowed.ReadJsonAsync()).GetProperty("catalogNames");
        Assert.Equal("Origen visible", names.GetProperty(catalogId.ToString("D")).GetProperty("es").GetString());

        var readerId = await scenario.AddPersonAsync("Lector de formularios", [BusinessFormsPermissions.Read], Ct);
        using var reader = scenario.Client(actor: readerId);
        using var restricted = await reader.GetAsync(path, Ct);
        Assert.Equal(HttpStatusCode.OK, restricted.StatusCode);
        Assert.False((await restricted.ReadJsonAsync()).TryGetProperty("catalogNames", out _));
    }

    [Fact]
    public async Task Catalog_reads_do_not_scan_response_sources_or_historical_json()
    {
        await using var scenario = await FormRecipientScenario.CreateAsync(factory, Ct);
        using var client = await OperatorWithRecordsReadAsync(scenario);
        var (catalogId, itemId, _) = await CreateTargetCatalogAsync(client, "Presupuesto", filterField: true);
        await CreateFormAsync(client, SimpleDraft("Form presupuesto", "PRCT", catalogId));
        await SeedTrafficAsync(scenario, catalogId, itemId);

        foreach (var path in new[] { "/api/forms/catalogs?page=1&pageSize=20", $"/api/forms/catalogs/{catalogId}" })
        {
            using var sql = factory.CaptureSqlCommands();
            using var response = await client.GetAsync(path, Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            if (path.EndsWith(catalogId.ToString("D"), StringComparison.Ordinal))
            {
                var catalog = await response.ReadJsonAsync();
                Assert.Equal(201, catalog.GetProperty("usageCount").GetInt32());
                var records = catalog.GetProperty("deletion").GetProperty("uses").EnumerateArray()
                    .Single(row => row.GetProperty("kind").GetString() == "records");
                Assert.Equal(2000, records.GetProperty("count").GetInt32());
            }
            sql.AssertDoesNotTouchTable("BusinessFormRecords");
            sql.AssertDoesNotTouchTable("BusinessFormRecordValues");
            Assert.DoesNotContain(sql.Commands, command => command.CommandText.Contains("jsonb_path_query", StringComparison.OrdinalIgnoreCase));
            var catalogCommands = sql.Commands.Where(command =>
                command.CommandText.Contains("BusinessFormCatalog", StringComparison.Ordinal)).ToArray();
            Assert.InRange(catalogCommands.Length, 1, 4);
        }
    }

    private static Task<bool> SeedTrafficAsync(FormRecipientScenario scenario, Guid catalogId, Guid itemId) =>
        scenario.ScopeAsync(async services =>
        {
            var db = services.GetRequiredService<ApplicationDbContext>();
            var now = services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
            var prefix = "P" + Guid.CreateVersion7().ToString("N")[^5..].ToUpperInvariant();
            const string names = """{"es":"Formulario de prueba","en":"Test form"}""";
            const string submit = """{"es":"Enviar","en":"Submit"}""";
            for (var form = 0; form < 200; form++)
            {
                var definition = BusinessFormDefinition.Create();
                var questionId = Guid.CreateVersion7();
                var questions = $$$"""
                    [{"fieldId":"{{{questionId:D}}}","type":"choice","label":{"es":"Opción"},"source":{"catalog":"{{{catalogId:D}}}"}}]
                    """;
                var draft = $$"""{"format":1,"fields":{{questions}}}""";
                Assert.True(definition.SetDraft(1, "Formulario de prueba", names, prefix + form, "es", submit, draft, 1, creating: true).IsSuccess);
                var version = BusinessFormVersion.Create(definition.Id, 1, new string('0', 64));
                version.SealSchema($$"""{"format":1,"questions":{{questions}}}""");
                version.SealPresentation(names, submit, "es", 1);
                version.SealPublishedCultures(["es"]);
                db.Add(definition);
                db.Add(version);
                var values = $$"""[{"fieldId":"{{questionId:D}}","value":"{{itemId:D}}"}]""";
                for (var response = 0; response < 10; response++)
                    db.Add(BusinessFormRecord.Create(definition.Id, version.Id, definition.AllocateRecordNumber(),
                        scenario.FirstId, Guid.CreateVersion7(), now, values));
            }
            await db.SaveChangesAsync(Ct);
            return true;
        });

    [Fact]
    public async Task Each_usage_kind_blocks_deletion_with_conflict_and_uses()
    {
        await using var scenario = await FormRecipientScenario.CreateAsync(factory, Ct);
        using var client = await OperatorWithRecordsReadAsync(scenario);

        // 1. Draft question (source.catalog) -> forms (0 versions, 0 responses)
        {
            var (catalogId, _, _) = await CreateTargetCatalogAsync(client, "Borrador");
            var draft = SimpleDraft("Form borrador", "DBR", catalogId);
            await CreateFormAsync(client, draft);
            await AssertBlockedAsync(client, catalogId, "forms", "Form borrador", versionCount: 0, responseCount: 0);
        }

        // 2. Soft-deleted form -> UsageCount is 0, but deletion is still blocked by forms
        {
            var (catalogId, _, _) = await CreateTargetCatalogAsync(client, "Eliminado");
            var created = await CreateFormAsync(client, SimpleDraft("Form eliminado", "DELF", catalogId));
            var formId = created.GetProperty("definition").GetProperty("id").GetGuid();
            using var deleteForm = await SendDeleteAsync(client, $"/api/forms/definitions/{formId}", 1);
            Assert.Equal(HttpStatusCode.NoContent, deleteForm.StatusCode);

            using var detailResp = await client.GetAsync($"/api/forms/catalogs/{catalogId}", Ct);
            var detail = await detailResp.ReadJsonAsync();
            Assert.Equal(0, detail.GetProperty("usageCount").GetInt32());
            await AssertBlockedAsync(client, catalogId, "forms", "Form eliminado", versionCount: 0, responseCount: 0);
        }

        // 3. Old superseded version -> v1 used it, v2 removed it (UsageCount is 0, versionCount is 1)
        {
            var (catalogId, _, _) = await CreateTargetCatalogAsync(client, "Versión vieja");
            var created = await CreateFormAsync(client, SimpleDraft("Form versión vieja", "OLDV", catalogId));
            var formId = created.GetProperty("definition").GetProperty("id").GetGuid();
            await SealPublishedVersionAsync(scenario, formId, 1, activate: true);

            // Draft & v2 switch to plain shortText without the catalog
            var v2Draft = TextOnlyDraft("Form versión vieja", "OLDV", 1);
            using var savedV2 = await client.PutAsJsonAsync($"/api/forms/definitions/{formId}/draft", v2Draft, Ct);
            Assert.True(savedV2.StatusCode == HttpStatusCode.OK, await savedV2.Content.ReadAsStringAsync(Ct));
            await SealPublishedVersionAsync(scenario, formId, 2, activate: true);

            using var detailResp = await client.GetAsync($"/api/forms/catalogs/{catalogId}", Ct);
            var detail = await detailResp.ReadJsonAsync();
            Assert.Equal(0, detail.GetProperty("usageCount").GetInt32());
            await AssertBlockedAsync(client, catalogId, "forms", "Form versión vieja", versionCount: 1, responseCount: 0);
        }

        // 4. Fixed match filter on another catalog's question holding an option of this catalog
        {
            var (catalogId, itemId, _) = await CreateTargetCatalogAsync(client, "Filtro fijo");
            var hostCatalog = await CreateCatalogPointingToAsync(client, "Anfitrión filtro", catalogId, filterRole: true);
            // Remove the field link in a standalone check? No, even if the question uses hostCatalog and filters by itemId:
            var draft = SimpleDraft("Form filtro fijo", "FIXM", hostCatalog.CatalogId,
                matchFieldId: hostCatalog.FieldId, matchValue: itemId.ToString("D"));
            await CreateFormAsync(client, draft);
            await AssertBlockedAsync(client, catalogId, "forms", "Form filtro fijo");
        }

        // 5. groupBy referencing a field of the catalog, plus showWhen referencing an option of another catalog
        {
            var (groupCatalogId, _, groupFieldId) = await CreateTargetCatalogAsync(client, "Agrupado", filterField: true);
            var (whenCatalogId, whenItemId, _) = await CreateTargetCatalogAsync(client, "Condición");
            var created = await CreateFormAsync(client, SimpleDraft("Form condición y grupo", "CGRP", whenCatalogId));
            var formId = created.GetProperty("definition").GetProperty("id").GetGuid();
            var q1 = created.GetProperty("definition").GetProperty("draft").GetProperty("fields")[0].GetProperty("fieldId").GetGuid();

            using var putResp = await client.PutAsJsonAsync($"/api/forms/definitions/{formId}/draft", new JsonObject
            {
                ["requestId"] = Guid.NewGuid().ToString("D"),
                ["expectedRevision"] = 1,
                ["name"] = new JsonObject { ["es"] = "Form condición y grupo", ["en"] = "Condition and group" },
                ["prefix"] = "CGRP",
                ["draft"] = new JsonObject
                {
                    ["format"] = 1,
                    ["culture"] = "es",
                    ["submitLabel"] = new JsonObject { ["es"] = "Enviar", ["en"] = "Submit" },
                    ["fields"] = new JsonArray(
                        new JsonObject
                        {
                            ["localId"] = "q1", ["fieldId"] = q1.ToString("D"), ["type"] = "choice",
                            ["label"] = new JsonObject { ["es"] = "Condición", ["en"] = "Condition" }, ["required"] = true,
                            ["source"] = new JsonObject { ["catalog"] = whenCatalogId.ToString("D") },
                        },
                        new JsonObject
                        {
                            ["localId"] = "q2", ["type"] = "choice",
                            ["label"] = new JsonObject { ["es"] = "Grupo", ["en"] = "Group" }, ["required"] = true,
                            ["source"] = new JsonObject { ["catalog"] = groupCatalogId.ToString("D"), ["groupBy"] = groupFieldId.ToString("D") },
                            ["showWhen"] = new JsonObject
                            {
                                ["questionId"] = q1.ToString("D"),
                                ["values"] = new JsonArray(whenItemId.ToString("D")),
                            },
                        }),
                },
            }, Ct);
            Assert.True(putResp.StatusCode == HttpStatusCode.OK, await putResp.Content.ReadAsStringAsync(Ct));
            await AssertBlockedAsync(client, groupCatalogId, "forms", "Form condición y grupo");

            await SealPublishedVersionAsync(scenario, formId, 1, activate: true);
            await AssertBlockedAsync(client, whenCatalogId, "forms", "Form condición y grupo", versionCount: 1, responseCount: 0);
        }

        // 6. DocumentReadingJson lookup referencing a fieldId of the catalog, and ProposalEvidenceJson sealing catalog.id
        {
            var (docCatalogId, _, docFieldId) = await CreateTargetCatalogAsync(client, "Lectura doc");
            var (propCatalogId, _, _) = await CreateTargetCatalogAsync(client, "Evidencia IA");
            await scenario.ScopeAsync(async services =>
            {
                var db = services.GetRequiredService<ApplicationDbContext>();
                var createdDoc = await CreateFormAsync(client, TextOnlyCreateDraft("Form lectura doc", "DOCR"));
                var docFormId = createdDoc.GetProperty("definition").GetProperty("id").GetGuid();
                var storedDoc = await db.Set<BusinessFormDefinition>().SingleAsync(d => d.Id == docFormId, Ct);
                db.Entry(storedDoc).Property("DocumentReadingJson").CurrentValue =
                    $$"""{"enabled":false,"recognition":"","lookups":[{"questionId":"{{Guid.CreateVersion7():D}}","sourceQuestionId":"{{Guid.CreateVersion7():D}}","field":"{{docFieldId:D}}"}]}""";

                var createdProp = await CreateFormAsync(client, TextOnlyCreateDraft("Form evidencia IA", "PRPE"));
                var propFormId = createdProp.GetProperty("definition").GetProperty("id").GetGuid();
                var storedProp = await db.Set<BusinessFormDefinition>().SingleAsync(d => d.Id == propFormId, Ct);
                storedProp.RecordProposal(Guid.CreateVersion7(),
                    $$$"""{"originalProposal":{"questions":[{"catalog":{"id":"{{{propCatalogId:D}}}"}}]}}""");
                await db.SaveChangesAsync(Ct);
                return true;
            });
            await AssertBlockedAsync(client, docCatalogId, "forms", "Form lectura doc");
            await AssertBlockedAsync(client, propCatalogId, "forms", "Form evidencia IA");
        }

        // 7. Direct response (BusinessFormRecordReference + BusinessFormRecordCatalogField + ValuesJson)
        using var client2 = await OperatorWithRecordsReadAsync(scenario);
        {
            var (catalogId, itemId, fieldId) = await CreateTargetCatalogAsync(client2, "Con respuestas");
            var created = await CreateFormAsync(client2, SimpleDraft("Visita con respuestas", "VRES", catalogId));
            var formId = created.GetProperty("definition").GetProperty("id").GetGuid();
            var questionId = created.GetProperty("definition").GetProperty("draft").GetProperty("fields")[0].GetProperty("fieldId").GetGuid();
            var v1 = await SealPublishedVersionAsync(scenario, formId, 1, activate: true);
            var v2 = await SealPublishedVersionAsync(scenario, formId, 2, activate: true);
            await SeedRecordAsync(scenario, formId, v1, questionId, catalogId, itemId, fieldId);
            await SeedRecordAsync(scenario, formId, v2, questionId, catalogId, itemId, fieldId);

            using var rejected = await SendDeleteAsync(client2, $"/api/forms/catalogs/{catalogId}", 1);
            Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
            var problem = await rejected.ReadJsonAsync();
            Assert.Equal(FormCatalogErrors.InUse.Code, problem.GetProperty("code").GetString());
            var uses = problem.GetProperty("uses").EnumerateArray().ToArray();
            Assert.Equal(["forms", "records"], uses.Select(u => u.GetProperty("kind").GetString()));
            Assert.Equal("Visita con respuestas", uses[0].GetProperty("name").GetString());
            Assert.Equal(2, uses[0].GetProperty("versionCount").GetInt32());
            Assert.Equal(2, uses[0].GetProperty("responseCount").GetInt32());
            Assert.Equal(2, uses[1].GetProperty("count").GetInt32());
        }

        // 8. Sealed extra field in another catalog's BusinessFormRecordReference.FieldValuesJson & CaptureOriginJson (only records matches!)
        {
            var (sealedCatalogId, sealedItemId, _) = await CreateTargetCatalogAsync(client2, "Sellado en extra");
            var (originCatalogId, originItemId, _) = await CreateTargetCatalogAsync(client2, "Origen captura");
            var (hostCatalogId, hostItemId, hostFieldId) = await CreateTargetCatalogAsync(client2, "Catálogo host");
            var created = await CreateFormAsync(client2, SimpleDraft("Form referencia ajena", "REFA", hostCatalogId));
            var formId = created.GetProperty("definition").GetProperty("id").GetGuid();
            var questionId = created.GetProperty("definition").GetProperty("draft").GetProperty("fields")[0].GetProperty("fieldId").GetGuid();
            var v1 = await SealPublishedVersionAsync(scenario, formId, 1, activate: true);
            await scenario.ScopeAsync(async services =>
            {
                var db = services.GetRequiredService<ApplicationDbContext>();
                var now = services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
                var definition = await db.Set<BusinessFormDefinition>().SingleAsync(d => d.Id == formId, Ct);
                var receipt = Guid.NewGuid();
                var record = BusinessFormRecord.Create(definition.Id, v1, definition.AllocateRecordNumber(), scenario.FirstId, receipt, now,
                    JsonSerializer.Serialize(new[] { new { fieldId = questionId, value = hostItemId } }));
                record.SetCaptureOrigin(record.Id, Guid.CreateVersion7(),
                    JsonSerializer.Serialize(new { proposedValues = new[] { new { fieldId = questionId, value = originItemId.ToString("D") } } }));
                db.Add(record);
                db.Add(BusinessFormCaptureReceipt.Complete(receipt, definition.Id, v1, "sealed-extra", record.Id, record.Number, now));
                db.Add(BusinessFormRecordReference.Create(record.Id, definition.Id, questionId, hostCatalogId, 1, hostItemId,
                    "Opción", null, "Catálogo host", fieldValuesJson: JsonSerializer.Serialize(new[] { new { fieldId = hostFieldId, value = sealedItemId.ToString("D") } })));
                await db.SaveChangesAsync(Ct);
                return true;
            });

            await AssertBlockedAsync(client2, sealedCatalogId, "records", "Form referencia ajena");
            await AssertBlockedAsync(client2, originCatalogId, "records", "Form referencia ajena");
        }

        // 9. Inactive rule revision (RulesJson / QuestionSchemaJson) when form draft/versions do not use the catalog -> rules
        {
            var (ruleCatalogId, ruleItemId, _) = await CreateTargetCatalogAsync(client2, "Regla vieja");
            var created = await CreateFormAsync(client2, TextOnlyCreateDraft("Form con regla vieja", "RULV"));
            var formId = created.GetProperty("definition").GetProperty("id").GetGuid();
            await scenario.ScopeAsync(async services =>
            {
                var db = services.GetRequiredService<ApplicationDbContext>();
                // Revision 1 (inactive: ActiveRuleSetId stays null!) mentions ruleItemId in RulesJson
                var ruleSet = BusinessFormRuleSet.Create(formId, 1, "es",
                    $$"""[{"when":[{"fieldId":"{{Guid.CreateVersion7():D}}","operator":"equals","value":"{{ruleItemId:D}}"}]}]""",
                    false, """{"fields":[]}""");
                db.Add(ruleSet);
                await db.SaveChangesAsync(Ct);
                return true;
            });
            await AssertBlockedAsync(client2, ruleCatalogId, "rules", "Form con regla vieja");
        }

        // 10. Inactive suggestion revision (SuggestionsJson) when form draft/versions do not use the catalog -> suggestions
        using var client3 = await OperatorWithRecordsReadAsync(scenario);
        {
            var (sugCatalogId, sugItemId, _) = await CreateTargetCatalogAsync(client3, "Sugerencia vieja");
            var created = await CreateFormAsync(client3, TextOnlyCreateDraft("Form con sugerencia vieja", "SUGV"));
            var formId = created.GetProperty("definition").GetProperty("id").GetGuid();
            var v1 = await SealPublishedVersionAsync(scenario, formId, 1, activate: true);
            await scenario.ScopeAsync(async services =>
            {
                var db = services.GetRequiredService<ApplicationDbContext>();
                var suggestionSet = BusinessFormSuggestionSet.Create(formId, v1, 1, "es",
                    $$"""[{"when":[{"fieldId":"{{Guid.CreateVersion7():D}}","value":"{{sugItemId:D}}"}]}]""");
                db.Add(suggestionSet);
                await db.SaveChangesAsync(Ct);
                return true;
            });
            await AssertBlockedAsync(client3, sugCatalogId, "suggestions", "Form con sugerencia vieja");
        }

        // 11. Another catalog's inactive field & another catalog's option FieldValuesJson -> catalogs
        {
            var (fieldSourceCatalogId, _, _) = await CreateTargetCatalogAsync(client3, "Fuente de campo inactivo");
            var other = await CreateCatalogPointingToAsync(client3, "Sucursales con campo", fieldSourceCatalogId, filterRole: false);
            // Deactivate the field on "Sucursales con campo"
            using var deactivateField = await client3.PutAsJsonAsync($"/api/forms/catalogs/{other.CatalogId}", new
            {
                expectedRevision = 1,
                name = new { es = "Sucursales con campo", en = "Branches with field" },
                description = new { es = "", en = "" },
                fields = new[]
                {
                    new
                    {
                        id = other.FieldId, key = "linked", name = new { es = "Vínculo", en = "Link" },
                        type = "catalog", sourceCatalogId = fieldSourceCatalogId, required = false, unique = false,
                        min = (string?)null, max = (string?)null, maxLength = (int?)null, role = "data", position = 0, isActive = false,
                    },
                },
                confirmFieldRemovals = new[] { other.FieldId },
                items = Array.Empty<object>(),
            }, Ct);
            Assert.Equal(HttpStatusCode.OK, deactivateField.StatusCode);
            await AssertBlockedAsync(client3, fieldSourceCatalogId, "catalogs", "Sucursales con campo");

            // And scenario.ZoneCatalogId is used by scenario.CatalogId ("Proveedores") items & fields AND scenario.AttributeId ("Zona")
            await AssertBlockedAsync(client3, scenario.ZoneCatalogId, "catalogs", "Proveedores");
        }

        // 12. Inactive person attribute & person data of a soft-deleted user account -> people
        {
            var (attrCatalogId, _, _) = await CreateTargetCatalogAsync(client3, "Atributo inactivo");
            using var createdAttrResp = await client3.PostAsJsonAsync("/api/forms/person-attributes", new
            {
                key = "inactive_attr", name = new { es = "Región", en = "Region" }, type = "Catalog", sourceCatalogId = attrCatalogId,
            }, Ct);
            Assert.Equal(HttpStatusCode.OK, createdAttrResp.StatusCode);
            var attrJson = await createdAttrResp.ReadJsonAsync();
            var attrId = attrJson.GetProperty("id").GetGuid();
            var attrRevision = attrJson.GetProperty("revision").GetInt64();
            var attrPosition = attrJson.GetProperty("position").GetInt32();
            using var deactivateAttr = await client3.PutAsJsonAsync($"/api/forms/person-attributes/{attrId}", new
            {
                expectedRevision = attrRevision, name = new { es = "Región", en = "Region" }, type = "Catalog",
                sourceCatalogId = attrCatalogId, position = attrPosition, isActive = false, confirmValueRemoval = false,
            }, Ct);
            Assert.True(deactivateAttr.StatusCode == HttpStatusCode.OK, await deactivateAttr.Content.ReadAsStringAsync(Ct));
            await AssertBlockedAsync(client3, attrCatalogId, "people", "Región");

            // Soft-deleted user account holding an option in BusinessFormPersonData.ValuesJson even after attribute changed source
            var (orphanDataCatalogId, orphanItemId, _) = await CreateTargetCatalogAsync(client3, "Dato de cuenta borrada");
            await scenario.ScopeAsync(async services =>
            {
                await services.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(async ct =>
                {
                    var users = services.GetRequiredService<IUserRepository>();
                    var deletedUser = await users.CreateAsync(Email.Create(TestEmails.Unique("deleted-person")).Value, null, false, "Cuenta borrada", "es", ct);
                    var db = services.GetRequiredService<ApplicationDbContext>();
                    db.Add(BusinessFormPersonData.Create(deletedUser.Id,
                        JsonSerializer.Serialize(new Dictionary<string, string> { [Guid.CreateVersion7().ToString("D")] = orphanItemId.ToString("D") })));
                    await db.SaveChangesAsync(ct);
                    await users.DeleteAsync(deletedUser.Id, ct);
                    return Result.Success();
                }, CommitPolicy.OnSuccess, Ct);
                return true;
            });
            await AssertBlockedAsync(client3, orphanDataCatalogId, "people", expectedName: null);
        }
    }

    // A5: the uses of a catalog read its form references and the response counts the reference index keeps, never the references
    // its responses leave. With 10 and then 100 responses per form, no read of the index passes the rows the catalog has outside
    // responses; the counts are the distinct responses of the index, also after a response of each form stops naming the catalog.
    // The 20 forms share CreatedAtUtc and Guid v7 ids made within one millisecond sort at random, so which form the uses name first
    // is arbitrary: every form loses one response, and the first one, whichever it is, shows 99.
    [Fact]
    public async Task Catalog_uses_count_responses_without_reading_them_while_they_grow_tenfold()
    {
        await using var scenario = await FormRecipientScenario.CreateAsync(factory, Ct);
        using var client = await OperatorWithRecordsReadAsync(scenario);
        var (catalogId, itemId, _) = await CreateTargetCatalogAsync(client, "Usos crecientes", filterField: true);
        var forms = await SeedUsageAsync(scenario, catalogId, itemId, forms: 20, responses: 10);
        await AssertUsesReadOnlyTheCatalogAsync(scenario, catalogId, responses: 200, firstFormResponses: 10);

        await AddResponsesAsync(scenario, forms, itemId, responses: 90);
        await AssertUsesReadOnlyTheCatalogAsync(scenario, catalogId, responses: 2000, firstFormResponses: 100);

        var stopped = forms.Select(form => form.FirstRecordId).ToArray();
        Assert.Equal(stopped.Length, await scenario.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Database.ExecuteSqlAsync(
            $"""UPDATE "BusinessFormRecords" SET "ValuesJson" = '[]' WHERE "Id" = ANY({stopped})""", Ct)));
        await AssertUsesReadOnlyTheCatalogAsync(scenario, catalogId, responses: 1980, firstFormResponses: 99);
    }

    private sealed record UsageForm(Guid DefinitionId, Guid VersionId, Guid QuestionId, Guid FirstRecordId);

    private static Task<UsageForm[]> SeedUsageAsync(FormRecipientScenario scenario, Guid catalogId, Guid itemId, int forms, int responses) =>
        scenario.ScopeAsync(async services =>
        {
            var db = services.GetRequiredService<ApplicationDbContext>();
            var now = services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
            var prefix = "U" + Guid.CreateVersion7().ToString("N")[^5..].ToUpperInvariant();
            const string names = """{"es":"Formulario de usos","en":"Usage form"}""";
            const string submit = """{"es":"Enviar","en":"Submit"}""";
            var seeded = new List<UsageForm>();
            for (var form = 0; form < forms; form++)
            {
                var definition = BusinessFormDefinition.Create();
                var questionId = Guid.CreateVersion7();
                var questions = $$$"""
                    [{"fieldId":"{{{questionId:D}}}","type":"choice","label":{"es":"Opción"},"source":{"catalog":"{{{catalogId:D}}}"}}]
                    """;
                Assert.True(definition.SetDraft(1, "Formulario de usos", names, prefix + form, "es", submit, $$"""{"format":1,"fields":{{questions}}}""", 1,
                    creating: true).IsSuccess);
                var version = BusinessFormVersion.Create(definition.Id, 1, new string('0', 64));
                version.SealSchema($$"""{"format":1,"questions":{{questions}}}""");
                version.SealPresentation(names, submit, "es", 1);
                version.SealPublishedCultures(["es"]);
                db.Add(definition);
                db.Add(version);
                var records = Enumerable.Range(0, responses).Select(_ => BusinessFormRecord.Create(definition.Id, version.Id,
                    definition.AllocateRecordNumber(), scenario.FirstId, Guid.CreateVersion7(), now, UsageValues(questionId, itemId))).ToArray();
                db.AddRange(records);
                seeded.Add(new(definition.Id, version.Id, questionId, records[0].Id));
            }
            await db.SaveChangesAsync(Ct);
            return seeded.ToArray();
        });

    private static Task<bool> AddResponsesAsync(FormRecipientScenario scenario, IReadOnlyList<UsageForm> forms, Guid itemId, int responses) =>
        scenario.ScopeAsync(async services =>
        {
            var db = services.GetRequiredService<ApplicationDbContext>();
            var now = services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
            var ids = forms.Select(form => form.DefinitionId).ToArray();
            var definitions = await db.Set<BusinessFormDefinition>().Where(definition => ids.Contains(definition.Id)).ToDictionaryAsync(definition => definition.Id, Ct);
            foreach (var form in forms)
                for (var response = 0; response < responses; response++)
                    db.Add(BusinessFormRecord.Create(form.DefinitionId, form.VersionId, definitions[form.DefinitionId].AllocateRecordNumber(),
                        scenario.FirstId, Guid.CreateVersion7(), now, UsageValues(form.QuestionId, itemId)));
            await db.SaveChangesAsync(Ct);
            return true;
        });

    private static string UsageValues(Guid questionId, Guid itemId) => $$"""[{"fieldId":"{{questionId:D}}","value":"{{itemId:D}}"}]""";

    private static Task<bool> AssertUsesReadOnlyTheCatalogAsync(FormRecipientScenario scenario, Guid catalogId, int responses, int firstFormResponses) =>
        scenario.ScopeAsync(async services =>
        {
            var recorder = new FormResponseCommandRecorder();
            await using var db = new TestDbContext(new DbContextOptionsBuilder<ApplicationDbContext>(
                services.GetRequiredService<DbContextOptions<ApplicationDbContext>>()).AddInterceptors(recorder).Options);
            await db.Database.ExecuteSqlRawAsync("""ANALYZE "BusinessFormCatalogReferences" """, Ct);
            var outsideResponses = await db.Set<BusinessFormCatalogReference>().CountAsync(reference => reference.CatalogId == catalogId
                && reference.TargetKind < BusinessFormCatalogReferenceKind.FormRecord, Ct);
            recorder.Commands.Clear();

            var uses = await new FormCatalogReader(db).ListUsesAsync([catalogId], Ct);

            Assert.Equal(firstFormResponses, Assert.Single(uses, use => use.Kind == "forms").ResponseCount);
            Assert.Equal(responses, Assert.Single(uses, use => use.Kind == "records").Count);
            var statement = Assert.Single(recorder.Commands);
            await db.Database.OpenConnectionAsync(Ct);
            await ExplainPlanAssert.AssertReadsWithinScopeAsync(db.Database.GetDbConnection(), statement.Sql, statement.Parameters,
                new Dictionary<string, long> { ["BusinessFormCatalogReferences"] = outsideResponses }, Ct);
            return true;
        });

    [Fact]
    public async Task Unused_catalogs_delete_options_fields_and_folders_while_enforcing_revision_permissions_kind_and_privacy()
    {
        await using var scenario = await FormRecipientScenario.CreateAsync(factory, Ct);
        await scenario.PublishForPreparationAsync(factory, Ct);
        // Publish a second version and 2 responses on scenario.DefinitionId ("Pedir repuesto") so Proveedores has 2 versions and 2 responses
        var v2 = await SealPublishedVersionAsync(scenario, scenario.DefinitionId, 2, activate: true);
        await SeedRecordAsync(scenario, scenario.DefinitionId, v2, scenario.QuestionId, scenario.CatalogId, scenario.FirstItemId, scenario.DataFieldId);
        await SeedRecordAsync(scenario, scenario.DefinitionId, v2, scenario.QuestionId, scenario.CatalogId, scenario.SecondItemId, scenario.DataFieldId);

        using var manager = await OperatorWithRecordsReadAsync(scenario);
        using var catalogOnly = scenario.Client(actor: scenario.CatalogEditorId);
        using var readOnly = await ReadOnlyCatalogOperatorAsync(scenario);

        // Create a folder and put an unused Manual catalog (3 options + 1 extra field) and an unused Filters catalog in it
        using var folderResp = await manager.PostAsJsonAsync("/api/forms/folders", new { name = "Comercial", parentId = (Guid?)null, icon = "folder" }, Ct);
        Assert.Equal(HttpStatusCode.OK, folderResp.StatusCode);
        var folderId = (await folderResp.ReadJsonAsync()).GetProperty("id").GetGuid();

        using var createdManual = await manager.PostAsJsonAsync("/api/forms/catalogs", new
        {
            name = new { es = "Clientes", en = "Customers" },
            description = new { es = "Clientes para las visitas", en = "Customers for visits" },
            fields = new[]
            {
                new
                {
                    localId = "notes", id = (Guid?)null, key = "notes", name = new { es = "Notas", en = "Notes" },
                    type = "text", sourceCatalogId = (Guid?)null, required = false, unique = false,
                    min = (string?)null, max = (string?)null, maxLength = 120, role = "data", position = 0, isActive = true,
                },
            },
            items = new object[]
            {
                new { localId = "c1", code = "C1", text = new { es = "Comercial del Sur", en = "South Trade" }, isActive = true },
                new { localId = "c2", code = "C2", text = new { es = "Ferretería Norte", en = "North Hardware" }, isActive = true },
                new { localId = "c3", code = "C3", text = new { es = "Distribuidora Oeste", en = "West Supply" }, isActive = false },
            },
        }, Ct);
        Assert.Equal(HttpStatusCode.Created, createdManual.StatusCode);
        var manualJson = await createdManual.ReadJsonAsync();
        var manualId = manualJson.GetProperty("catalog").GetProperty("id").GetGuid();
        Assert.True(manualJson.GetProperty("catalog").GetProperty("deletion").GetProperty("canDelete").GetBoolean());
        Assert.Equal(3, manualJson.GetProperty("catalog").GetProperty("deletion").GetProperty("itemsCount").GetInt32());

        using var setManualFolders = await manager.PutAsJsonAsync($"/api/forms/catalogs/{manualId}/folders",
            new { expectedFolderIds = Array.Empty<Guid>(), folderIds = new[] { folderId } }, Ct);
        Assert.Equal(HttpStatusCode.OK, setManualFolders.StatusCode);

        using var createdFilters = await manager.PostAsJsonAsync("/api/forms/catalogs/filters", new
        {
            name = new { es = "Supervisores", en = "Supervisors" },
            description = new { es = "", en = "" },
            filters = new { textColumn = "name", detailColumn = (string?)null, conditions = Array.Empty<object>(), excludeRecipient = false, sortColumn = "name", sortDescending = false },
        }, Ct);
        Assert.Equal(HttpStatusCode.Created, createdFilters.StatusCode);
        var filtersId = (await createdFilters.ReadJsonAsync()).GetProperty("catalog").GetProperty("id").GetGuid();
        using var setFiltersFolders = await manager.PutAsJsonAsync($"/api/forms/catalogs/{filtersId}/folders",
            new { expectedFolderIds = Array.Empty<Guid>(), folderIds = new[] { folderId } }, Ct);
        Assert.Equal(HttpStatusCode.OK, setFiltersFolders.StatusCode);

        // Seed an External catalog and a Pending proposal catalog
        var (externalId, pendingProposalId) = await scenario.ScopeAsync(async services =>
        {
            var db = services.GetRequiredService<ApplicationDbContext>();
            var ext = BusinessFormCatalog.CreateExternal("arca.customers", "es",
                new Dictionary<string, string> { ["es"] = "Padrón externo", ["en"] = "External registry" },
                new Dictionary<string, string>(), BusinessFormCatalogValueType.Text);
            var prop = BusinessFormCatalog.CreateProposedManual("es",
                new Dictionary<string, string> { ["es"] = "Propuesta pendiente" },
                new Dictionary<string, string>(), BusinessFormCatalogValueType.Text, Guid.CreateVersion7(),
                """{"originalCulture":"es","requestedByUserId":"01990000-0000-7000-8000-000000000001","requestedAtUtc":"2026-10-20T10:00:00Z","turnId":"01990000-0000-7000-8000-000000000002","capabilityId":"forms.authoring.propose-catalog","capabilityVersion":2,"provenance":{"modelProfileId":"profile","modelProfileVersion":1,"instructionsId":"inst","instructionsVersion":1,"occurredAtUtc":"2026-10-20T10:00:00Z","channelId":"home"},"previewTotalCount":0,"manual":{"culture":"es","name":"Propuesta pendiente","description":"","valueType":"text","code":"P1","option":"Uno","fields":[]},"requestedIn":"app"}""");
            db.AddRange(ext, prop);
            await db.SaveChangesAsync(Ct);
            return (ext.Id, prop.Id);
        });

        // Export & verify detail + list in es/en and privacy without formtemplates.read
        using (var unusedDetail = await manager.GetAsync($"/api/forms/catalogs/{manualId}", Ct))
        {
            Assert.Equal(HttpStatusCode.OK, unusedDetail.StatusCode);
            await ExportCaptureAsync(unusedDetail, "detail-unused-es");
        }
        using (var usedDetail = await manager.GetAsync($"/api/forms/catalogs/{scenario.CatalogId}", Ct))
        {
            Assert.Equal(HttpStatusCode.OK, usedDetail.StatusCode);
            await ExportCaptureAsync(usedDetail, "detail-used-es");
            var body = await usedDetail.ReadJsonAsync();
            var deletion = body.GetProperty("deletion");
            Assert.False(deletion.GetProperty("canDelete").GetBoolean());
            var firstUse = deletion.GetProperty("uses")[0];
            Assert.Equal("forms", firstUse.GetProperty("kind").GetString());
            Assert.Equal("Pedir repuesto", firstUse.GetProperty("name").GetString());
            Assert.Equal(2, firstUse.GetProperty("versionCount").GetInt32());
            Assert.Equal(2, firstUse.GetProperty("responseCount").GetInt32());
        }
        foreach (var culture in new[] { "es", "en" })
        {
            manager.DefaultRequestHeaders.AcceptLanguage.Clear();
            manager.DefaultRequestHeaders.AcceptLanguage.ParseAdd(culture);
            using var listResp = await manager.GetAsync("/api/forms/catalogs?page=1&pageSize=20&sort=name", Ct);
            Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
            await ExportCaptureAsync(listResp, $"list-{culture}");
            using var inUseResp = await SendDeleteAsync(manager, $"/api/forms/catalogs/{scenario.CatalogId}", 2);
            Assert.Equal(HttpStatusCode.Conflict, inUseResp.StatusCode);
            await ExportCaptureAsync(inUseResp, $"in-use-{culture}");
        }
        manager.DefaultRequestHeaders.AcceptLanguage.Clear();
        manager.DefaultRequestHeaders.AcceptLanguage.ParseAdd("es");

        using (var privateList = await catalogOnly.GetAsync("/api/forms/catalogs?page=1&pageSize=20&sort=name", Ct))
        {
            Assert.Equal(HttpStatusCode.OK, privateList.StatusCode);
            await ExportCaptureAsync(privateList, "list-without-forms-read-es");
            var items = (await privateList.ReadJsonAsync()).GetProperty("items").EnumerateArray().ToArray();
            var suppliersRow = items.Single(row => row.GetProperty("id").GetGuid() == scenario.CatalogId);
            var firstUse = suppliersRow.GetProperty("deletion").GetProperty("uses")[0];
            Assert.Equal("forms", firstUse.GetProperty("kind").GetString());
            Assert.Equal(JsonValueKind.Null, firstUse.GetProperty("name").ValueKind);
            Assert.False(firstUse.TryGetProperty("versionCount", out _));
            Assert.False(firstUse.TryGetProperty("responseCount", out _));
        }

        // 403 without CatalogsManage
        using var forbidden = await SendDeleteAsync(readOnly, $"/api/forms/catalogs/{manualId}", 1);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        // 400 with invalid expectedRevision
        using var invalidRev = await SendDeleteAsync(manager, $"/api/forms/catalogs/{manualId}", 0);
        Assert.Equal(HttpStatusCode.BadRequest, invalidRev.StatusCode);

        // 409 with stale expectedRevision
        using var stale = await SendDeleteAsync(manager, $"/api/forms/catalogs/{manualId}", 99);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        await ExportCaptureAsync(stale, "revision-conflict-es");
        Assert.Equal(FormCatalogErrors.RevisionConflict.Code, (await stale.ReadJsonAsync()).GetProperty("code").GetString());

        // 409 on External and Pending proposal (and neither exposes deletion in detail)
        using var externalDetail = await manager.GetAsync($"/api/forms/catalogs/{externalId}", Ct);
        Assert.False((await externalDetail.ReadJsonAsync()).TryGetProperty("deletion", out _));
        using var externalDelete = await SendDeleteAsync(manager, $"/api/forms/catalogs/{externalId}", 1);
        Assert.Equal(HttpStatusCode.Conflict, externalDelete.StatusCode);
        Assert.Equal(FormCatalogErrors.ReadOnly.Code, (await externalDelete.ReadJsonAsync()).GetProperty("code").GetString());

        using var pendingDelete = await SendDeleteAsync(manager, $"/api/forms/catalogs/{pendingProposalId}", 1);
        Assert.Equal(HttpStatusCode.Conflict, pendingDelete.StatusCode);

        // 204 NoContent on unused Manual and Filters catalogs: removes catalog, options, fields, and folder memberships.
        // EC-6: the options and the folder memberships go with one statement each, without loading them first.
        using (var deletion = factory.CaptureSqlCommands())
        {
            using var deletedManual = await SendDeleteAsync(manager, $"/api/forms/catalogs/{manualId}", 1);
            Assert.Equal(HttpStatusCode.NoContent, deletedManual.StatusCode);
            AssertSingleDelete(deletion, "BusinessFormCatalogItems");
            AssertSingleDelete(deletion, "FormFolderMemberships");
        }
        using var deletedFilters = await SendDeleteAsync(manager, $"/api/forms/catalogs/{filtersId}", 1);
        Assert.Equal(HttpStatusCode.NoContent, deletedFilters.StatusCode);

        await scenario.ScopeAsync(async services =>
        {
            var db = services.GetRequiredService<ApplicationDbContext>();
            Assert.False(await db.Set<BusinessFormCatalog>().AnyAsync(c => c.Id == manualId || c.Id == filtersId, Ct));
            Assert.False(await db.Set<BusinessFormCatalogItem>().AnyAsync(i => i.CatalogId == manualId, Ct));
            Assert.False(await db.Set<BusinessFormFolderMembership>()
                .AnyAsync(m => m.ItemKind == FormFolderItemKind.Catalog && (m.ItemId == manualId || m.ItemId == filtersId), Ct));
            return true;
        });

        using var afterGet = await manager.GetAsync($"/api/forms/catalogs/{manualId}", Ct);
        Assert.Equal(HttpStatusCode.NotFound, afterGet.StatusCode);
        using var secondDelete = await SendDeleteAsync(manager, $"/api/forms/catalogs/{manualId}", 1);
        Assert.Equal(HttpStatusCode.NotFound, secondDelete.StatusCode);
    }

    [Fact]
    public async Task Deleting_a_catalog_can_finish_while_an_unrelated_definitions_lock_is_held()
    {
        await using var scenario = await FormRecipientScenario.CreateAsync(factory, Ct);
        using var client = scenario.Client();
        var (catalogId, _, _) = await CreateTargetCatalogAsync(client, "Espera lock");

        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var holder = scenario.ScopeAsync(async services =>
        {
            var drafts = services.GetRequiredService<IFormDraftRepository>();
            await services.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(async ct =>
            {
                await drafts.LockDefinitionsAsync(ct);
                held.SetResult();
                await release.Task;
                return Result.Success();
            }, CommitPolicy.OnSuccess, Ct);
            return true;
        });
        await held.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);

        try
        {
            using var response = await SendDeleteAsync(client, $"/api/forms/catalogs/{catalogId}", 1)
                .WaitAsync(TimeSpan.FromSeconds(15), Ct);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }
        finally
        {
            release.SetResult();
            await holder;
        }
    }

    [Fact]
    public async Task Deleting_a_catalog_waits_for_a_draft_linking_it_to_commit()
    {
        await using var scenario = await FormRecipientScenario.CreateAsync(factory, Ct);
        using var client = scenario.Client();
        var (catalogId, _, _) = await CreateTargetCatalogAsync(client, "Catálogo concurrente");
        var created = await CreateFormAsync(client, TextOnlyCreateDraft("Formulario concurrente", "RACE"));
        var formId = created.GetProperty("definition").GetProperty("id").GetGuid();
        var draft = SimpleDraft("Formulario concurrente", "RACE", catalogId);
        draft["expectedRevision"] = 1;

        var connectionString = await scenario.ScopeAsync(services => Task.FromResult(
            services.GetRequiredService<ApplicationDbContext>().Database.GetConnectionString()));
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        // Pause the draft's UPDATE just before commit, while it holds its advisory locks.
        await using var rowLock = new NpgsqlCommand("""
            SELECT 1 FROM "FormDefinitions" WHERE "Id" = @definitionId FOR UPDATE
            """, connection, transaction);
        rowLock.Parameters.AddWithValue("definitionId", formId);
        Assert.Equal(1, await rowLock.ExecuteScalarAsync(Ct));

        var editing = client.PutAsJsonAsync($"/api/forms/definitions/{formId}/draft", draft, Ct);
        Task<HttpResponseMessage>? deleting = null;
        try
        {
            var editingPid = await PostgresLockWait.FindBlockedBackendAsync(transaction, connection.ProcessID, editing, Ct);
            Assert.NotNull(editingPid);
            deleting = SendDeleteAsync(client, $"/api/forms/catalogs/{catalogId}", 1);
            await PostgresLockWait.FindBlockedBackendAsync(transaction, editingPid.Value, deleting, Ct);
        }
        finally
        {
            await transaction.RollbackAsync(Ct);
        }

        using var edited = await editing.WaitAsync(TimeSpan.FromSeconds(15), Ct);
        using var deleted = await deleting!.WaitAsync(TimeSpan.FromSeconds(15), Ct);
        Assert.True(edited.StatusCode == HttpStatusCode.OK, await edited.Content.ReadAsStringAsync(Ct));
        Assert.Equal(HttpStatusCode.Conflict, deleted.StatusCode);
        var problem = await deleted.ReadJsonAsync();
        Assert.Equal(FormCatalogErrors.InUse.Code, problem.GetProperty("code").GetString());
        Assert.Equal("forms", problem.GetProperty("uses")[0].GetProperty("kind").GetString());
    }

    private static async Task<(Guid CatalogId, Guid ItemId, Guid FieldId)> CreateTargetCatalogAsync(
        HttpClient client, string name, bool filterField = false)
    {
        using var response = await client.PostAsJsonAsync("/api/forms/catalogs", new
        {
            name = new { es = name, en = name },
            description = new { es = "", en = "" },
            fields = new[]
            {
                new
                {
                    localId = "extra", id = (Guid?)null, key = "extra", name = new { es = "Extra", en = "Extra" },
                    type = "text", sourceCatalogId = (Guid?)null, required = false, unique = false,
                    min = (string?)null, max = (string?)null, maxLength = 100, role = filterField ? "filter" : "data", position = 0, isActive = true,
                },
            },
            items = new[]
            {
                new
                {
                    localId = "one", code = "ONE", text = new { es = "Opción uno", en = "Option one" }, isActive = true,
                },
            },
        }, Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await response.ReadJsonAsync();
        return (
            json.GetProperty("catalog").GetProperty("id").GetGuid(),
            json.GetProperty("itemIdentityMap").GetProperty("one").GetGuid(),
            json.GetProperty("fieldIdentityMap").GetProperty("extra").GetGuid());
    }

    private static async Task<(Guid CatalogId, Guid FieldId)> CreateCatalogPointingToAsync(
        HttpClient client, string name, Guid sourceCatalogId, bool filterRole)
    {
        using var response = await client.PostAsJsonAsync("/api/forms/catalogs", new
        {
            name = new { es = name, en = name },
            description = new { es = "", en = "" },
            fields = new[]
            {
                new
                {
                    localId = "linked", id = (Guid?)null, key = "linked", name = new { es = "Vínculo", en = "Link" },
                    type = "catalog", sourceCatalogId, required = false, unique = false,
                    min = (string?)null, max = (string?)null, maxLength = (int?)null, role = filterRole ? "filter" : "data", position = 0, isActive = true,
                },
            },
            items = Array.Empty<object>(),
        }, Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await response.ReadJsonAsync();
        return (
            json.GetProperty("catalog").GetProperty("id").GetGuid(),
            json.GetProperty("fieldIdentityMap").GetProperty("linked").GetGuid());
    }

    private static JsonObject SimpleDraft(string name, string prefix, Guid catalogId, Guid? matchFieldId = null, string? matchValue = null)
    {
        var source = new JsonObject { ["catalog"] = catalogId.ToString("D") };
        if (matchFieldId is { } fId && matchValue is not null)
            source["match"] = new JsonArray(new JsonObject { ["fieldId"] = fId.ToString("D"), ["value"] = matchValue });
        return new JsonObject
        {
            ["requestId"] = Guid.NewGuid().ToString("D"),
            ["name"] = new JsonObject { ["es"] = name, ["en"] = name },
            ["prefix"] = prefix,
            ["draft"] = new JsonObject
            {
                ["format"] = 1,
                ["culture"] = "es",
                ["submitLabel"] = new JsonObject { ["es"] = "Enviar", ["en"] = "Submit" },
                ["fields"] = new JsonArray(new JsonObject
                {
                    ["localId"] = "q1", ["type"] = "choice",
                    ["label"] = new JsonObject { ["es"] = "Pregunta", ["en"] = "Question" }, ["required"] = true,
                    ["source"] = source,
                }),
            },
        };
    }

    private static JsonObject TextOnlyCreateDraft(string name, string prefix) => new()
    {
        ["requestId"] = Guid.NewGuid().ToString("D"),
        ["name"] = new JsonObject { ["es"] = name, ["en"] = name },
        ["prefix"] = prefix,
        ["draft"] = new JsonObject
        {
            ["format"] = 1,
            ["culture"] = "es",
            ["submitLabel"] = new JsonObject { ["es"] = "Enviar", ["en"] = "Submit" },
            ["fields"] = new JsonArray(new JsonObject
            {
                ["localId"] = "q1", ["type"] = "shortText",
                ["label"] = new JsonObject { ["es"] = "Texto", ["en"] = "Text" }, ["required"] = true, ["maxLength"] = 100,
            }),
        },
    };

    private static JsonObject TextOnlyDraft(string name, string prefix, long expectedRevision) => new()
    {
        ["requestId"] = Guid.NewGuid().ToString("D"),
        ["expectedRevision"] = expectedRevision,
        ["name"] = new JsonObject { ["es"] = name, ["en"] = name },
        ["prefix"] = prefix,
        ["draft"] = new JsonObject
        {
            ["format"] = 1,
            ["culture"] = "es",
            ["submitLabel"] = new JsonObject { ["es"] = "Enviar", ["en"] = "Submit" },
            ["fields"] = new JsonArray(new JsonObject
            {
                ["localId"] = "q2",
                ["type"] = "shortText", ["label"] = new JsonObject { ["es"] = "Texto", ["en"] = "Text" }, ["required"] = true, ["maxLength"] = 100,
            }),
        },
    };

    private static async Task<JsonElement> CreateFormAsync(HttpClient client, JsonObject draft)
    {
        using var response = await client.PostAsJsonAsync("/api/forms/definitions", draft, Ct);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return await response.ReadJsonAsync();
    }

    private static Task<Guid> SealPublishedVersionAsync(FormRecipientScenario scenario, Guid definitionId, int versionNumber, bool activate) =>
        scenario.ScopeAsync(async services =>
        {
            var db = services.GetRequiredService<ApplicationDbContext>();
            var definition = await db.Set<BusinessFormDefinition>().SingleAsync(d => d.Id == definitionId, Ct);
            var draft = JsonSerializer.Deserialize<ArquitecturaBase.Application.Modules.BusinessForms.Models.FormQuestionSchema>(
                definition.SchemaJson, JsonSerializerOptions.Web)!;
            var existingFields = await db.Set<BusinessFormField>().Where(f => f.DefinitionId == definitionId).Select(f => f.Id).ToListAsync(Ct);
            foreach (var field in draft.Fields.Where(f => !existingFields.Contains(f.FieldId)))
                db.Set<BusinessFormField>().Add(BusinessFormField.Register(field.FieldId, definitionId, field.Key, field.Type));
            await db.SaveChangesAsync(Ct);

            var schema = JsonSerializer.Serialize(
                new ArquitecturaBase.Application.Modules.BusinessForms.Models.FormVersionSchema(1, draft.Fields, draft.Sections),
                JsonSerializerOptions.Web);
            var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(schema)));
            var version = BusinessFormVersion.Create(definitionId, versionNumber, hash);
            version.SealSchema(schema);
            version.SealPresentation(definition.NameJson, definition.SubmitLabelJson, definition.Culture, draft.Fields.Count);
            db.Set<BusinessFormVersion>().Add(version);
            await db.SaveChangesAsync(Ct);
            if (activate)
            {
                Assert.True(definition.ActivateVersion(definition.ActiveVersionId, version.Id).IsSuccess);
                await db.SaveChangesAsync(Ct);
            }
            return version.Id;
        });

    private static Task<bool> SeedRecordAsync(FormRecipientScenario scenario, Guid definitionId, Guid versionId, Guid questionId,
        Guid catalogId, Guid itemId, Guid fieldId) =>
        scenario.ScopeAsync(async services =>
        {
            var db = services.GetRequiredService<ApplicationDbContext>();
            var now = services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
            var definition = await db.Set<BusinessFormDefinition>().SingleAsync(d => d.Id == definitionId, Ct);
            var receipt = Guid.NewGuid();
            var number = definition.AllocateRecordNumber();
            var record = BusinessFormRecord.Create(definitionId, versionId, number, scenario.FirstId, receipt, now,
                JsonSerializer.Serialize(new[] { new { fieldId = questionId, value = itemId } }));
            db.Add(record);
            db.Add(BusinessFormCaptureReceipt.Complete(receipt, definitionId, versionId, "catalog-del-" + Guid.NewGuid().ToString("N"), record.Id, number, now));
            db.Add(BusinessFormRecordReference.Create(record.Id, definitionId, questionId, catalogId, 1, itemId, "Opción", null, "Catálogo"));
            var existingSealed = await db.Set<BusinessFormRecordCatalogField>()
                .SingleOrDefaultAsync(f => f.DefinitionId == definitionId && f.CatalogId == catalogId && f.FieldId == fieldId, Ct);
            if (existingSealed is null)
                db.Add(BusinessFormRecordCatalogField.Create(definitionId, catalogId, fieldId, "extra", """{"es":"Extra","en":"Extra"}""", "text", "data", 0, number));
            else
                existingSealed.Seal("extra", """{"es":"Extra","en":"Extra"}""", "text", "data", 0, number);
            await db.SaveChangesAsync(Ct);
            return true;
        });

    private static async Task AssertBlockedAsync(HttpClient client, Guid catalogId, string expectedKind, string? expectedName,
        int? versionCount = null, int? responseCount = null)
    {
        using var detailResp = await client.GetAsync($"/api/forms/catalogs/{catalogId}", Ct);
        Assert.Equal(HttpStatusCode.OK, detailResp.StatusCode);
        var detail = await detailResp.ReadJsonAsync();
        var deletion = detail.GetProperty("deletion");
        Assert.False(deletion.GetProperty("canDelete").GetBoolean());

        using var deleteResp = await SendDeleteAsync(client, $"/api/forms/catalogs/{catalogId}", detail.GetProperty("revision").GetInt64());
        Assert.Equal(HttpStatusCode.Conflict, deleteResp.StatusCode);
        var problem = await deleteResp.ReadJsonAsync();
        Assert.Equal(FormCatalogErrors.InUse.Code, problem.GetProperty("code").GetString());
        var uses = problem.GetProperty("uses").EnumerateArray().ToArray();
        Assert.NotEmpty(uses);
        var match = Assert.Single(uses, u => u.GetProperty("kind").GetString() == expectedKind);
        Assert.Equal(expectedName, match.GetProperty("name").GetString());
        if (versionCount.HasValue) Assert.Equal(versionCount.Value, match.GetProperty("versionCount").GetInt32());
        if (responseCount.HasValue) Assert.Equal(responseCount.Value, match.GetProperty("responseCount").GetInt32());
    }

    private static void AssertSingleDelete(SqlCaptureSession sql, string table)
    {
        var command = Assert.Single(sql.Commands, command => command.CommandText.Contains($"\"{table}\"", StringComparison.Ordinal));
        Assert.StartsWith($"DELETE FROM \"{table}\"", command.CommandText.TrimStart(), StringComparison.Ordinal);
    }

    private static Task<HttpResponseMessage> SendDeleteAsync(HttpClient client, string path, long? expectedRevision) =>
        client.SendAsync(new HttpRequestMessage(HttpMethod.Delete, path)
        {
            Content = JsonContent.Create(new { expectedRevision }),
        }, Ct);

    private static async Task<HttpClient> OperatorWithRecordsReadAsync(FormRecipientScenario scenario)
    {
        var actorId = await scenario.AddPersonAsync("Operador completo", [
            BusinessFormsPermissions.Read, BusinessFormsPermissions.Manage, BusinessFormsPermissions.Publish,
            BusinessFormsPermissions.RecordsRead, BusinessFormsPermissions.CatalogsRead, BusinessFormsPermissions.CatalogsManage,
            BusinessFormsPermissions.PersonDataManage, Permissions.Users.Manage,
        ], Ct);
        return scenario.Client(actor: actorId);
    }

    private static async Task<HttpClient> ReadOnlyCatalogOperatorAsync(FormRecipientScenario scenario)
    {
        var actorId = await scenario.AddPersonAsync("Lector catálogos", [BusinessFormsPermissions.CatalogsRead], Ct);
        return scenario.Client(actor: actorId);
    }

    private static async Task ExportCaptureAsync(HttpResponseMessage response, string name)
    {
        var output = Environment.GetEnvironmentVariable("FORMS_CATALOG_DELETION_HTTP_OUTPUT");
        if (string.IsNullOrWhiteSpace(output)) return;
        Directory.CreateDirectory(output);
        await File.WriteAllBytesAsync(Path.Combine(output, name + ".json"), await response.Content.ReadAsByteArrayAsync(Ct), Ct);
    }
}
