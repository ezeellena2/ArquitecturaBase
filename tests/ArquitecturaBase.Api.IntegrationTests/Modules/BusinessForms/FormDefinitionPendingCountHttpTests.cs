using System.Net;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Domain.Modules.BusinessForms;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.BusinessForms;

public sealed partial class FormPublicationEndpointsTests
{
    [Fact]
    public async Task Definitions_can_count_only_the_deactivated_forms_with_pending_decisions_for_the_reader()
    {
        using var author = await OperatorAsync([BusinessFormsPermissions.Read, BusinessFormsPermissions.RecordsRead]);
        using var decider = await OperatorAsync([BusinessFormsPermissions.Read, BusinessFormsPermissions.ApprovalsDecide]);
        using var other = await OperatorAsync([BusinessFormsPermissions.Read, BusinessFormsPermissions.ApprovalsDecide]);
        var deactivated = await SeedApprovalAsync(author, decider, 22);
        await DeactivateOverviewAsync(deactivated.DefinitionId, deactivated.DeciderId);
        var prefix = await OverviewPrefixAsync(deactivated.DefinitionId);
        var before = $"/api/forms/definitions?search={prefix}&pageSize=1";
        var withCount = before + "&includeDeactivatedPendingCount=true";

        using var current = await decider.GetAsync(before, Ct);
        Assert.Equal(HttpStatusCode.OK, current.StatusCode);
        Assert.False((await current.ReadJsonAsync()).TryGetProperty("deactivatedPendingCount", out _));

        using var counted = await decider.GetAsync(withCount, Ct);
        Assert.Equal(HttpStatusCode.OK, counted.StatusCode);
        var body = await counted.ReadJsonAsync();
        Assert.Equal(0, body.GetProperty("totalCount").GetInt32());
        Assert.Equal(1, body.GetProperty("deactivatedPendingCount").GetInt32());

        using var otherCount = await other.GetAsync(withCount, Ct);
        Assert.Equal(HttpStatusCode.OK, otherCount.StatusCode);
        Assert.Equal(0, (await otherCount.ReadJsonAsync()).GetProperty("deactivatedPendingCount").GetInt32());

        using var cannotDecide = await author.GetAsync(withCount, Ct);
        Assert.Equal(HttpStatusCode.OK, cannotDecide.StatusCode);
        Assert.False((await cannotDecide.ReadJsonAsync()).TryGetProperty("deactivatedPendingCount", out _));
    }
}
