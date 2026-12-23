using System.Text.Json;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.BusinessForms.Validation;

namespace ArquitecturaBase.Application.UnitTests.Modules.BusinessForms;

public sealed class FormResponseStateValidationTests
{
    [Theory]
    [InlineData(new string[0], true)]
    [InlineData(new[] { "Received" }, true)]
    [InlineData(new[] { "PendingApproval", "Rejected" }, true)]
    [InlineData(new[] { "Received", "PendingApproval", "Approved", "Rejected", "Voided" }, true)]
    [InlineData(new[] { "" }, false)]
    [InlineData(new[] { "approved" }, false)]
    [InlineData(new[] { "Received", "All" }, false)]
    [InlineData(new[] { "Approved,Rejected" }, false)]
    [InlineData(new[] { "Approved", "Approved" }, false)]
    public async Task The_states_are_optional_but_otherwise_each_one_is_an_exact_record_state_once(string[] states, bool valid)
    {
        var request = JsonSerializer.Deserialize<ListFormRecordsRequest>(JsonSerializer.Serialize(new { states }), JsonSerializerOptions.Web)!;
        var result = await new ListFormRecordsRequestValidator().ValidateAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(states, request.States);
        Assert.Equal(valid, result.IsValid);
        if (!valid) Assert.Equal("States", Assert.Single(result.Errors).PropertyName);
    }
}
