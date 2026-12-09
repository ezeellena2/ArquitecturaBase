using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.BusinessForms;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Domain.Authorization;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.BusinessForms;

[Collection(ApiTestGroup.Name)]
public sealed class FormPersonDataHttpTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("es")]
    [InlineData("en")]
    public async Task Person_data_uses_its_own_revision_and_user_managers_can_select_values_without_catalog_read_access(string culture)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        using var manager = await OperatorAsync(BusinessFormsPermissions.CatalogsRead, BusinessFormsPermissions.CatalogsManage,
            BusinessFormsPermissions.PersonDataManage, Permissions.Users.Read, Permissions.Users.Manage);
        manager.DefaultRequestHeaders.AcceptLanguage.ParseAdd(culture);
        using var catalogResponse = await manager.PostAsJsonAsync("/api/forms/catalogs", new
        {
            name = new { es = "Zonas " + suffix, en = "Zones " + suffix },
            description = new { es = "Zonas del piloto", en = "Pilot zones" },
            items = new[]
            {
                Item("central", "CENTRAL", "Centro", "Central", true),
                Item("south", "SOUTH", "Sur", "South", true),
                Item("old", "OLD", "Retirada", "Retired", false),
            },
        }, Ct);
        Assert.Equal(HttpStatusCode.Created, catalogResponse.StatusCode);
        var catalog = (await catalogResponse.ReadJsonAsync()).GetProperty("catalog");
        var catalogId = catalog.GetProperty("id").GetGuid();
        Assert.Equal(culture, catalog.GetProperty("originalCulture").GetString());
        var items = await factory.ExecuteDbContextAsync(db => db.Set<BusinessFormCatalogItem>().Where(item => item.CatalogId == catalogId)
            .ToDictionaryAsync(item => item.Code, item => item.Id, Ct));

        using var attributeCreated = await manager.PostAsJsonAsync("/api/forms/person-attributes", new
        {
            key = "zone_" + suffix, name = new { es = "Zona", en = "Zone" }, type = "Catalog", sourceCatalogId = catalogId,
        }, Ct);
        Assert.Equal(HttpStatusCode.OK, attributeCreated.StatusCode);
        await FormPersonDataContractCapture.WriteAsync(attributeCreated, culture, "attribute-created", Ct);
        var createdAttribute = await attributeCreated.ReadJsonAsync();
        var attributeId = createdAttribute.GetProperty("id").GetGuid();
        Assert.Equal(culture, createdAttribute.GetProperty("originalCulture").GetString());
        var userId = await factory.InTransactionAsync(async services =>
        {
            var users = services.GetRequiredService<IUserRepository>();
            var user = await users.CreateAsync(Email.Create(TestEmails.Unique("person-data-subject")).Value,
                null, false, "Persona E2 " + suffix, "es", Ct);
            return user.Id;
        });

        using var editor = await OperatorAsync(Permissions.Users.Manage);
        editor.DefaultRequestHeaders.AcceptLanguage.ParseAdd(culture);
        using var catalogForbidden = await editor.GetAsync($"/api/forms/catalogs/{catalogId}/items", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, catalogForbidden.StatusCode);
        using var sourceOptions = await editor.GetAsync($"/api/forms/person-attributes/{attributeId}/options?page=1&pageSize=20", Ct);
        Assert.Equal(HttpStatusCode.OK, sourceOptions.StatusCode);
        await FormPersonDataContractCapture.WriteAsync(sourceOptions, culture, "person-options", Ct);
        var options = await sourceOptions.ReadJsonAsync();
        Assert.Equal(2, options.GetProperty("totalCount").GetInt32());
        Assert.Contains(options.GetProperty("items").EnumerateArray(), option => option.GetProperty("id").GetGuid() == items["CENTRAL"]
            && option.GetProperty("text").GetString() == (culture == "en" ? "Central" : "Centro"));
        Assert.All(options.GetProperty("items").EnumerateArray(), option => Assert.Equal(2, option.EnumerateObject().Count()));

        using var empty = await editor.GetAsync($"/api/forms/person-data/{userId}", Ct);
        Assert.Equal(HttpStatusCode.OK, empty.StatusCode);
        await FormPersonDataContractCapture.WriteAsync(empty, culture, "person-data-empty", Ct);
        var emptyJson = await empty.ReadJsonAsync();
        Assert.Equal(JsonValueKind.Null, emptyJson.GetProperty("revision").ValueKind);
        Assert.Empty(emptyJson.GetProperty("values").EnumerateObject());

        var values = new Dictionary<string, string?> { [attributeId.ToString("D")] = items["CENTRAL"].ToString("D") };
        using var saved = await editor.PutAsJsonAsync($"/api/forms/person-data/{userId}", new { expectedRevision = (long?)null, values }, Ct);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        await FormPersonDataContractCapture.WriteAsync(saved, culture, "person-data-saved", Ct);
        var savedJson = await saved.ReadJsonAsync();
        Assert.Equal(1, savedJson.GetProperty("revision").GetInt64());
        Assert.Equal(items["CENTRAL"].ToString("D"), savedJson.GetProperty("values").GetProperty(attributeId.ToString("D")).GetProperty("value").GetString());

        using var detail = await editor.GetAsync($"/api/forms/person-data/{userId}", Ct);
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        await FormPersonDataContractCapture.WriteAsync(detail, culture, "person-data", Ct);
        Assert.Equal(culture == "en" ? "Central" : "Centro", (await detail.ReadJsonAsync()).GetProperty("values")
            .GetProperty(attributeId.ToString("D")).GetProperty("text").GetString());
        using var people = await manager.GetAsync("/api/forms/person-data?page=1&pageSize=20&search=" + Uri.EscapeDataString("Persona E2 " + suffix), Ct);
        Assert.Equal(HttpStatusCode.OK, people.StatusCode);
        await FormPersonDataContractCapture.WriteAsync(people, culture, "people", Ct);
        var peopleJson = await people.ReadJsonAsync();
        Assert.Equal(userId, Assert.Single(peopleJson.GetProperty("items").EnumerateArray()).GetProperty("userId").GetGuid());
        using var pageOnly = await manager.GetAsync("/api/forms/person-data?includeMissing=false&search=" + Uri.EscapeDataString("Persona E2 " + suffix), Ct);
        Assert.Equal(HttpStatusCode.OK, pageOnly.StatusCode);
        var pageJson = await pageOnly.ReadJsonAsync();
        Assert.Equal(userId, Assert.Single(pageJson.GetProperty("items").EnumerateArray()).GetProperty("userId").GetGuid());
        Assert.Empty(pageJson.GetProperty("missing").EnumerateArray());
        using var forbiddenSummary = await editor.GetAsync("/api/forms/person-data/missing", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenSummary.StatusCode);
        using var summary = await manager.GetAsync("/api/forms/person-data/missing?search=" + Uri.EscapeDataString("Persona E2 " + suffix), Ct);
        Assert.Equal(HttpStatusCode.OK, summary.StatusCode);
        Assert.DoesNotContain((await summary.ReadJsonAsync()).EnumerateArray(), row => row.GetProperty("attributeId").GetGuid() == attributeId);
        Assert.Contains(peopleJson.GetProperty("missing").EnumerateArray(), row => row.GetProperty("attributeId").GetGuid() == attributeId
            && row.GetProperty("count").GetInt32() == 0);

        using var stale = await editor.PutAsJsonAsync($"/api/forms/person-data/{userId}", new { expectedRevision = (long?)null, values }, Ct);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("Forms.PersonData.RevisionConflict", (await stale.ReadJsonAsync()).GetProperty("code").GetString());
        await FormPersonDataContractCapture.WriteAsync(stale, culture, "conflict", Ct);
        using var invalid = await editor.PutAsJsonAsync($"/api/forms/person-data/{userId}", new
        {
            expectedRevision = 1, values = new Dictionary<string, string?> { [attributeId.ToString("D")] = items["OLD"].ToString("D") },
        }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal("Forms.PersonData.ValueInvalid", (await invalid.ReadJsonAsync()).GetProperty("code").GetString());
        await FormPersonDataContractCapture.WriteAsync(invalid, culture, "invalid-value", Ct);
        Assert.Equal(1, await factory.ExecuteDbContextAsync(db => db.Set<BusinessFormPersonData>()
            .Where(row => row.UserId == userId).Select(row => row.Revision).SingleAsync(Ct)));

        using var updated = await manager.PutAsJsonAsync($"/api/forms/person-attributes/{attributeId}", new
        {
            expectedRevision = 1, name = new { es = "Zona de atención", en = "Service zone" }, type = "Catalog",
            sourceCatalogId = catalogId, position = 1, isActive = true,
        }, Ct);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal(2, (await updated.ReadJsonAsync()).GetProperty("revision").GetInt64());
        await FormPersonDataContractCapture.WriteAsync(updated, culture, "attribute-updated", Ct);
        using var staleAttribute = await manager.PutAsJsonAsync($"/api/forms/person-attributes/{attributeId}", new
        {
            expectedRevision = 1, name = new { es = "Zona de atención", en = "Service zone" }, type = "Catalog",
            sourceCatalogId = catalogId, position = 1, isActive = true,
        }, Ct);
        Assert.Equal(HttpStatusCode.Conflict, staleAttribute.StatusCode);
        Assert.Equal("Forms.PersonAttribute.RevisionConflict", (await staleAttribute.ReadJsonAsync()).GetProperty("code").GetString());
        await FormPersonDataContractCapture.WriteAsync(staleAttribute, culture, "attribute-conflict", Ct);
        using var attributes = await editor.GetAsync("/api/forms/person-attributes", Ct);
        Assert.Equal(HttpStatusCode.OK, attributes.StatusCode);
        await FormPersonDataContractCapture.WriteAsync(attributes, culture, "attributes", Ct);
        var listedAttribute = Assert.Single((await attributes.ReadJsonAsync()).GetProperty("items").EnumerateArray(),
            row => row.GetProperty("id").GetGuid() == attributeId);
        Assert.Equal(culture, listedAttribute.GetProperty("originalCulture").GetString());

        using var forbiddenReader = await OperatorAsync(BusinessFormsPermissions.PersonDataManage);
        forbiddenReader.DefaultRequestHeaders.AcceptLanguage.ParseAdd(culture);
        using var forbidden = await forbiddenReader.GetAsync("/api/forms/person-data", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        await FormPersonDataContractCapture.WriteAsync(forbidden, culture, "forbidden", Ct);
        using var sourceInUse = await manager.PutAsJsonAsync($"/api/forms/catalogs/{catalogId}", new
        {
            expectedRevision = 1, name = new { es = "Zonas " + suffix, en = "Zones " + suffix },
            description = new { es = "Zonas del piloto", en = "Pilot zones" }, items = Array.Empty<object>(), isActive = false,
        }, Ct);
        Assert.Equal(HttpStatusCode.Conflict, sourceInUse.StatusCode);
        Assert.Equal("Forms.Catalog.SourceInUse", (await sourceInUse.ReadJsonAsync()).GetProperty("code").GetString());
        await FormPersonDataContractCapture.WriteAsync(sourceInUse, culture, "source-in-use", Ct);

        object ToText(bool confirm) => new
        {
            expectedRevision = 2, name = new { es = "Zona de atención", en = "Service zone" }, type = "Text",
            sourceCatalogId = (Guid?)null, position = 1, isActive = true, confirmValueRemoval = confirm,
        };
        using var unconfirmed = await manager.PutAsJsonAsync($"/api/forms/person-attributes/{attributeId}", ToText(false), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, unconfirmed.StatusCode);
        var unconfirmedJson = await unconfirmed.ReadJsonAsync();
        Assert.Equal("Forms.PersonAttribute.ValueRemovalNotConfirmed", unconfirmedJson.GetProperty("code").GetString());
        Assert.True(unconfirmedJson.GetProperty("errors").TryGetProperty("type", out _));
        Assert.Equal(1, unconfirmedJson.GetProperty("count").GetInt32());
        await FormPersonDataContractCapture.WriteAsync(unconfirmed, culture, "attribute-value-removal-confirmation", Ct);
        Assert.Equal(1, await factory.ExecuteDbContextAsync(db => db.Set<BusinessFormPersonData>()
            .Where(row => row.UserId == userId).Select(row => row.Revision).SingleAsync(Ct)));

        using var confirmed = await manager.PutAsJsonAsync($"/api/forms/person-attributes/{attributeId}", ToText(true), Ct);
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        Assert.Equal("Text", (await confirmed.ReadJsonAsync()).GetProperty("type").GetString());
        var cleared = await factory.ExecuteDbContextAsync(db => db.Set<BusinessFormPersonData>()
            .Where(row => row.UserId == userId).Select(row => new { row.Revision, row.ValuesJson }).SingleAsync(Ct));
        Assert.Equal(2, cleared.Revision);
        Assert.False(JsonDocument.Parse(cleared.ValuesJson).RootElement.TryGetProperty(attributeId.ToString("D"), out _));
    }

    [Fact]
    public async Task An_attribute_created_with_the_menu_in_English_needs_no_Spanish_name()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        using var manager = await OperatorAsync(BusinessFormsPermissions.PersonDataManage);
        manager.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en");

        using var created = await manager.PostAsJsonAsync("/api/forms/person-attributes", new
        {
            key = "branch_" + suffix, name = new { en = "Branch" }, type = "Text",
        }, Ct);

        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        await FormPersonDataContractCapture.WriteAsync(created, "en", "attribute-created-english-original", Ct);
        var attribute = await created.ReadJsonAsync();
        var attributeId = attribute.GetProperty("id").GetGuid();
        Assert.Equal("en", attribute.GetProperty("originalCulture").GetString());
        Assert.Equal(["en"], attribute.GetProperty("name").EnumerateObject().Select(property => property.Name));

        // With the menu in Spanish the stored English original stays required; the Spanish name is only a translation.
        manager.DefaultRequestHeaders.AcceptLanguage.Clear();
        manager.DefaultRequestHeaders.AcceptLanguage.ParseAdd("es");
        object Update(object name) => new
        {
            expectedRevision = 1, name, type = "Text", sourceCatalogId = (Guid?)null,
            position = attribute.GetProperty("position").GetInt32(), isActive = true,
        };
        using var missing = await manager.PutAsJsonAsync($"/api/forms/person-attributes/{attributeId}", Update(new { es = "Sucursal" }), Ct);
        using var translated = await manager.PutAsJsonAsync($"/api/forms/person-attributes/{attributeId}",
            Update(new { es = "Sucursal", en = "Branch" }), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        var error = await missing.ReadJsonAsync();
        Assert.Equal(FormPersonDataErrors.AttributeInvalid.Code, error.GetProperty("code").GetString());
        Assert.Equal(["name.en"], error.GetProperty("errors").EnumerateObject().Select(property => property.Name));
        Assert.Equal(HttpStatusCode.OK, translated.StatusCode);
        var saved = await translated.ReadJsonAsync();
        Assert.Equal(2, saved.GetProperty("revision").GetInt64());
        Assert.Equal("en", saved.GetProperty("originalCulture").GetString());
        Assert.Equal("Sucursal", saved.GetProperty("name").GetProperty("es").GetString());

        // The list is captured here, where this attribute surely exists: the list of another test holds whatever the
        // shared database has at that moment.
        using var listed = await manager.GetAsync("/api/forms/person-attributes", Ct);
        Assert.Equal(HttpStatusCode.OK, listed.StatusCode);
        await FormPersonDataContractCapture.WriteAsync(listed, "es", "attributes-english-original", Ct);
        var row = Assert.Single((await listed.ReadJsonAsync()).GetProperty("items").EnumerateArray(),
            item => item.GetProperty("id").GetGuid() == attributeId);
        Assert.Equal("en", row.GetProperty("originalCulture").GetString());
        Assert.Equal("Branch", row.GetProperty("name").GetProperty("en").GetString());
        Assert.Equal("Sucursal", row.GetProperty("name").GetProperty("es").GetString());
    }

    [Fact]
    public async Task Changing_an_attribute_type_asks_confirmation_only_for_people_who_are_not_deleted_and_still_clears_deleted_accounts()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        using var manager = await OperatorAsync(BusinessFormsPermissions.CatalogsRead, BusinessFormsPermissions.CatalogsManage,
            BusinessFormsPermissions.PersonDataManage, Permissions.Users.Manage);
        using var catalogResponse = await manager.PostAsJsonAsync("/api/forms/catalogs", new
        {
            name = new { es = "Zonas borradas " + suffix, en = "Deleted zones " + suffix },
            description = new { es = "Zonas", en = "Zones" }, items = new[] { Item("central", "CENTRAL", "Centro", "Central", true) },
        }, Ct);
        Assert.Equal(HttpStatusCode.Created, catalogResponse.StatusCode);
        var catalogId = (await catalogResponse.ReadJsonAsync()).GetProperty("catalog").GetProperty("id").GetGuid();
        var itemId = await factory.ExecuteDbContextAsync(db => db.Set<BusinessFormCatalogItem>().Where(item => item.CatalogId == catalogId)
            .Select(item => item.Id).SingleAsync(Ct));
        using var created = await manager.PostAsJsonAsync("/api/forms/person-attributes", new
        {
            key = "deleted_zone_" + suffix, name = new { es = "Zona", en = "Zone" }, type = "Catalog", sourceCatalogId = catalogId,
        }, Ct);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var attribute = await created.ReadJsonAsync();
        var attributeId = attribute.GetProperty("id").GetGuid();
        var key = attributeId.ToString("D");
        var (visible, deleted) = await factory.InTransactionAsync(async services =>
        {
            var users = services.GetRequiredService<IUserRepository>();
            var first = await users.CreateAsync(Email.Create(TestEmails.Unique("person-data-visible")).Value, null, false, "Persona visible " + suffix, "es", Ct);
            var second = await users.CreateAsync(Email.Create(TestEmails.Unique("person-data-deleted")).Value, null, false, "Persona borrada " + suffix, "es", Ct);
            return (first.Id, second.Id);
        });
        foreach (var userId in new[] { visible, deleted })
        {
            using var saved = await manager.PutAsJsonAsync($"/api/forms/person-data/{userId}", new
            {
                expectedRevision = (long?)null, values = new Dictionary<string, string?> { [key] = itemId.ToString("D") },
            }, Ct);
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        }
        await factory.InTransactionAsync(services => services.GetRequiredService<IUserRepository>().DeleteAsync(deleted, Ct));
        var toText = new
        {
            expectedRevision = 1, name = new { es = "Zona", en = "Zone" }, type = "Text", sourceCatalogId = (Guid?)null,
            position = attribute.GetProperty("position").GetInt32(), isActive = true,
        };

        using var visibleAndDeleted = await manager.PutAsJsonAsync($"/api/forms/person-attributes/{attributeId}", toText, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, visibleAndDeleted.StatusCode);
        Assert.Equal(1, (await visibleAndDeleted.ReadJsonAsync()).GetProperty("count").GetInt32());

        using var cleared = await manager.PutAsJsonAsync($"/api/forms/person-data/{visible}", new
        {
            expectedRevision = 1, values = new Dictionary<string, string?> { [key] = null },
        }, Ct);
        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);

        using var onlyDeleted = await manager.PutAsJsonAsync($"/api/forms/person-attributes/{attributeId}", toText, Ct);

        Assert.Equal(HttpStatusCode.OK, onlyDeleted.StatusCode);
        Assert.Equal("Text", (await onlyDeleted.ReadJsonAsync()).GetProperty("type").GetString());
        var stored = await factory.ExecuteDbContextAsync(db => db.Set<BusinessFormPersonData>().Where(row => row.UserId == deleted)
            .Select(row => new { row.Revision, row.ValuesJson }).SingleAsync(Ct));
        Assert.Equal(2, stored.Revision);
        Assert.False(JsonDocument.Parse(stored.ValuesJson).RootElement.TryGetProperty(key, out _));
    }

    [Fact]
    public async Task The_people_table_counts_matching_people_without_each_active_attribute()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        using var manager = await OperatorAsync(BusinessFormsPermissions.CatalogsRead, BusinessFormsPermissions.CatalogsManage,
            BusinessFormsPermissions.PersonDataManage, Permissions.Users.Read, Permissions.Users.Manage);
        async Task<JsonElement> CreateAsync(string key, Guid? sourceCatalogId = null)
        {
            using var created = await manager.PostAsJsonAsync("/api/forms/person-attributes", new
            {
                key = key + "_" + suffix, name = new { es = "Dato", en = "Attribute" }, type = sourceCatalogId is null ? "Text" : "Catalog", sourceCatalogId,
            }, Ct);
            Assert.Equal(HttpStatusCode.OK, created.StatusCode);
            return await created.ReadJsonAsync();
        }
        async Task<(Guid CatalogId, Guid ItemId)> CatalogAsync(string name)
        {
            using var created = await manager.PostAsJsonAsync("/api/forms/catalogs", new
            {
                name = new { es = name + " " + suffix, en = name + " " + suffix }, description = new { es = "Opciones", en = "Options" },
                items = new[] { Item("only", "ONLY", "Única", "Only", true) },
            }, Ct);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var catalogId = (await created.ReadJsonAsync()).GetProperty("catalog").GetProperty("id").GetGuid();
            return (catalogId, await factory.ExecuteDbContextAsync(db => db.Set<BusinessFormCatalogItem>()
                .Where(item => item.CatalogId == catalogId).Select(item => item.Id).SingleAsync(Ct)));
        }
        var zone = (await CreateAsync("missing_zone")).GetProperty("id").GetGuid();
        var branch = (await CreateAsync("missing_branch")).GetProperty("id").GetGuid();
        var areas = await CatalogAsync("Áreas faltantes");
        var regions = await CatalogAsync("Regiones faltantes");
        var area = (await CreateAsync("missing_area", areas.CatalogId)).GetProperty("id").GetGuid();
        var retired = await CreateAsync("missing_retired");
        using var deactivated = await manager.PutAsJsonAsync($"/api/forms/person-attributes/{retired.GetProperty("id").GetGuid()}", new
        {
            expectedRevision = 1, name = new { es = "Dato", en = "Attribute" }, type = "Text", sourceCatalogId = (Guid?)null,
            position = retired.GetProperty("position").GetInt32(), isActive = false,
        }, Ct);
        Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);
        var prefix = "Faltantes " + suffix;
        // Carla matches the search without values; the deleted account and the person outside the search are not counted.
        // Dario and Eva keep an area that is not an option of its source (one of another catalog and a text from an earlier Text type),
        // which the table and the send treat as missing: they count without it.
        var (complete, zoneOnly, deleted, otherCatalog, earlierText) = await factory.InTransactionAsync(async services =>
        {
            var users = services.GetRequiredService<IUserRepository>();
            async Task<Guid> PersonAsync(string name) =>
                (await users.CreateAsync(Email.Create(TestEmails.Unique("person-data-missing")).Value, null, false, name, "es", Ct)).Id;
            var people = (await PersonAsync(prefix + " Ana"), await PersonAsync(prefix + " Beto"), await PersonAsync(prefix + " Borrada"),
                await PersonAsync(prefix + " Dario"), await PersonAsync(prefix + " Eva"));
            await PersonAsync(prefix + " Carla");
            await PersonAsync("Otra persona " + suffix);
            return people;
        });
        async Task<long> SaveAsync(Guid userId, long? revision, Dictionary<string, string?> values)
        {
            using var saved = await manager.PutAsJsonAsync($"/api/forms/person-data/{userId}", new { expectedRevision = revision, values }, Ct);
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            return (await saved.ReadJsonAsync()).GetProperty("revision").GetInt64();
        }
        await SaveAsync(complete, null, new() { [zone.ToString("D")] = "Sur", [branch.ToString("D")] = "Centro", [area.ToString("D")] = areas.ItemId.ToString("D") });
        var zoneOnlyRevision = await SaveAsync(zoneOnly, null, new() { [zone.ToString("D")] = "Norte", [branch.ToString("D")] = "Oeste" });
        await SaveAsync(zoneOnly, zoneOnlyRevision, new() { [branch.ToString("D")] = null });
        string Stored(string areaValue) => JsonSerializer.Serialize(new Dictionary<string, string>
        { [zone.ToString("D")] = "Este", [branch.ToString("D")] = "Norte", [area.ToString("D")] = areaValue });
        await factory.ExecuteDbContextAsync(async db =>
        {
            db.AddRange(BusinessFormPersonData.Create(otherCatalog, Stored(regions.ItemId.ToString("D"))), BusinessFormPersonData.Create(earlierText, Stored("Centro")));
            await db.SaveChangesAsync(Ct);
        });
        await factory.InTransactionAsync(services => services.GetRequiredService<IUserRepository>().DeleteAsync(deleted, Ct));

        using var people = await manager.GetAsync("/api/forms/person-data?page=1&pageSize=1&search=" + Uri.EscapeDataString(prefix), Ct);

        Assert.Equal(HttpStatusCode.OK, people.StatusCode);
        var json = await people.ReadJsonAsync();
        Assert.Equal(5, json.GetProperty("totalCount").GetInt32());
        Assert.Single(json.GetProperty("items").EnumerateArray());
        var missing = json.GetProperty("missing").EnumerateArray()
            .ToDictionary(row => row.GetProperty("attributeId").GetGuid(), row => row.GetProperty("count").GetInt32());
        Assert.Equal(1, missing[zone]);
        Assert.Equal(2, missing[branch]);
        Assert.Equal(4, missing[area]);
        Assert.DoesNotContain(retired.GetProperty("id").GetGuid(), missing.Keys);

        await factory.ExecuteDbContextAsync(async db =>
        {
            var definition = BusinessFormDefinition.Create();
            var schema = $$$"""
                {"format":1,"fields":[{"fieldId":"{{{Guid.NewGuid():D}}}","type":"choice","label":{"es":"Zona"},
                  "source":{"catalog":"{{{areas.CatalogId:D}}}","match":[{"personAttributeId":"{{{zone:D}}}"}]}}]}
                """;
            Assert.True(definition.SetDraft(1, "Datos " + suffix, $$"""{"es":"Datos {{suffix}}"}""",
                "P" + suffix.ToUpperInvariant(), "es", """{"es":"Enviar"}""", schema, 1, creating: true).IsSuccess);
            db.Add(definition);
            await db.SaveChangesAsync(Ct);
        });
        using var summary = await manager.GetAsync("/api/forms/person-data/missing?search=" + Uri.EscapeDataString(prefix), Ct);
        Assert.Equal(HttpStatusCode.OK, summary.StatusCode);
        var counts = (await summary.ReadJsonAsync()).EnumerateArray()
            .ToDictionary(row => row.GetProperty("attributeId").GetGuid(), row => row.GetProperty("count").GetInt32());
        Assert.Equal(1, counts[zone]);
        Assert.DoesNotContain(branch, counts.Keys);
        Assert.DoesNotContain(area, counts.Keys);
    }

    // OT1-C: the people table sorts by the text of an attribute, with the people without it last also in a DESC and then by name; an
    // attribute sort without its id is a bad request.
    [Fact]
    public async Task The_people_table_sorts_by_an_attribute_with_people_without_it_last()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        using var manager = await OperatorAsync(BusinessFormsPermissions.PersonDataManage, Permissions.Users.Read, Permissions.Users.Manage);
        using var created = await manager.PostAsJsonAsync("/api/forms/person-attributes", new
        {
            key = "sorted_zone_" + suffix, name = new { es = "Zona", en = "Zone" }, type = "Text", sourceCatalogId = (Guid?)null,
        }, Ct);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var zone = (await created.ReadJsonAsync()).GetProperty("id").GetGuid();
        var prefix = "Orden " + suffix;
        var (ana, beto, carla) = await factory.InTransactionAsync(async services =>
        {
            var users = services.GetRequiredService<IUserRepository>();
            async Task<Guid> PersonAsync(string name) =>
                (await users.CreateAsync(Email.Create(TestEmails.Unique("person-data-sort")).Value, null, false, name, "es", Ct)).Id;
            return (await PersonAsync(prefix + " Ana"), await PersonAsync(prefix + " Beto"), await PersonAsync(prefix + " Carla"));
        });
        foreach (var (person, value) in new[] { (ana, "Norte"), (carla, "Sur") })
        {
            using var saved = await manager.PutAsJsonAsync($"/api/forms/person-data/{person}",
                new { expectedRevision = (long?)null, values = new Dictionary<string, string?> { [zone.ToString("D")] = value } }, Ct);
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        }
        async Task<Guid[]> PeopleAsync(string sort)
        {
            using var people = await manager.GetAsync($"/api/forms/person-data?sort={sort}&sortAttributeId={zone}&search={Uri.EscapeDataString(prefix)}", Ct);
            Assert.Equal(HttpStatusCode.OK, people.StatusCode);
            return [.. (await people.ReadJsonAsync()).GetProperty("items").EnumerateArray().Select(item => item.GetProperty("userId").GetGuid())];
        }

        Assert.Equal([carla, ana, beto], await PeopleAsync("-attribute"));
        Assert.Equal([ana, carla, beto], await PeopleAsync("attribute"));
        using var missing = await manager.GetAsync("/api/forms/person-data?sort=attribute", Ct);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
    }

    [Fact]
    public async Task Person_data_routes_require_authentication_and_dedicated_permissions_without_granting_user_read_access()
    {
        var id = Guid.CreateVersion7();
        using var anonymous = factory.CreateClient();
        foreach (var route in new[] { "/api/forms/person-attributes", $"/api/forms/person-attributes/{id}/options", "/api/forms/person-data", $"/api/forms/person-data/{id}" })
        {
            using var response = await anonymous.GetAsync(route, Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
        using var manager = await OperatorAsync(BusinessFormsPermissions.PersonDataManage);
        using var list = await manager.GetAsync("/api/forms/person-attributes", Ct);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        using var individual = await manager.GetAsync($"/api/forms/person-data/{id}", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, individual.StatusCode);
        using var usersOnly = await OperatorAsync(Permissions.Users.Read);
        using var attributes = await usersOnly.GetAsync("/api/forms/person-attributes", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, attributes.StatusCode);
    }

    private async Task<HttpClient> OperatorAsync(params string[] permissions)
    {
        var actor = await factory.InTransactionAsync(async services =>
        {
            var roles = services.GetRequiredService<IRoleRepository>();
            var roleName = "person-data-operator-" + Guid.NewGuid().ToString("N");
            await roles.CreateAsync(roleName, null, permissions, Ct);
            var users = services.GetRequiredService<IUserRepository>();
            var user = await users.CreateAsync(Email.Create(TestEmails.Unique("person-data-operator")).Value,
                null, false, "Operador E2", "es", Ct);
            await users.SetRolesAsync(user.Id, [roleName], Ct);
            return user.Id;
        });
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, actor.ToString());
        return client;
    }

    private static object Item(string localId, string code, string es, string en, bool active) => new
    {
        localId, code, text = new { es, en }, detail = (object?)null, isActive = active,
    };
}
