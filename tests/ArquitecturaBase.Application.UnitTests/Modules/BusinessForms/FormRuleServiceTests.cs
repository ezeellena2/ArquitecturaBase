using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.BusinessForms.Services;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.BusinessForms;
using ArquitecturaBase.Domain.Modules.BusinessForms;
namespace ArquitecturaBase.Application.UnitTests.Modules.BusinessForms;
public sealed class FormRuleServiceTests
{
    [Fact]
    public async Task An_empty_configuration_has_revision_zero_and_needs_only_rule_management()
    {
        var fixture = new FormRuleFixture();
        var current = await fixture.Service.GetCurrentAsync(fixture.Definition.Id,TestContext.Current.CancellationToken);
        Assert.True(current.IsSuccess);
        Assert.Null(current.Value.Id);
        Assert.Equal(0,current.Value.Revision);
        Assert.Empty(current.Value.Rules);
        var options = await fixture.Service.GetOptionsAsync(fixture.Definition.Id,TestContext.Current.CancellationToken);
        Assert.True(options.IsSuccess);
        Assert.Equal(fixture.FieldId,Assert.Single(options.Value.Questions).FieldId);
        Assert.Equal(fixture.RoleId,Assert.Single(options.Value.Roles).Id);
        Assert.Equal(0,fixture.UnitOfWork.Transactions);
    }
    [Fact]
    public async Task Saving_adds_an_immutable_revision_and_moves_the_pointer_without_changing_the_draft()
    {
        var fixture = new FormRuleFixture();
        var draftRevision = fixture.Definition.Revision;
        var request = new SaveFormRulesRequest(0,[new(Guid.NewGuid(),"Received",[],[new(Guid.NewGuid(),"RequestApproval",fixture.RoleId)])]);
        var saved = await fixture.Service.SaveAsync(fixture.Definition.Id,request,TestContext.Current.CancellationToken);
        Assert.True(saved.IsSuccess);
        Assert.Equal(1,saved.Value.Revision);
        Assert.Equal(saved.Value.Id,fixture.Definition.ActiveRuleSetId);
        Assert.Equal(draftRevision,fixture.Definition.Revision);
        Assert.Equal(CommitPolicy.OnSuccess,fixture.UnitOfWork.LastPolicy);
        Assert.Equal(1,fixture.UnitOfWork.Commits);
        var first = Assert.Single(fixture.RuleSets);
        Assert.True(first.HasApproval);
        Assert.Equal(fixture.FieldId,Assert.Single(FormDraftPolicy.Read<FormVersionSchema>(first.QuestionSchemaJson).Questions).FieldId);
        var disabled = await fixture.Service.SaveAsync(fixture.Definition.Id,new(1,[]),TestContext.Current.CancellationToken);
        Assert.True(disabled.IsSuccess);
        Assert.Equal(2,disabled.Value.Revision);
        Assert.False(fixture.RuleSets[^1].HasApproval);
        Assert.NotEqual(first.Id,fixture.Definition.ActiveRuleSetId);
        Assert.Contains("RequestApproval",first.RulesJson,StringComparison.Ordinal);
        var history = await fixture.Service.ListRevisionsAsync(fixture.Definition.Id,new(),TestContext.Current.CancellationToken);
        Assert.Equal(new long[] { 2,1 },history.Value.Items.Select(row=>row.Revision));
    }
    [Fact]
    public async Task A_condition_on_an_option_that_no_longer_exists_is_rejected_and_one_that_exists_is_saved()
    {
        var fixture = new FormRuleFixture();
        var kept = Guid.NewGuid();
        var field = fixture.AddCatalogQuestion([kept]);
        FormRuleInput Rule(Guid option) => new(Guid.NewGuid(), "Received", [new FormRecordCondition(field, "in", [option.ToString("D")])],
            [new(Guid.NewGuid(), "RequestApproval", fixture.RoleId)]);

        var gone = await fixture.Service.SaveAsync(fixture.Definition.Id, new(0, [Rule(kept), Rule(Guid.NewGuid())]), TestContext.Current.CancellationToken);

        Assert.Equal(FormRuleErrors.OptionUnavailable.Code, gone.Error.Code);
        Assert.Empty(fixture.RuleSets);
        var saved = await fixture.Service.SaveAsync(fixture.Definition.Id, new(0, [Rule(kept)]), TestContext.Current.CancellationToken);
        Assert.True(saved.IsSuccess);
        Assert.Equal(0, fixture.ManualAllItemReads);
    }
    [Fact]
    public async Task A_condition_on_a_filtered_catalog_is_not_checked_against_its_items()
    {
        var fixture = new FormRuleFixture();
        var field = fixture.AddCatalogQuestion([], "Filters");
        var request = new SaveFormRulesRequest(0, [new(Guid.NewGuid(), "Received", [new FormRecordCondition(field, "in", [Guid.NewGuid().ToString("D")])],
            [new(Guid.NewGuid(), "RequestApproval", fixture.RoleId)])]);

        Assert.True((await fixture.Service.SaveAsync(fixture.Definition.Id, request, TestContext.Current.CancellationToken)).IsSuccess);
    }
    [Fact]
    public async Task A_stale_revision_is_a_conflict_and_adds_no_revision()
    {
        var fixture = new FormRuleFixture();
        Assert.True((await fixture.Service.SaveAsync(fixture.Definition.Id,new(0,[]),TestContext.Current.CancellationToken)).IsSuccess);
        var stale = await fixture.Service.SaveAsync(fixture.Definition.Id,new(0,[]),TestContext.Current.CancellationToken);
        Assert.Equal(FormRuleErrors.RevisionConflict,stale.Error);
        Assert.Single(fixture.RuleSets);
        Assert.Equal(1,fixture.UnitOfWork.Rollbacks);
    }
    [Fact]
    public async Task Revocation_while_waiting_for_the_write_lock_prevents_the_revision()
    {
        var fixture = new FormRuleFixture();
        fixture.BeforeLock = () => fixture.Permissions.Permissions.Clear();
        var result = await fixture.Service.SaveAsync(fixture.Definition.Id,new(0,[]),TestContext.Current.CancellationToken);
        Assert.Equal(FormDefinitionErrors.Forbidden,result.Error);
        Assert.Empty(fixture.RuleSets);
        Assert.Null(fixture.Definition.ActiveRuleSetId);
    }
    [Fact]
    public async Task Revocation_during_read_discards_the_rules()
    {
        var fixture = new FormRuleFixture();
        fixture.BeforeCurrentReturn = () => fixture.Permissions.Permissions.Clear();
        Assert.Equal(FormDefinitionErrors.Forbidden,(await fixture.Service.GetCurrentAsync(fixture.Definition.Id,TestContext.Current.CancellationToken)).Error);
    }

    [Fact]
    public async Task History_compares_with_the_predecessor_outside_the_page_without_individual_revision_reads()
    {
        var fixture = new FormRuleFixture();
        var rule = new FormRuleInput(Guid.NewGuid(), "Received", [], [new(Guid.NewGuid(), "NotifyAuthor", Text: new Dictionary<string,string?> { ["es"] = "Recibido" })]);
        Assert.True((await fixture.Service.SaveAsync(fixture.Definition.Id, new(0, [rule]), TestContext.Current.CancellationToken)).IsSuccess);
        Assert.True((await fixture.Service.SaveAsync(fixture.Definition.Id, new(1, []), TestContext.Current.CancellationToken)).IsSuccess);
        var revisionReads = fixture.RevisionReads;
        var result = await fixture.Service.ListRevisionsAsync(fixture.Definition.Id, new() { PageSize = 1 }, TestContext.Current.CancellationToken);
        Assert.True(result.IsSuccess);
        Assert.Equal(2, result.Value.TotalCount);
        Assert.Equal(1, result.Value.Page);
        Assert.Equal(1, result.Value.PageSize);
        var revision = Assert.Single(result.Value.Items);
        Assert.Equal(2, revision.Revision);
        Assert.Equal(new FormRuleChangesResponse(0, 0, 1, false), revision.Changes);
        Assert.Equal(revisionReads, fixture.RevisionReads);
    }
    [Fact]
    public async Task Names_saved_in_a_message_are_read_back_as_references_resolved_with_the_revision_questions()
    {
        var fixture = new FormRuleFixture();
        fixture.Permissions.Permissions[fixture.User.UserId!.Value] = [BusinessFormsPermissions.RulesManage, BusinessFormsPermissions.RecordsRead];
        var rule = new FormRuleInput(Guid.NewGuid(), "Received", [], [new(Guid.NewGuid(), "NotifyAuthor", Text: new Dictionary<string,string?> { ["es"] = "Recibimos {número}: {Visita}", ["en"] = "Received {number}: {Visit}" })]);
        var saved = await fixture.Service.SaveAsync(fixture.Definition.Id, new(0, [rule]), TestContext.Current.CancellationToken);
        Assert.True(fixture.Definition.SetDraft(fixture.Definition.Revision, "Visitas", fixture.Definition.NameJson, "VISIT", "es", "{}",
            FormDraftPolicy.Serialize(new FormQuestionSchema(1, [new(fixture.FieldId, "visit", "shortText", new Dictionary<string,string> { ["es"] = "Visita realizada", ["en"] = "Completed visit" }, null, false, 80, null)])), 1, false).IsSuccess);
        var current = await fixture.Service.GetCurrentAsync(fixture.Definition.Id, TestContext.Current.CancellationToken);
        var revision = await fixture.Service.GetRevisionAsync(fixture.Definition.Id, 1, TestContext.Current.CancellationToken);
        var expected = new Dictionary<string,string> { ["es"] = $"Recibimos {{número}}: {{{fixture.FieldId:D}}}", ["en"] = $"Received {{number}}: {{{fixture.FieldId:D}}}" };
        foreach (var read in new[] { saved, current, revision })
            Assert.Equal(expected, Assert.Single(Assert.Single(read.Value.Rules).Actions).Text);
    }
    [Fact]
    public async Task History_does_not_count_a_rule_as_edited_when_its_names_only_became_references()
    {
        var fixture = new FormRuleFixture();
        fixture.Permissions.Permissions[fixture.User.UserId!.Value] = [BusinessFormsPermissions.RulesManage, BusinessFormsPermissions.RecordsRead];
        var ruleId = Guid.NewGuid(); var actionId = Guid.NewGuid();
        FormRuleInput Rule(string text) => new(ruleId, "Received", [], [new(actionId, "NotifyAuthor", Text: new Dictionary<string,string?> { ["es"] = text })]);
        Assert.True((await fixture.Service.SaveAsync(fixture.Definition.Id, new(0, [Rule("Recibimos {Visita}")]), TestContext.Current.CancellationToken)).IsSuccess);
        Assert.True((await fixture.Service.SaveAsync(fixture.Definition.Id, new(1, [Rule($"Recibimos {{{fixture.FieldId:D}}}")]), TestContext.Current.CancellationToken)).IsSuccess);
        var history = await fixture.Service.ListRevisionsAsync(fixture.Definition.Id, new(), TestContext.Current.CancellationToken);
        Assert.Equal(new FormRuleChangesResponse(0, 0, 0, false), history.Value.Items[0].Changes);
    }
    [Fact]
    public async Task Revocation_during_history_read_discards_the_page()
    {
        var fixture = new FormRuleFixture();
        fixture.BeforeHistoryReturn = () => fixture.Permissions.Permissions.Clear();
        var result = await fixture.Service.ListRevisionsAsync(fixture.Definition.Id, new(), TestContext.Current.CancellationToken);
        Assert.Equal(FormDefinitionErrors.Forbidden, result.Error);
        Assert.Equal(0, fixture.UnitOfWork.Transactions);
    }
    [Fact]
    public async Task History_without_saved_rules_is_an_empty_page_without_a_write()
    {
        var fixture = new FormRuleFixture();
        var result = await fixture.Service.ListRevisionsAsync(fixture.Definition.Id, new(), TestContext.Current.CancellationToken);
        Assert.True(result.IsSuccess);
        Assert.Empty(result.Value.Items);
        Assert.Equal(0, result.Value.TotalCount);
        Assert.Equal(0, fixture.UnitOfWork.Transactions);
    }
}
