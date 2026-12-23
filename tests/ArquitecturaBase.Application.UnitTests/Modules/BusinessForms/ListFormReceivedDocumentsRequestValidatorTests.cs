using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.BusinessForms.Validation;

namespace ArquitecturaBase.Application.UnitTests.Modules.BusinessForms;

// «Documentos recibidos» sorts by every column with a datum (OT1-C, 2026-11-22), by the id of its column in the front and in both
// directions. The data read (one column per question, «datum:…») live in the protected proposal and do not sort, nor does a field of
// no column.
public sealed class ListFormReceivedDocumentsRequestValidatorTests
{
    [Theory]
    [InlineData("receivedAtUtc")]
    [InlineData("document")]
    [InlineData("-document")]
    [InlineData("sender")]
    [InlineData("-sender")]
    [InlineData("form")]
    [InlineData("-form")]
    [InlineData("state")]
    [InlineData("-state")]
    [InlineData("deleteAfterUtc")]
    [InlineData("-deleteAfterUtc")]
    [InlineData("record")]
    [InlineData("-record")]
    public void Every_column_of_the_list_can_be_sorted(string sort) =>
        Assert.True(new ListFormReceivedDocumentsRequestValidator().Validate(new ListFormReceivedDocumentsRequest { Sort = sort }).IsValid);

    [Theory]
    [InlineData("fileName")]
    [InlineData("datum:Monto")]
    public void Other_fields_cannot_be_sorted(string sort) =>
        Assert.False(new ListFormReceivedDocumentsRequestValidator().Validate(new ListFormReceivedDocumentsRequest { Sort = sort }).IsValid);

    // The state, the form and who sent it accept several, each once and only the ones that exist.
    [Fact]
    public void The_filters_accept_several_values()
    {
        var request = new ListFormReceivedDocumentsRequest { States = ["proposed", "unclassified"], DefinitionIds = [Guid.NewGuid(), Guid.NewGuid()],
            SenderUserIds = [Guid.NewGuid(), Guid.NewGuid()] };

        Assert.True(new ListFormReceivedDocumentsRequestValidator().Validate(request).IsValid);
    }

    [Fact]
    public void An_unknown_or_repeated_value_is_rejected_on_its_filter()
    {
        var id = Guid.NewGuid();
        (ListFormReceivedDocumentsRequest Request, string Field)[] cases =
        [
            (new() { States = ["proposed", "archived"] }, "States"), (new() { States = ["proposed", "proposed"] }, "States"),
            (new() { DefinitionIds = [id, Guid.Empty] }, "DefinitionIds"), (new() { DefinitionIds = [id, id] }, "DefinitionIds"),
            (new() { SenderUserIds = [id, Guid.Empty] }, "SenderUserIds"), (new() { SenderUserIds = [id, id] }, "SenderUserIds"),
        ];

        Assert.All(cases, item => Assert.Equal(item.Field, Assert.Single(new ListFormReceivedDocumentsRequestValidator().Validate(item.Request).Errors).PropertyName));
    }
}
