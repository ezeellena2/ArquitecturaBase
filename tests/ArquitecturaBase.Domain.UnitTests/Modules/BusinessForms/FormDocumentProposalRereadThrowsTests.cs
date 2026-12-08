using ArquitecturaBase.Domain.Modules.BusinessForms.Documents;

namespace ArquitecturaBase.Domain.UnitTests.Modules.BusinessForms;

public sealed class FormDocumentProposalRereadThrowsTests
{
    [Fact]
    public void Consecutive_throws_are_persisted_per_document_and_cleared_when_reread_finishes_or_a_new_version_starts()
    {
        var now = new DateTime(2026, 12, 8, 3, 0, 0, DateTimeKind.Utc);
        var docA = Guid.NewGuid();
        var docB = Guid.NewGuid();
        var v1 = Guid.NewGuid();
        var v2 = Guid.NewGuid();
        var proposal = FormDocumentProposal.Request(Guid.NewGuid(), Guid.NewGuid(), "es", "UTC", null, [docA, docB], now).Value;
        Assert.True(proposal.Draft(Guid.NewGuid(), Guid.NewGuid()).IsSuccess);
        Assert.True(proposal.StartReread(v1, now, now.AddMinutes(2)).IsSuccess);

        Assert.Equal(0, proposal.RereadThrowsFor(docA));
        Assert.Equal(1, proposal.RecordRereadThrow(v1, docA));
        Assert.Equal(2, proposal.RecordRereadThrow(v1, docA));
        Assert.Equal(1, proposal.RecordRereadThrow(v1, docB));
        Assert.Equal(0, proposal.RecordRereadThrow(v2, docA));

        proposal.Reread(docB);
        Assert.Equal(0, proposal.RereadThrowsFor(docB));
        Assert.Equal(2, proposal.RereadThrowsFor(docA));

        Assert.True(proposal.StartReread(v2, now.AddMinutes(3), now.AddMinutes(5)).IsSuccess);
        Assert.Equal(0, proposal.RereadThrowsFor(docA));
        Assert.Null(proposal.RereadThrowIds);
    }
}
