using System.Globalization;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.BusinessForms.Services;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.BusinessForms;

namespace ArquitecturaBase.Application.UnitTests.Modules.BusinessForms;

public sealed class FormConditionChoiceCapacityTests
{
    [Theory]
    [InlineData(250)]
    [InlineData(501)]
    [InlineData(10000)]
    public async Task Conditions_read_saved_labels_and_page_manual_options(int count)
    {
        var fixture = new FormRuleFixture();
        var catalogId = Guid.NewGuid();
        var labels = new Dictionary<string, string> { ["es"] = "Local", ["en"] = "Site" };
        var first = new CanonicalFormField(Guid.NewGuid(), "first", "choice", labels,
            null, false, null, null, new(catalogId));
        var second = first with { FieldId = Guid.NewGuid(), Key = "second" };
        fixture.Catalogs[catalogId] = new(catalogId, "own-catalog", "{}", "{}", "es", "Manual",
            1, true, default, null, null, null, count);
        var items = Enumerable.Range(1, count).Select(index =>
        {
            var number = index.ToString(CultureInfo.InvariantCulture);
            return new FormCatalogItemResponse(Guid.NewGuid(), "CODE-" + number,
                new Dictionary<string, string?> { ["es"] = "Opción " + number, ["en"] = "Option " + number },
                new Dictionary<string, string?>(), index, index % 2 == 0, null, new Dictionary<string, string>(),
                new Dictionary<string, IReadOnlyDictionary<string, string>>());
        }).ToArray();
        fixture.ManualItems[catalogId] = items;
        var policy = new FormConditionChoicePolicy(fixture, fixture);
        var actor = fixture.User.UserId!.Value;
        var ct = TestContext.Current.CancellationToken;

        var saved = await policy.ReadAsync(actor, [first, second],
            [new(first.FieldId, "in", [items[^1].Id.ToString("D")]), new(second.FieldId, "in", [items[0].Id.ToString("D")])], "en", ct);
        var page = await policy.ListOptionsAsync(actor, first.FieldId, [first, second],
            new() { Page = 2, PageSize = 20, DisplayCulture = "en" }, ct);

        Assert.Equal(items[^1].Text["en"], Assert.Single(saved[first.FieldId]).Label);
        Assert.Equal(items[0].Text["en"], Assert.Single(saved[second.FieldId]).Label);
        Assert.True(page.IsSuccess);
        Assert.Equal(count, page.Value.TotalCount);
        Assert.Equal(items.Skip(20).Take(20).Select(item => item.Id), page.Value.Items.Select(item => item.Id));
        Assert.Equal(0, fixture.ManualAllItemReads);
        Assert.Equal(1, fixture.ManualPageReads);
        Assert.Equal(0, fixture.UnitOfWork.Transactions);
    }
}
