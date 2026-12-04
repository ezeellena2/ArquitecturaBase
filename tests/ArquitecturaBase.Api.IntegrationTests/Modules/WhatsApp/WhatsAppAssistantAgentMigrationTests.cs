using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

// AddWhatsAppAssistantAgent: the agent, the conversations that need a person, the why of the replies and the other actions of a reply.
// Going back refuses while any of them exists, before any DDL, and never deletes them.
[Collection(ApiTestGroup.Name)]
public sealed class WhatsAppAssistantAgentMigrationTests(ApiFactory factory)
{
    private const string Migration = "20261112021526_AddWhatsAppAssistantAgent";
    private const string SupportCaseMigration = "20261204014527_AddWhatsAppAssistantSupportCase";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_agent_and_a_handoff_refuse_the_downgrade_and_without_them_it_goes_back_and_up_again()
    {
        await using var host = factory.WithWebHostBuilder(builder =>
            builder.UseSetting("ConnectionStrings:appdb", factory.NewDatabaseConnectionString("assistant_agent_migration")));
        await using var scope = host.Services.CreateAsyncScope();
        await using var db = new ApplicationDbContext(scope.ServiceProvider.GetRequiredService<DbContextOptions<ApplicationDbContext>>());
        var now = factory.Clock.GetUtcNow().UtcDateTime;
        try
        {
            await db.Database.MigrateAsync(Ct);
            Assert.False(db.Database.HasPendingModelChanges());
            var migrations = db.Database.GetMigrations().ToList();
            var previous = migrations[migrations.IndexOf(Migration) - 1];
            var agent = WhatsAppAssistantAgent.Create("es");
            var contact = WhatsAppContact.Create(MetaWebhook.UniqueWaId(), MetaWebhook.UniqueBsuid(), "Persona ficticia", now);
            contact.HandOff("case", "Pide hablar con una persona.", now);
            db.AddRange(agent, contact);
            await db.SaveChangesAsync(Ct);
            db.ChangeTracker.Clear();

            var withAgent = await Assert.ThrowsAsync<PostgresException>(() => db.GetService<IMigrator>().MigrateAsync(previous, Ct));
            Assert.Equal("P0001", withAgent.SqlState);
            await db.Database.MigrateAsync(Ct);
            db.Set<WhatsAppAssistantAgent>().Remove(await db.Set<WhatsAppAssistantAgent>().SingleAsync(Ct));
            await db.SaveChangesAsync(Ct);
            db.ChangeTracker.Clear();
            var withHandoff = await Assert.ThrowsAsync<PostgresException>(() => db.GetService<IMigrator>().MigrateAsync(previous, Ct));
            Assert.Equal("P0001", withHandoff.SqlState);
            Assert.Contains(Migration, await db.Database.GetAppliedMigrationsAsync(Ct));
            // The later migrations went back before this one refused (each in its own transaction): only the columns it knows are read,
            // and saving through the model brings them back first.
            var kept = await db.Set<WhatsAppContact>().AsNoTracking().Where(item => item.Id == contact.Id)
                .Select(item => new { item.HandoffReasonCode, item.HandoffReason }).SingleAsync(Ct);
            Assert.Equal(("case", "Pide hablar con una persona."), (kept.HandoffReasonCode, kept.HandoffReason));

            await db.Database.MigrateAsync(Ct);
            var handedOff = await db.Set<WhatsAppContact>().SingleAsync(item => item.Id == contact.Id, Ct);
            handedOff.ClearHandOff();
            await db.SaveChangesAsync(Ct);
            db.ChangeTracker.Clear();
            await db.GetService<IMigrator>().MigrateAsync(previous, Ct);
            Assert.DoesNotContain(Migration, await db.Database.GetAppliedMigrationsAsync(Ct));

            await db.Database.MigrateAsync(Ct);
            Assert.False(db.Database.HasPendingModelChanges());
            var back = await db.Set<WhatsAppContact>().AsNoTracking().SingleAsync(item => item.Id == contact.Id, Ct);
            Assert.Equal(("Persona ficticia", false), (back.ProfileName, back.NeedsPerson));
        }
        finally { await db.Database.EnsureDeletedAsync(CancellationToken.None); }
    }

    [Fact]
    public async Task Support_case_migration_defaults_existing_agents_to_active_and_refuses_downgrade_when_disabled_or_used_in_a_case()
    {
        await using var host = factory.WithWebHostBuilder(builder =>
            builder.UseSetting("ConnectionStrings:appdb", factory.NewDatabaseConnectionString("assistant_support_case_migration")));
        await using var scope = host.Services.CreateAsyncScope();
        await using var db = new ApplicationDbContext(scope.ServiceProvider.GetRequiredService<DbContextOptions<ApplicationDbContext>>());
        try
        {
            var migrations = db.Database.GetMigrations().ToList();
            var previous = migrations[migrations.IndexOf(SupportCaseMigration) - 1];
            await db.GetService<IMigrator>().MigrateAsync(previous, Ct);

            const string profileJson = """{"name":"Asistente","introduction":"","tone":"","does":"","doesNot":"","handoffMessage":{"es":"Te paso.","en":null}}""";
            const string fallbackJson = """{"kind":5,"formDefinitionId":null,"text":null,"instructions":null,"question":null,"buttons":null,"handoffReason":null}""";
            const string limitsJson = """{"blockedTopics":[],"cannotPromise":"","maxReplyLength":400,"dailyReplyLimit":10,"allowedActions":[0,1,2,3,4,5]}""";
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO "WhatsAppAssistantAgents" ("Id", "IsMain", "OriginalCulture", "Revision", "Profile", "Cases", "Fallback", "Limits", "CreatedAtUtc")
                VALUES ('018f0000-0000-7000-8000-0000000000aa', TRUE, 'es', 1,
                    {profileJson}::jsonb, '[]'::jsonb, {fallbackJson}::jsonb, {limitsJson}::jsonb,
                    TIMESTAMPTZ '2026-12-03T12:00:00Z');
                """, Ct);

            await db.Database.MigrateAsync(Ct);
            Assert.False(db.Database.HasPendingModelChanges());

            var migrated = await db.Set<WhatsAppAssistantAgent>().SingleAsync(Ct);
            Assert.True(migrated.SupportCaseActive);

            // Turning SupportCaseActive off blocks downgrade.
            Assert.True(migrated.Update(migrated.Profile, [], migrated.Fallback, migrated.Limits, supportCaseActive: false).IsSuccess);
            await db.SaveChangesAsync(Ct);
            db.ChangeTracker.Clear();

            var withDisabled = await Assert.ThrowsAsync<PostgresException>(() => db.GetService<IMigrator>().MigrateAsync(previous, Ct));
            Assert.Equal("P0001", withDisabled.SqlState);

            // An own case with SupportRequest also blocks downgrade even when SupportCaseActive is true.
            var reload = await db.Set<WhatsAppAssistantAgent>().SingleAsync(Ct);
            var supportActionCase = new WhatsAppAssistantCase(Guid.CreateVersion7(), "Pide soporte de la app.", WhatsAppAssistantInputType.Any, true,
                new(WhatsAppAssistantActionKind.SupportRequest));
            Assert.True(reload.Update(reload.Profile, [supportActionCase], reload.Fallback, reload.Limits, supportCaseActive: true).IsSuccess);
            await db.SaveChangesAsync(Ct);
            db.ChangeTracker.Clear();

            var withAction = await Assert.ThrowsAsync<PostgresException>(() => db.GetService<IMigrator>().MigrateAsync(previous, Ct));
            Assert.Equal("P0001", withAction.SqlState);

            // Restoring default state allows Down and Up cleanly.
            var clean = await db.Set<WhatsAppAssistantAgent>().SingleAsync(Ct);
            Assert.True(clean.Update(clean.Profile, [], clean.Fallback, clean.Limits, supportCaseActive: true).IsSuccess);
            await db.SaveChangesAsync(Ct);
            db.ChangeTracker.Clear();

            await db.GetService<IMigrator>().MigrateAsync(previous, Ct);
            Assert.DoesNotContain(SupportCaseMigration, await db.Database.GetAppliedMigrationsAsync(Ct));

            await db.Database.MigrateAsync(Ct);
            Assert.True((await db.Set<WhatsAppAssistantAgent>().AsNoTracking().SingleAsync(Ct)).SupportCaseActive);
        }
        finally { await db.Database.EnsureDeletedAsync(CancellationToken.None); }
    }
}
