using System.Text.Json;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.BusinessForms.Services;
using ArquitecturaBase.Application.Modules.BusinessForms.Validation;
using ArquitecturaBase.Application.UnitTests.TestDoubles;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Auth;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Users;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.BusinessForms;
using ArquitecturaBase.Domain.Modules.BusinessForms;

namespace ArquitecturaBase.Application.UnitTests.Modules.BusinessForms;

// EC-7: a save whose fields keep every stored value valid reads only the options it changes and the source options they name.
public sealed class FormCatalogItemSaveScopeTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_save_that_keeps_its_fields_reads_only_the_options_it_changes_and_their_source_options()
    {
        var scenario = Scenario.WithZone();
        var edit = Edit(scenario.First, "Uno nuevo", new() { [scenario.ZoneKey] = scenario.Second.ToString("D") });

        var result = await scenario.SaveAsync(edit);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Code);
        Assert.Equal(0, scenario.Repository.FullReads);
        Assert.Equal(0, scenario.Reader.FullItemReads);
        Assert.Equal([scenario.First.Id], Assert.Single(scenario.Repository.ItemReads));
        Assert.Equal([scenario.Second], Assert.Single(scenario.Reader.SourceItemReads));
        Assert.Equal(scenario.Second.ToString("D"), FormCatalogFieldPolicy.ReadValues(scenario.First.FieldValuesJson)[scenario.ZoneKey].GetString());
        Assert.Equal("Uno nuevo", scenario.First.TextEs);
        Assert.Equal(3, result.Value.Catalog.ItemsCount);
    }

    [Fact]
    public async Task A_changed_value_still_needs_an_active_option_of_its_source()
    {
        var scenario = Scenario.WithZone();
        var edit = Edit(scenario.First, "Uno", new() { [scenario.ZoneKey] = scenario.Inactive.ToString("D") });

        var result = await scenario.SaveAsync(edit);

        Assert.Equal("Forms.Catalog.FieldValueInvalid", result.Error.Code);
        Assert.Equal(["items[0].fields." + scenario.ZoneKey], ErrorPaths(result.Error));
        Assert.Equal(0, scenario.Repository.FullReads);
        Assert.Equal(0, scenario.Reader.FullItemReads);
    }

    [Fact]
    public async Task A_kept_value_may_still_name_an_option_its_source_deactivated_later()
    {
        var scenario = Scenario.WithZone();
        // The second option keeps the deactivated source option; changing only its text does not revalidate it as a new choice.
        var result = await scenario.SaveAsync(Edit(scenario.Kept, "Dos nuevo"));

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Code);
        Assert.Equal([scenario.Inactive], Assert.Single(scenario.Reader.SourceItemReads));
        Assert.Equal(0, scenario.Repository.FullReads);
    }

    [Fact]
    public async Task A_unique_value_repeated_by_an_earlier_option_is_reported_on_the_changed_option()
    {
        var scenario = Scenario.WithUniqueTax();
        var result = await scenario.SaveAsync(Edit(scenario.Third, "Tres", new() { [scenario.TaxKey] = "A" }));

        Assert.Equal("Forms.Catalog.FieldValueDuplicate", result.Error.Code);
        Assert.Contains("items[0].fields." + scenario.TaxKey, ErrorPaths(result.Error));
        Assert.Equal(0, scenario.Repository.FullReads);
    }

    [Fact]
    public async Task A_unique_value_repeated_by_a_later_option_is_reported_on_the_field_as_when_reading_them_all()
    {
        var scenario = Scenario.WithUniqueTax();
        var result = await scenario.SaveAsync(Edit(scenario.First, "Uno", new() { [scenario.TaxKey] = "C" }));

        Assert.Equal("Forms.Catalog.FieldValueDuplicate", result.Error.Code);
        Assert.Contains("fields[0].unique", ErrorPaths(result.Error));
        Assert.Equal(0, scenario.Repository.FullReads);
    }

    [Fact]
    public async Task A_new_option_cannot_take_a_code_another_option_holds_in_any_case()
    {
        var scenario = Scenario.WithUniqueTax();
        var added = new FormCatalogManualItemSaveRequest("new", null, "one", Texts("Otro"), null, true);

        var result = await scenario.SaveAsync(added);

        Assert.Equal("Forms.Catalog.DuplicateItemCode", result.Error.Code);
        Assert.Contains("items[0].code", ErrorPaths(result.Error));
        Assert.Equal(0, scenario.Repository.FullReads);
    }

    [Fact]
    public async Task A_new_option_goes_after_the_last_one_without_reading_the_catalog()
    {
        var scenario = Scenario.WithUniqueTax();
        var added = new FormCatalogManualItemSaveRequest("new", null, "FOUR", Texts("Cuatro"), null, true,
            Fields: new Dictionary<string, string?> { [scenario.TaxKey] = "D" });

        var result = await scenario.SaveAsync(added);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Code);
        var created = Assert.Single(scenario.Repository.Items, item => item.Id == result.Value.ItemIdentityMap["new"]);
        Assert.Equal(4, created.Position);
        Assert.Equal(4, result.Value.Catalog.ItemsCount);
        Assert.Equal(0, scenario.Repository.FullReads);
    }

    [Fact]
    public async Task A_field_change_that_revalidates_stored_values_still_reads_every_option()
    {
        var scenario = Scenario.WithUniqueTax();
        var result = await scenario.SaveAsync(scenario.TaxField with { Required = true }, Edit(scenario.First, "Uno"));

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Code);
        Assert.Equal(1, scenario.Repository.FullReads);
    }

    private static IReadOnlyList<string> ErrorPaths(ArquitecturaBase.Domain.Results.Error error) =>
        error is ArquitecturaBase.Domain.Results.ValidationError validation ? [.. validation.Errors.Keys] : [];

    private static FormCatalogManualItemSaveRequest Edit(BusinessFormCatalogItem item, string text, Dictionary<string, string?>? fields = null) =>
        new("item", item.Id, item.Code, Texts(text), null, item.IsActive, Fields: fields);

    private static Dictionary<string, string?> Texts(string text) => new() { ["es"] = text };

    private sealed class Scenario
    {
        private Scenario(BusinessFormCatalog catalog, IReadOnlyList<BusinessFormCatalogField> fields, FormCatalogFieldReader reader, FormCatalogCapacityRepository repository)
        {
            Catalog = catalog;
            Fields = fields;
            Reader = reader;
            Repository = repository;
        }

        public BusinessFormCatalog Catalog { get; }
        public IReadOnlyList<BusinessFormCatalogField> Fields { get; }
        public FormCatalogFieldReader Reader { get; }
        public FormCatalogCapacityRepository Repository { get; }
        public BusinessFormCatalogItem First => Repository.Items[0];
        public BusinessFormCatalogItem Kept => Repository.Items[1];
        public BusinessFormCatalogItem Third => Repository.Items[2];
        public Guid Second { get; private init; }
        public Guid Inactive { get; private init; }
        public string ZoneKey => Fields[0].Id.ToString("D");
        public string TaxKey => Fields[0].Id.ToString("D");
        public FormCatalogFieldSaveRequest TaxField => Request(Fields[0]);

        // A catalog whose «zone» takes its options from another catalog: the first option names the first source option, the
        // second a source option deactivated later, the third none.
        public static Scenario WithZone()
        {
            var source = Manual();
            var (first, second, inactive) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
            var reader = new FormCatalogFieldReader();
            reader.Catalogs[source.Id] = Row(source);
            reader.Items[source.Id] =
            [
                new(first, source.Id, "N", "Norte", null, null, null, 1, true),
                new(second, source.Id, "S", "Sur", null, null, null, 2, true),
                new(inactive, source.Id, "O", "Oeste", null, null, null, 3, false),
            ];
            var zone = new BusinessFormCatalogField(Guid.CreateVersion7(), "zone", new Dictionary<string, string> { ["es"] = "Zona" }, "catalog", source.Id,
                false, false, null, null, null, "data", 0, true);
            var catalog = Manual();
            Assert.True(catalog.SetFields([zone], null).IsSuccess);
            reader.Catalogs[catalog.Id] = Row(catalog);
            var key = zone.Id.ToString("D");
            var items = new[]
            {
                Item(catalog, "ONE", "Uno", 1, new() { [key] = first.ToString("D") }),
                Item(catalog, "TWO", "Dos", 2, new() { [key] = inactive.ToString("D") }),
                Item(catalog, "THREE", "Tres", 3, []),
            };
            return new(catalog, [zone], reader, new FormCatalogCapacityRepository(catalog, items)) { Second = second, Inactive = inactive };
        }

        // A catalog with a unique «tax» text: A, B and C in the first three positions.
        public static Scenario WithUniqueTax()
        {
            var tax = new BusinessFormCatalogField(Guid.CreateVersion7(), "tax", new Dictionary<string, string> { ["es"] = "CUIT" }, "text", null,
                false, true, null, null, 300, "data", 0, true);
            var catalog = Manual();
            Assert.True(catalog.SetFields([tax], null).IsSuccess);
            var reader = new FormCatalogFieldReader();
            reader.Catalogs[catalog.Id] = Row(catalog);
            var key = tax.Id.ToString("D");
            var items = new[]
            {
                Item(catalog, "ONE", "Uno", 1, new() { [key] = "A" }),
                Item(catalog, "TWO", "Dos", 2, new() { [key] = "B" }),
                Item(catalog, "THREE", "Tres", 3, new() { [key] = "C" }),
            };
            return new(catalog, [tax], reader, new FormCatalogCapacityRepository(catalog, items));
        }

        public Task<ArquitecturaBase.Domain.Results.Result<FormCatalogSaveResponse>> SaveAsync(params FormCatalogManualItemSaveRequest[] items) =>
            SaveAsync(null, items);

        public Task<ArquitecturaBase.Domain.Results.Result<FormCatalogSaveResponse>> SaveAsync(FormCatalogFieldSaveRequest? field,
            params FormCatalogManualItemSaveRequest[] items) =>
            Service().UpdateManualAsync(Catalog.Id, new(Catalog.Revision, Name(), Name(), items,
                Fields: [field ?? Request(Fields[0])]), Ct);

        private FormCatalogService Service()
        {
            var actor = Guid.NewGuid();
            var permissions = new FakePermissionService();
            permissions.Permissions[actor] = [BusinessFormsPermissions.CatalogsRead, BusinessFormsPermissions.CatalogsManage];
            return new(Repository, Reader, new FakeUnitOfWork(), RequestValidators.For(new UpdateManualCatalogRequestValidator()),
                new FormCatalogAccessGuard(new FakeCurrentUser { UserId = actor }, permissions, new InMemoryUserAccounts { UnknownAccountsAreActive = true }),
                null!, new(Repository), new(Reader));
        }

        private static BusinessFormCatalogItem Item(BusinessFormCatalog catalog, string code, string text, int position, Dictionary<string, string> values)
        {
            var item = catalog.AddManualItem(code, text, null, null, null, position).Value;
            Assert.True(catalog.SetManualItemFields(item, JsonSerializer.Serialize(values, JsonSerializerOptions.Web)).IsSuccess);
            return item;
        }

        private static FormCatalogFieldSaveRequest Request(BusinessFormCatalogField field) => new(null, field.Id, field.Key,
            field.Name.ToDictionary(pair => pair.Key, pair => (string?)pair.Value), field.Type, field.SourceCatalogId, field.Required, field.Unique,
            field.Min, field.Max, field.MaxLength, field.Role, field.Position, field.IsActive);

        private static BusinessFormCatalog Manual() =>
            BusinessFormCatalog.CreateManual("es", new Dictionary<string, string> { ["es"] = "Catálogo" }, new Dictionary<string, string> { ["es"] = "Descripción" });

        private static Dictionary<string, string?> Name() => new() { ["es"] = "Catálogo" };

        private static FormCatalogStoredRow Row(BusinessFormCatalog catalog) => new(catalog.Id, catalog.Key, catalog.NameJson, catalog.DescriptionJson,
            catalog.OriginalCulture, "Manual", catalog.Revision, true, catalog.CreatedAtUtc, null, null, null, 0, FieldsJson: catalog.FieldsJson,
            PresentationJson: catalog.PresentationJson);
    }
}
