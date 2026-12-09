using System.Text.Json;
using System.Globalization;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.BusinessForms.Services;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.BusinessForms;
using ArquitecturaBase.Domain.Modules.BusinessForms;

namespace ArquitecturaBase.Application.UnitTests.Modules.BusinessForms;

public sealed class FormCatalogPublicationMatchTests : IDisposable
{
    private readonly CultureInfo previousCulture = CultureInfo.CurrentUICulture;
    public FormCatalogPublicationMatchTests() => CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("es");
    public void Dispose() => CultureInfo.CurrentUICulture = previousCulture;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("missing")]
    [InlineData("inactive")]
    [InlineData("data")]
    public async Task A_match_requires_an_active_filter_field_and_keeps_the_question_identity_and_path(string problem)
    {
        var f = new FormPublicationMultipleCatalogFixture();
        var field = Field("integer") with { Role = problem == "data" ? "data" : "filter", IsActive = problem != "inactive" };
        f.Fields = problem == "missing" ? [] : [field];
        var question = f.Field() with { Source = new(f.CatalogId, [new(field.Id, "3")]) };
        var result = await f.Guard.InspectCatalogsAsync([question], Ct);
        var issue = Assert.Single(result.Issues);
        Assert.Equal(FormPublicationErrors.MatchInvalid.Code, issue.Code);
        Assert.Equal(question.FieldId, issue.FieldId);
        Assert.Equal("draft.fields[0].source.match", issue.Path);
        Assert.Empty(result.Warnings);
        Assert.Empty(f.MaximumReads);
    }

    [Fact]
    public async Task A_person_match_cannot_compare_options_from_different_source_catalogs()
    {
        var f = new FormPublicationMultipleCatalogFixture();
        var field = Field("catalog", Guid.CreateVersion7());
        f.Fields = [field];
        var attribute = Attribute(Guid.CreateVersion7());
        f.People.Attributes.Add(attribute);
        var question = f.Field() with { Source = new(f.CatalogId, [new(field.Id, PersonAttributeId: attribute.Id)]) };
        var result = await f.Guard.InspectCatalogsAsync([question], Ct);
        Assert.Equal(FormPublicationErrors.MatchSourceMismatch.Code, Assert.Single(result.Issues).Code);
        Assert.Empty(f.MaximumReads);
    }

    [Fact]
    public async Task Per_recipient_maximum_and_people_without_data_are_advisory_and_do_not_use_the_unfiltered_count()
    {
        var f = new FormPublicationMultipleCatalogFixture { ActiveItems = 1200 };
        var source = Guid.CreateVersion7();
        var zone = Field("catalog", source);
        var quantity = Field("integer");
        f.Fields = [zone, quantity];
        var attribute = Attribute(source);
        f.People.Attributes.Add(attribute);
        var south = Guid.CreateVersion7();
        f.Sources[source] = [new(south, source, "S", "Zona Sur", "South zone", null, null, 0, true)];
        f.Maximum = new(21, FormDraftPolicy.Serialize(new Dictionary<string, string> { [zone.Id.ToString("D")] = south.ToString("D") }));
        f.People.Missing = new(7, ["Ana", "Berta", "Clara", "Dora", "Eva", "Flora", "Gema"]);
        var question = f.Field() with { Source = new(f.CatalogId, [new(zone.Id, PersonAttributeId: attribute.Id), new(quantity.Id, "0")]) };
        var result = await f.Guard.InspectCatalogsAsync([question], Ct);
        Assert.Empty(result.Issues);
        Assert.Equal(2, result.Warnings.Count);
        var maximum = result.Warnings.Single(warning => warning.Code == FormPublicationErrors.OptionsPerRecipientHigh.Code);
        Assert.Equal(20, maximum.Limit);
        Assert.Equal(21, maximum.Maximum);
        Assert.Equal("Zona Sur", maximum.MaximumLabel);
        var missing = result.Warnings.Single(warning => warning.Code == FormPublicationErrors.RecipientsWithoutData.Code);
        Assert.Equal(7, missing.Count);
        Assert.Equal(["Ana", "Berta", "Clara", "Dora", "Eva"], missing.People);
        Assert.All(result.Warnings, warning => Assert.Equal(question.FieldId, warning.FieldId));
        Assert.Empty(f.CountReads);
        var request = Assert.Single(f.MaximumReads);
        Assert.Equal([zone.Id], request.Fields);
        using var fixedJson = JsonDocument.Parse(request.Fixed!);
        Assert.Equal(0, fixedJson.RootElement.GetProperty(quantity.Id.ToString("D")).GetInt32());
        Assert.Equal([attribute.Id], Assert.Single(f.People.MissingReads));
        Assert.DoesNotContain("count", FormDraftPolicy.Serialize(maximum));
        Assert.DoesNotContain("maximum", FormDraftPolicy.Serialize(missing));
    }

    // LD1-A: with a question that chooses first by a field, WhatsApp's 200 apply to each value and to the list of values, not to
    // the total; the warning reports the largest of the two.
    [Theory]
    [InlineData(250, 3, 120, false)]
    [InlineData(250, 3, 230, true)]
    [InlineData(450, 230, 2, true)]
    public async Task A_question_that_chooses_first_warns_only_when_a_value_or_the_list_of_values_does_not_fit(int maximum, int groups, int largest, bool warns)
    {
        var f = new FormPublicationMultipleCatalogFixture { Maximum = new(maximum, "{}", groups, largest) };
        var filter = Field("text");
        var kind = Field("text") with { Role = "data" };
        f.Fields = [filter, kind];
        var question = f.Field("choice") with { Source = new(f.CatalogId, [new(filter.Id, "cold")], GroupBy: kind.Id) };

        var result = await f.Guard.InspectCatalogsAsync([question], Ct);

        Assert.Empty(result.Issues);
        var warning = result.Warnings.SingleOrDefault(value => value.Code == FormPublicationErrors.OptionsPerRecipientHigh.Code);
        Assert.Equal(warns, warning is not null);
        if (warning is not null) Assert.Equal((200, Math.Max(groups, largest)), (warning.Limit, warning.Maximum));
        Assert.Equal(kind.Id, Assert.Single(f.MaximumReads).GroupBy);
    }

    [Fact]
    public async Task A_fixed_filter_that_leaves_more_than_twenty_options_blocks_a_multiple_choice_without_person_filters()
    {
        var f = new FormPublicationMultipleCatalogFixture { ActiveItems = 1200, Maximum = new(21, "{}") };
        var field = Field("text");
        f.Fields = [field];
        var question = f.Field() with { Source = new(f.CatalogId, [new(field.Id, "cold")]) };
        var inspected = await f.Guard.InspectCatalogsAsync([question], Ct);
        var validated = await f.Guard.ValidateCatalogsAsync([question], Ct);
        foreach (var issue in new[] { Assert.Single(inspected.Issues), Assert.Single(validated) })
        {
            Assert.Equal(FormPublicationErrors.CatalogTooLargeForMultiple.Code, issue.Code);
            Assert.Equal("draft.fields[0].source.catalog", issue.Path);
            Assert.Equal(question.FieldId, issue.FieldId);
        }
        Assert.Empty(inspected.Warnings);
        Assert.Empty(f.CountReads);
        Assert.Empty(f.People.MissingReads);
    }

    [Fact]
    public async Task A_maximum_over_the_limit_stays_advisory_for_a_single_choice_or_with_person_filters()
    {
        var f = new FormPublicationMultipleCatalogFixture { ActiveItems = 1200, Maximum = new(201, "{}") };
        var kind = Field("text");
        f.Fields = [kind];
        var single = f.Field("choice") with { Source = new(f.CatalogId, [new(kind.Id, "cold")]) };
        Assert.Empty(await f.Guard.ValidateCatalogsAsync([single], Ct));
        Assert.Empty(f.MaximumReads);
        var inspected = await f.Guard.InspectCatalogsAsync([single], Ct);
        Assert.Empty(inspected.Issues);
        Assert.Equal(201, Assert.Single(inspected.Warnings).Maximum);

        var source = Guid.CreateVersion7();
        var zone = Field("catalog", source);
        f.Fields = [zone, kind];
        f.Maximum = new(21, "{}");
        var attribute = Attribute(source);
        f.People.Attributes.Add(attribute);
        var multiple = f.Field() with { Source = new(f.CatalogId, [new(zone.Id, PersonAttributeId: attribute.Id), new(kind.Id, "cold")]) };
        Assert.Empty(await f.Guard.ValidateCatalogsAsync([multiple], Ct));
        var perRecipient = await f.Guard.InspectCatalogsAsync([multiple], Ct);
        Assert.Empty(perRecipient.Issues);
        Assert.Equal(21, perRecipient.Warnings.Single(warning => warning.Code == FormPublicationErrors.OptionsPerRecipientHigh.Code).Maximum);
        Assert.Empty(f.CountReads);
    }

    // NI3-B (2026-11-03): like the question editor, the maximum warns only when it does not fit or nobody sees an option.
    [Theory]
    [InlineData("choice", 200, false)]
    [InlineData("choice", 4, false)]
    [InlineData("choice", 0, true)]
    [InlineData("choice", 201, true)]
    [InlineData("multiChoice", 20, false)]
    [InlineData("multiChoice", 0, true)]
    public async Task The_maximum_per_recipient_warns_only_when_it_does_not_fit_or_nobody_sees_an_option(string type, int maximum, bool warns)
    {
        var f = new FormPublicationMultipleCatalogFixture { ActiveItems = 1200, Maximum = new(maximum, "{}") };
        var kind = Field("text");
        f.Fields = [kind];
        var question = f.Field(type) with { Source = new(f.CatalogId, [new(kind.Id, "cold")]) };
        var inspected = await f.Guard.InspectCatalogsAsync([question], Ct);
        Assert.Empty(inspected.Issues);
        Assert.Equal(warns, inspected.Warnings.Any(warning => warning.Code == FormPublicationErrors.OptionsPerRecipientHigh.Code));
        Assert.Single(f.MaximumReads);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("foreign")]
    [InlineData("inactive")]
    public async Task A_fixed_catalog_value_must_be_an_active_option_of_the_field_source(string problem)
    {
        var f = new FormPublicationMultipleCatalogFixture();
        var source = Guid.CreateVersion7();
        var other = Guid.CreateVersion7();
        var zone = Field("catalog", source);
        f.Fields = [zone];
        var south = new FormCatalogStoredItemRow(Guid.CreateVersion7(), source, "S", "Zona Sur", null, null, null, 0, true);
        var north = new FormCatalogStoredItemRow(Guid.CreateVersion7(), other, "N", "Zona Norte", null, null, null, 0, true);
        f.Sources[source] = [problem == "inactive" ? south with { IsActive = false } : south];
        f.Sources[other] = [north];
        var value = problem switch { "missing" => Guid.CreateVersion7(), "foreign" => north.Id, _ => south.Id };
        var question = f.Field() with { Source = new(f.CatalogId, [new(zone.Id, value.ToString("D"))]) };
        var inspected = await f.Guard.InspectCatalogsAsync([question], Ct);
        var validated = await f.Guard.ValidateCatalogsAsync([question], Ct);
        foreach (var issue in new[] { Assert.Single(inspected.Issues), Assert.Single(validated) })
        {
            Assert.Equal(FormPublicationErrors.MatchValueUnavailable.Code, issue.Code);
            Assert.Equal("draft.fields[0].source.match", issue.Path);
            Assert.Equal(question.FieldId, issue.FieldId);
        }
        Assert.Empty(inspected.Warnings);
        Assert.Empty(f.MaximumReads);
    }

    [Fact]
    public async Task A_fixed_catalog_value_that_is_an_active_source_option_publishes()
    {
        var f = new FormPublicationMultipleCatalogFixture { Maximum = new(3, "{}") };
        var source = Guid.CreateVersion7();
        var zone = Field("catalog", source);
        f.Fields = [zone];
        var south = new FormCatalogStoredItemRow(Guid.CreateVersion7(), source, "S", "Zona Sur", null, null, null, 0, true);
        f.Sources[source] = [south];
        var question = f.Field() with { Source = new(f.CatalogId, [new(zone.Id, south.Id.ToString("D"))]) };
        Assert.Empty(await f.Guard.ValidateCatalogsAsync([question], Ct));
        Assert.Empty((await f.Guard.InspectCatalogsAsync([question], Ct)).Issues);
    }

    [Fact]
    public async Task Title_problems_identify_the_inherited_catalog_or_the_question_override()
    {
        var f = new FormPublicationMultipleCatalogFixture { Presentation = new(["text", "code"], []) };
        f.Items = [new(Guid.CreateVersion7(), f.CatalogId, "LONG", new string('x', 30), null, null, null, 0, true)];
        var inherited = f.Field("choice");
        var own = f.Field("choice") with { Source = new(f.CatalogId, Presentation: new(["text", "code"], [])) };
        var validOverride = f.Field("choice") with { Source = new(f.CatalogId, Presentation: new(["code"], [])) };
        var result = await f.Guard.InspectCatalogsAsync([inherited, own, validOverride], Ct);
        Assert.Equal([FormPublicationErrors.CatalogTitleTooLong.Code, FormPublicationErrors.QuestionTitleTooLong.Code], result.Issues.Select(issue => issue.Code));
        Assert.Equal([inherited.FieldId, own.FieldId], result.Issues.Select(issue => issue.FieldId));
        Assert.All(result.Issues, issue => Assert.Equal(30, issue.Limit));
        Assert.Empty(result.Warnings);
        Assert.Equal(0, f.FullItemReads);
        Assert.Equal(2, f.SummaryReads);
    }

    [Fact]
    public async Task Publication_checks_every_complete_form_culture_and_keeps_item_fallback_without_requiring_translations()
    {
        var f = new FormPublicationMultipleCatalogFixture { Presentation = new(["text", "code"], []) };
        f.Items = [new(Guid.CreateVersion7(), f.CatalogId, "LONG", "Corto", new string('x', 30), null, null, 0, true)];
        var result = await f.Guard.InspectCatalogsAsync([f.Field("choice")], Ct, ["es", "en"]);
        var issue = Assert.Single(result.Issues);
        Assert.Equal(FormPublicationErrors.CatalogTitleTooLong.Code, issue.Code);
        Assert.Equal("en", issue.Culture);
        f.Items = [f.Items[0] with { TextEn = null }];
        Assert.Empty((await f.Guard.InspectCatalogsAsync([f.Field("choice")], Ct, ["es", "en"])).Issues);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_description_over_three_hundred_or_an_empty_composed_title_cannot_be_published(bool emptyTitle)
    {
        var f = new FormPublicationMultipleCatalogFixture();
        var field = Field("text");
        f.Fields = [field];
        f.Presentation = emptyTitle ? new([field.Id.ToString("D")], []) : new(["text"], ["detail", "detail"]);
        f.Items = [new(Guid.CreateVersion7(), f.CatalogId, "ONE", "Option", null, new string('d', 300), null, 0, true)];
        var result = await f.Guard.InspectCatalogsAsync([f.Field("choice")], Ct);
        Assert.Equal(FormPublicationErrors.PresentationInvalid.Code, Assert.Single(result.Issues).Code);
    }

    [Fact]
    public async Task A_long_description_is_reported_only_when_the_title_fits_in_the_requested_language()
    {
        var f = new FormPublicationMultipleCatalogFixture { Presentation = new(["text"], ["detail", "detail"]) };
        var shortTitle = string.Concat(Enumerable.Repeat("😀", 15));
        f.Items = [new(Guid.CreateVersion7(), f.CatalogId, "ONE", shortTitle, shortTitle + "😀", new string('d', 160), null, 0, true)];
        var question = f.Field("choice");

        var channel = await f.Guard.InspectCatalogsAsync([question], Ct, ["es", "en"]);
        Assert.Collection(channel.Issues,
            issue => Assert.Equal((FormPublicationErrors.PresentationInvalid.Code, "es"), (issue.Code, issue.Culture)),
            issue => Assert.Equal((FormPublicationErrors.CatalogTitleTooLong.Code, "en"), (issue.Code, issue.Culture)));

        var app = await f.Guard.InspectCatalogsAsync([question], Ct, ["en"], forChannels: false);
        Assert.Empty(app.Issues);
        Assert.Equal(0, f.FullItemReads);
    }

    [Theory]
    [InlineData("choice")]
    [InlineData("multiChoice")]
    public async Task A_list_that_depends_on_another_answer_warns_that_whatsapp_cannot_send_it_and_publishes_anyway(string type)
    {
        var f = new FormPublicationMultipleCatalogFixture { ActiveItems = 1200 };
        var fields = Guid.CreateVersion7();
        var field = Field("catalog", fields);
        f.Fields = [field];
        var answer = f.Field("choice") with { Source = new(fields) };
        var lot = f.Field(type) with { Source = new(f.CatalogId, [new(field.Id, QuestionId: answer.FieldId)]) };
        var result = await f.Guard.InspectCatalogsAsync([answer, lot], Ct);
        Assert.Empty(result.Issues);
        var warning = Assert.Single(result.Warnings);
        Assert.Equal(FormPublicationErrors.DependsOnAnswer.Code, warning.Code);
        Assert.Equal(lot.FieldId, warning.FieldId);
        Assert.Equal("draft.fields[1].source.match", warning.Path);
        Assert.Empty(f.MaximumReads);
        Assert.Empty((await f.Guard.ValidateCatalogsAsync([answer, lot], Ct)));
    }

    [Theory]
    [InlineData("later")]
    [InlineData("multiple")]
    [InlineData("other-catalog")]
    public async Task A_filter_by_another_answer_blocks_unless_it_names_an_earlier_single_choice_of_the_field_source(string problem)
    {
        var f = new FormPublicationMultipleCatalogFixture();
        var fields = Guid.CreateVersion7();
        var field = Field("catalog", fields);
        f.Fields = [field];
        var answer = f.Field(problem == "multiple" ? "multiChoice" : "choice") with { Source = new(problem == "other-catalog" ? Guid.CreateVersion7() : fields) };
        var lot = f.Field("choice") with { Source = new(f.CatalogId, [new(field.Id, QuestionId: answer.FieldId)]) };
        CanonicalFormField[] questions = problem == "later" ? [lot, answer] : [answer, lot];
        var result = await f.Guard.InspectCatalogsAsync(questions, Ct);
        var issue = Assert.Single(result.Issues);
        Assert.Equal(FormPublicationErrors.MatchQuestionInvalid.Code, issue.Code);
        Assert.Equal(lot.FieldId, issue.FieldId);
        Assert.Equal($"draft.fields[{Array.IndexOf(questions, lot)}].source.match", issue.Path);
        Assert.Empty(result.Warnings);
        Assert.Equal(FormPublicationErrors.MatchQuestionInvalid.Code, Assert.Single(await f.Guard.ValidateCatalogsAsync(questions, Ct)).Code);
    }

    private static BusinessFormCatalogField Field(string type, Guid? source = null) => new(Guid.CreateVersion7(), "filter",
        new Dictionary<string, string> { ["es"] = "Filtro" }, type, source, false, false, null, null,
        type == "text" ? 300 : null, "filter", 0, true);
    private static FormPersonAttributeStoredRow Attribute(Guid source) => new(Guid.CreateVersion7(), "zone", "{\"es\":\"Zona\"}", "es", "Catalog", source, 0, true, 1, null);
}
