using System.Reflection;
using System.Text.RegularExpressions;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp.Persistence.Readers;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

public sealed partial class WhatsAppChatListQueryTests
{
    [Fact]
    public void The_list_reads_the_whole_preview_in_a_single_ordered_lookup()
    {
        using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql("Host=localhost;Database=not-opened;Username=test;Password=test").Options);
        var reader = new WhatsAppChatReader(db);
        var query = Assert.IsAssignableFrom<IQueryable>(typeof(WhatsAppChatReader).GetMethod("Chats", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(reader, [null, Guid.NewGuid()]));
        var sql = query.ToQueryString();
        Assert.Equal(1, LastMessage().Count(sql));
        Assert.Contains("LEFT JOIN LATERAL", sql, StringComparison.Ordinal);
    }

    [GeneratedRegex("\"OccurredAtUtc\" DESC", RegexOptions.CultureInvariant)]
    private static partial Regex LastMessage();
}
