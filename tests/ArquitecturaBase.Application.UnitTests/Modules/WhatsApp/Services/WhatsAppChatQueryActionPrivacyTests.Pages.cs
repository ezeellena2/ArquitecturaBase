using ArquitecturaBase.Application.Modules.WhatsApp.Models;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

public sealed partial class WhatsAppChatQueryActionPrivacyTests
{
    // A2 (2026-12-12): the reader reads one row more than the page; that row says another page follows and is not shown.
    [Fact]
    public async Task A_row_past_the_page_says_another_page_follows_and_is_not_shown()
    {
        var host = new Host();
        WhatsAppChatRow[] rows = [.. Enumerable.Range(0, 3).Select(_ => host.Reader.Contact with { Id = Guid.NewGuid() })];
        var request = new ListWhatsAppChatsRequest { Page = 2, PageSize = 2 };

        host.Reader.Rows = rows;
        var page = (await host.Service.ListAsync(request, Guid.NewGuid(), Ct)).Value;
        Assert.Equal([rows[0].Id, rows[1].Id], page.Items.Select(item => item.Id));
        Assert.True(page.HasNext);
        Assert.Equal((2, 2), (page.Page, page.PageSize));

        host.Reader.Rows = rows[..2];
        var last = (await host.Service.ListAsync(request, Guid.NewGuid(), Ct)).Value;
        Assert.Equal(2, last.Items.Count);
        Assert.False(last.HasNext);
    }
}
