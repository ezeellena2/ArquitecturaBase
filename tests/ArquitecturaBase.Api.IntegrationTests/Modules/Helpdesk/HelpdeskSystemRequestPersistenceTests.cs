using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Common.Exceptions;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using InfrastructureSetup = ArquitecturaBase.Infrastructure.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk;

/// <summary>
/// La fase 6 en PostgreSQL: el pedido «Sistema» con su origen, su huella única y sus ocurrencias, el tope del día, la confirmación
/// con su respuesta, lo que el lector da para «¿Se arregló?», los parecidos sin los «Sistema» y la vuelta atrás de la migración.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class HelpdeskSystemRequestPersistenceTests(ApiFactory factory) : IAsyncLifetime
{
    private const string Migration = "20261205164304_AddHelpdeskSystemRequestsAndConfirmation";
    private readonly List<Guid> seeded = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        if (seeded.Count == 0) return;
        await factory.InTransactionAsync(async services =>
        {
            var db = services.GetRequiredService<ApplicationDbContext>();
            db.RemoveRange(await db.Set<HelpdeskRequest>().Where(request => seeded.Contains(request.Id)).ToListAsync(Ct));
        });
    }

    [Fact]
    public async Task A_system_request_is_saved_and_read_back_with_its_origin_its_fingerprint_and_its_occurrences()
    {
        var fingerprint = Fingerprint();
        var request = await SeedSystemAsync(fingerprint);

        await factory.InTransactionAsync(async services =>
        {
            var saved = await services.GetRequiredService<IHelpdeskRequestRepository>().GetSystemByFingerprintAsync(fingerprint, Ct);
            Assert.NotNull(saved);
            Assert.Equal((request.Id, HelpdeskRequestOrigin.System, 1), (saved.Id, saved.Origin, saved.FailureOccurrences));
            Assert.Null(saved.RequesterUserId);
            Assert.Equal((HelpdeskClassificationState.Unclassified, HelpdeskUnclassifiedReason.NoRequester),
                (saved.ClassificationState, saved.UnclassifiedReason));
            saved.RecordOccurrence();
        });

        // It takes the row, so it reads inside a transaction.
        var again = await factory.InTransactionAsync(services =>
            services.GetRequiredService<IHelpdeskRequestRepository>().GetSystemByFingerprintAsync(fingerprint, Ct));
        Assert.Equal(2, again?.FailureOccurrences);
        Assert.Null(await factory.InTransactionAsync(services =>
            services.GetRequiredService<IHelpdeskRequestRepository>().GetSystemByFingerprintAsync(Fingerprint(), Ct)));
    }

    [Fact]
    public async Task Two_system_requests_with_the_same_fingerprint_collide_on_the_unique_index()
    {
        var fingerprint = Fingerprint();
        await SeedSystemAsync(fingerprint);
        var second = NewSystem(fingerprint);

        await Assert.ThrowsAsync<UniqueConstraintViolationException>(() => factory.InTransactionAsync(services =>
        {
            services.GetRequiredService<IHelpdeskRequestRepository>().Add(second);
            return Task.CompletedTask;
        }));
    }

    [Fact]
    public async Task Counting_new_system_requests_takes_only_the_ones_created_since_that_moment()
    {
        var startOfDay = factory.Clock.GetUtcNow().UtcDateTime.AddSeconds(1);
        factory.Clock.Advance(TimeSpan.FromSeconds(1));
        var before = await CountSystemSinceAsync(startOfDay);
        var yesterday = await SeedSystemAsync(Fingerprint());
        await SeedSystemAsync(Fingerprint());
        await SeedSystemAsync(Fingerprint());
        await SeedPersonAsync();
        await factory.InTransactionAsync(services => services.GetRequiredService<ApplicationDbContext>().Database.ExecuteSqlInterpolatedAsync(
            $"""UPDATE "HelpdeskRequests" SET "CreatedAtUtc" = {startOfDay.AddDays(-1)} WHERE "Id" = {yesterday.Id}""", Ct));

        Assert.Equal(before + 2, await CountSystemSinceAsync(startOfDay));
    }

    [Fact]
    public async Task A_confirmation_and_a_recurrence_are_saved_with_their_replies_and_the_detail_reads_what_can_confirm_needs()
    {
        var resolvedAt = factory.Clock.GetUtcNow().UtcDateTime.AddMinutes(-30);
        var person = await SeedPersonAsync(resolvedAt);
        var system = await SeedSystemAsync(Fingerprint(), resolvedAt);
        var now = factory.Clock.GetUtcNow().UtcDateTime;

        await factory.InTransactionAsync(async services =>
        {
            var requests = services.GetRequiredService<IHelpdeskRequestRepository>();
            var replies = services.GetRequiredService<IHelpdeskReplyRepository>();
            var confirming = (await requests.GetAsync(person.Id, Ct))!;
            replies.Add(confirming.Confirm(confirming.RequesterUserId!.Value, false, "Sigue sin guardar.", 7, now).Value);
            var recurring = (await requests.GetAsync(system.Id, Ct))!;
            replies.Add(recurring.Recur("00-again-01", now)!);
        });

        var reader = await factory.ExecuteScopeAsync(async services =>
        {
            var requestReader = services.GetRequiredService<IHelpdeskRequestReader>();
            return (Person: await requestReader.FindDetailAsync(person.Id, Guid.Empty, Ct), System: await requestReader.FindDetailAsync(system.Id, Guid.Empty, Ct));
        });

        Assert.NotNull(reader.Person);
        Assert.Equal((HelpdeskRequestOrigin.App, (DateTime?)resolvedAt, (DateTime?)now), (reader.Person.Origin, reader.Person.ClosedAtUtc, reader.Person.ConfirmedAtUtc));
        var stillHappening = Assert.Single(reader.Person.Replies);
        Assert.Equal((HelpdeskReplyKind.StillHappening, "Sigue pasando. Sigue sin guardar.", person.RequesterUserId),
            (stillHappening.Kind, stillHappening.Text, stillHappening.AuthorUserId));
        Assert.NotNull(reader.System);
        Assert.Equal((HelpdeskRequestOrigin.System, (Guid?)null), (reader.System.Origin, reader.System.RequesterUserId));
        var recurred = Assert.Single(reader.System.Replies);
        Assert.Equal((HelpdeskReplyKind.Recurred, "Volvió a pasar. Código: 00-again-01", (Guid?)null, ""),
            (recurred.Kind, recurred.Text, recurred.AuthorUserId, recurred.AuthorName));
    }

    [Fact]
    public async Task An_open_system_request_is_never_among_the_similar_requests()
    {
        var term = "fallaunica" + Guid.NewGuid().ToString("N")[..8];
        var system = NewSystem(Fingerprint(), place: $"Worker {term}");
        Assert.True(system.RecordTicket("SOP-" + Random.Shared.Next(10_000_000, int.MaxValue)).IsSuccess);
        Assert.True(system.MarkReceived().IsSuccess);
        await AddAsync(system);
        var person = await SeedPersonAsync(title: $"No anda el {term}");

        var similar = await factory.ExecuteScopeAsync(services =>
            services.GetRequiredService<IHelpdeskRequestReader>().ListSimilarAsync([term], 3, Ct));

        Assert.Equal([person.Id], similar.Select(row => row.Id));
    }

    [Fact]
    public async Task Going_back_refuses_while_a_system_request_or_an_answer_to_whether_it_was_fixed_exists_and_without_them_goes_back_and_up_again()
    {
        await using var database = factory.WithWebHostBuilder(builder => builder.UseSetting(
            $"ConnectionStrings:{InfrastructureSetup.DatabaseConnectionName}", factory.NewDatabaseConnectionString("helpdesksystem")));
        await using var scope = database.Services.CreateAsyncScope();
        await using var dbContext = new ApplicationDbContext(scope.ServiceProvider.GetRequiredService<DbContextOptions<ApplicationDbContext>>());
        var migrator = dbContext.GetService<IMigrator>();
        var migrations = dbContext.Database.GetMigrations().ToList();
        var previous = migrations[migrations.IndexOf(Migration) - 1];
        var createdAt = new DateTime(2026, 12, 5, 20, 0, 0, DateTimeKind.Utc);
        var (systemId, personId, replyId) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());

        try
        {
            await migrator.MigrateAsync(Migration, Ct);
            await dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO "HelpdeskRequests"
                    ("Id", "Type", "Origin", "Title", "Description", "RequesterUserId", "RequesterName", "RequesterEmail", "ScreenName",
                     "ScreenPath", "AppVersion", "State", "Attempts", "LastAttemptUncertain", "CreatedAtUtc", "FailureFingerprint",
                     "FailureOccurrences")
                VALUES
                    ({systemId}, 'Problem', 'System', 'Falla en Worker: TimeoutException', 'Dónde: Worker', NULL, '', '', '', '', 'abc1234',
                     'Sending', 0, FALSE, {createdAt}, {Fingerprint()}, 1),
                    ({personId}, 'Problem', 'App', 'No guarda', 'Lo que pasó.', {Guid.CreateVersion7()}, 'Ana Pruebas', 'ana@example.com',
                     'Pedidos', '/orders', 'abc1234', 'Received', 0, FALSE, {createdAt}, NULL, 0)
                """,
                Ct);
            await dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO "HelpdeskReplies"
                    ("Id", "RequestId", "Kind", "TicketKey", "AuthorUserId", "AuthorName", "Text", "State", "Attempts", "LastAttemptUncertain",
                     "CreatedAtUtc")
                VALUES ({replyId}, {personId}, 'Fixed', 'SOP-7', {Guid.CreateVersion7()}, 'Ana Pruebas', 'Se arregló.', 'Sending', 0, FALSE, {createdAt})
                """,
                Ct);

            // The previous schema has no origin «Sistema», no null requester and no answer to «¿Se arregló?»: it could not read them.
            var refused = await Assert.ThrowsAsync<PostgresException>(() => migrator.MigrateAsync(previous, Ct));
            Assert.Equal("P0001", refused.SqlState);
            await dbContext.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM "HelpdeskRequests" WHERE "Id" = {systemId}""", Ct);
            Assert.Equal("P0001", (await Assert.ThrowsAsync<PostgresException>(() => migrator.MigrateAsync(previous, Ct))).SqlState);
            Assert.Contains(Migration, await dbContext.Database.GetAppliedMigrationsAsync(Ct));

            await dbContext.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM "HelpdeskReplies" WHERE "Id" = {replyId}""", Ct);
            await migrator.MigrateAsync(previous, Ct);
            Assert.DoesNotContain(Migration, await dbContext.Database.GetAppliedMigrationsAsync(Ct));

            await migrator.MigrateAsync(cancellationToken: Ct);
            Assert.False(dbContext.Database.HasPendingModelChanges());
        }
        finally
        {
            await dbContext.Database.EnsureDeletedAsync(Ct);
        }
    }

    private Task<int> CountSystemSinceAsync(DateTime sinceUtc) =>
        factory.ExecuteScopeAsync(services => services.GetRequiredService<IHelpdeskRequestRepository>().CountSystemCreatedSinceAsync(sinceUtc, Ct));

    private static string Fingerprint() => Convert.ToHexStringLower(Guid.NewGuid().ToByteArray()) + Convert.ToHexStringLower(Guid.NewGuid().ToByteArray());

    private HelpdeskRequest NewSystem(string fingerprint, string place = "Worker") =>
        HelpdeskRequest.CreateSystem(fingerprint, place, "System.TimeoutException", "00-7c1e9a40d2b84f6c9e0a3b5d6f718293-1a2b3c4d5e6f7081-01",
            "abc1234", factory.Clock.GetUtcNow().UtcDateTime).Value;

    private async Task<HelpdeskRequest> SeedSystemAsync(string fingerprint, DateTime? resolvedAt = null)
    {
        var request = NewSystem(fingerprint);
        if (resolvedAt is { } resolved) Resolve(request, resolved);
        await AddAsync(request);
        return request;
    }

    private async Task<HelpdeskRequest> SeedPersonAsync(DateTime? resolvedAt = null, string title = "No guarda el formulario")
    {
        var request = HelpdeskRequest.Create(HelpdeskRequestType.Problem, title, "Al tocar Guardar aparece un error.", Guid.CreateVersion7(),
            "Ana Pruebas", "ana@example.com", "Formularios", "/forms/123", null, "abc1234", [], factory.Clock.GetUtcNow().UtcDateTime).Value;
        Assert.True(request.RecordTicket("SOP-" + Random.Shared.Next(10_000_000, int.MaxValue)).IsSuccess);
        Assert.True(request.MarkReceived().IsSuccess);
        if (resolvedAt is { } resolved) Resolve(request, resolved);
        await AddAsync(request);
        return request;
    }

    private void Resolve(HelpdeskRequest request, DateTime resolvedAt)
    {
        if (request.TicketKey is null)
        {
            Assert.True(request.RecordTicket("SOP-" + Random.Shared.Next(10_000_000, int.MaxValue)).IsSuccess);
            Assert.True(request.MarkReceived().IsSuccess);
        }

        request.SyncTicket(HelpdeskTicketStatus.Done, [], factory.Clock.GetUtcNow().UtcDateTime, resolvedAt);
    }

    private async Task AddAsync(HelpdeskRequest request)
    {
        await factory.InTransactionAsync(services =>
        {
            services.GetRequiredService<IHelpdeskRequestRepository>().Add(request);
            return Task.CompletedTask;
        });
        seeded.Add(request.Id);
    }
}
