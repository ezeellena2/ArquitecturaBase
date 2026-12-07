using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Common.Exceptions;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Files;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using InfrastructureSetup = ArquitecturaBase.Infrastructure.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk;

/// <summary>El pedido en la cadena única de migraciones: se guarda con sus capturas y se vuelve a leer con ellas.</summary>
[Collection(ApiTestGroup.Name)]
public sealed class HelpdeskRequestPersistenceTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_request_with_two_screenshots_is_saved_and_read_back_with_them()
    {
        var requester = Guid.CreateVersion7();
        var files = new[] { NewFile(requester), NewFile(requester) };
        var video = StoredFile.Create(requester, "video.mp4", "video/mp4", 120, "", "tests/helpdesk/" + Guid.CreateVersion7().ToString("N"), null);
        var request = NewRequest(requester, [files[0].Id, files[1].Id], video.Id);
        try
        {
            await factory.InTransactionAsync(services =>
            {
                var fileRepository = services.GetRequiredService<IStoredFileRepository>();
                foreach (var file in files) fileRepository.Add(file);
                fileRepository.Add(video);
                services.GetRequiredService<IHelpdeskRequestRepository>().Add(request);
                return Task.CompletedTask;
            });

            var saved = await factory.ExecuteScopeAsync(services =>
                services.GetRequiredService<IHelpdeskRequestRepository>().GetAsync(request.Id, Ct));

            Assert.NotNull(saved);
            Assert.Equal(
                (HelpdeskRequestType.Improvement, "Exportar a planilla", requester, "Ana Pruebas", HelpdeskRequestState.Sending, video.Id),
                (saved.Type, saved.Title, saved.RequesterUserId, saved.RequesterName, saved.State, saved.VideoFileId));
            Assert.Equal(factory.Clock.GetUtcNow().UtcDateTime, saved.CreatedAtUtc);
            Assert.Equal(
                [(files[0].Id, 0), (files[1].Id, 1)],
                saved.Attachments.OrderBy(x => x.Position).Select(x => (x.StoredFileId, x.Position)));
        }
        finally
        {
            await RemoveAsync(request.Id, [.. files, video]);
        }
    }

    [Fact]
    public async Task Two_requests_do_not_keep_the_same_ticket()
    {
        var requester = Guid.CreateVersion7();
        var first = NewRequest(requester, []);
        var second = NewRequest(requester, []);
        var key = "SOP-" + Random.Shared.Next(1, int.MaxValue);
        try
        {
            first.RecordTicket(key);
            await factory.InTransactionAsync(services =>
            {
                services.GetRequiredService<IHelpdeskRequestRepository>().Add(first);
                return Task.CompletedTask;
            });

            second.RecordTicket(key);
            await Assert.ThrowsAsync<UniqueConstraintViolationException>(() => factory.InTransactionAsync(services =>
            {
                services.GetRequiredService<IHelpdeskRequestRepository>().Add(second);
                return Task.CompletedTask;
            }));
        }
        finally
        {
            await RemoveAsync(first.Id, []);
        }
    }

    [Fact]
    public async Task The_classification_is_saved_with_its_options_in_jsonb_and_the_dispatch_reads_it_back()
    {
        var request = NewRequest(Guid.CreateVersion7(), []);
        var operation = Guid.CreateVersion7();
        var requestedAt = new DateTime(2026, 12, 5, 13, 0, 0, DateTimeKind.Utc);
        var options = new HelpdeskClassificationOptions(
            [new("10001", "Formularios", "Cargar, \"guardar\" y publicar: ñandú y 🙂."), new("10002", "Usuarios", "")],
            [new("3", "Medium", "Molesta, pero hay otra forma de hacerlo.")]);
        try
        {
            Assert.True(request.RequestClassification(operation, options, requestedAt).IsSuccess);
            await factory.InTransactionAsync(services =>
            {
                services.GetRequiredService<IHelpdeskRequestRepository>().Add(request);
                return Task.CompletedTask;
            });

            await factory.InTransactionAsync(async services =>
            {
                var requested = await services.GetRequiredService<IHelpdeskRequestRepository>().GetForDispatchAsync(request.Id, Ct);
                Assert.NotNull(requested);
                Assert.Equal(
                    (HelpdeskClassificationState.Requested, (Guid?)operation, (DateTime?)requestedAt),
                    (requested.ClassificationState, requested.ClassificationOperationId, requested.ClassificationRequestedAtUtc));
                Assert.NotNull(requested.ClassificationOptions);
                Assert.Equal(options.Components, requested.ClassificationOptions.Components);
                Assert.Equal(options.Priorities, requested.ClassificationOptions.Priorities);
                Assert.True(requested.Classify("10002", "3", "Es un problema de ingreso.").IsSuccess);
            });

            var classified = await factory.ExecuteScopeAsync(services =>
                services.GetRequiredService<IHelpdeskRequestRepository>().GetAsync(request.Id, Ct));
            Assert.NotNull(classified);
            Assert.Equal(
                (HelpdeskClassificationState.Classified, "10002", "Usuarios", "3", "Medium", "Es un problema de ingreso."),
                (classified.ClassificationState, classified.ClassificationComponentId, classified.ClassificationComponentName,
                    classified.ClassificationPriorityId, classified.ClassificationPriorityName, classified.ClassificationReason));
            Assert.Null(classified.UnclassifiedReason);

            await factory.InTransactionAsync(async services =>
            {
                var rejected = await services.GetRequiredService<IHelpdeskRequestRepository>().GetForDispatchAsync(request.Id, Ct);
                Assert.True(rejected!.MarkUnclassified(HelpdeskUnclassifiedReason.JiraRejected).IsSuccess);
            });

            var unclassified = await factory.ExecuteScopeAsync(services =>
                services.GetRequiredService<IHelpdeskRequestRepository>().GetAsync(request.Id, Ct));
            Assert.NotNull(unclassified);
            Assert.Equal(
                (HelpdeskClassificationState.Unclassified, (HelpdeskUnclassifiedReason?)HelpdeskUnclassifiedReason.JiraRejected, (string?)null, (string?)null),
                (unclassified.ClassificationState, unclassified.UnclassifiedReason, unclassified.ClassificationComponentId, unclassified.ClassificationReason));
            Assert.Equal(operation, unclassified.ClassificationOperationId);
            Assert.Equal(options.Components, unclassified.ClassificationOptions!.Components);
        }
        finally
        {
            await RemoveAsync(request.Id, []);
        }
    }

    [Fact]
    public async Task A_request_saved_without_the_classification_columns_by_the_previous_version_reads_as_undecided()
    {
        var requestId = Guid.CreateVersion7();
        try
        {
            await factory.ExecuteScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO "HelpdeskRequests"
                    ("Id", "Type", "Title", "Description", "RequesterUserId", "RequesterName", "RequesterEmail",
                     "ScreenName", "ScreenPath", "AppVersion", "State", "Attempts", "LastAttemptUncertain", "CreatedAtUtc")
                VALUES
                    ({requestId}, 'Problem', 'No guarda', 'Al tocar Guardar falla.', {Guid.CreateVersion7()}, 'Ana Pruebas', 'ana@example.com',
                     'Pedidos', '/orders', 'abc1234', 'Sending', 0, FALSE, {DateTime.UnixEpoch})
                """,
                Ct));

            var saved = await factory.ExecuteScopeAsync(services =>
                services.GetRequiredService<IHelpdeskRequestRepository>().GetAsync(requestId, Ct));

            Assert.NotNull(saved);
            Assert.Equal(HelpdeskClassificationState.Undecided, saved.ClassificationState);
            Assert.Null(saved.ClassificationOperationId);
            Assert.Null(saved.ClassificationOptions);
            Assert.Null(saved.UnclassifiedReason);
        }
        finally
        {
            await RemoveAsync(requestId, []);
        }
    }

    [Fact]
    public async Task The_classification_reader_finds_the_options_saved_with_the_request_and_null_without_them()
    {
        var requested = NewRequest(Guid.CreateVersion7(), []);
        var undecided = NewRequest(Guid.CreateVersion7(), []);
        var options = new HelpdeskClassificationOptions(
            [new("10001", "Formularios", "Cargar y publicar: \"ñandú\" 🙂.")],
            [new("2", "High", ""), new("3", "Medium", "Molesta, pero hay otra forma de hacerlo.")]);
        try
        {
            Assert.True(requested.RequestClassification(Guid.CreateVersion7(), options, new DateTime(2026, 12, 5, 13, 0, 0, DateTimeKind.Utc)).IsSuccess);
            await factory.InTransactionAsync(services =>
            {
                var repository = services.GetRequiredService<IHelpdeskRequestRepository>();
                repository.Add(requested);
                repository.Add(undecided);
                return Task.CompletedTask;
            });

            var (found, none, missing) = await factory.ExecuteScopeAsync(async services =>
            {
                var reader = services.GetRequiredService<IHelpdeskClassificationReader>();
                return (await reader.FindOptionsAsync(requested.Id, Ct), await reader.FindOptionsAsync(undecided.Id, Ct),
                    await reader.FindOptionsAsync(Guid.CreateVersion7(), Ct));
            });

            Assert.NotNull(found);
            Assert.Equal(options.Components, found.Components);
            Assert.Equal(options.Priorities, found.Priorities);
            Assert.Null(none);
            Assert.Null(missing);
        }
        finally
        {
            await RemoveAsync(requested.Id, []);
            await RemoveAsync(undecided.Id, []);
        }
    }

    [Fact]
    public async Task A_query_keeps_the_ticket_status_the_news_and_the_support_comments_and_drops_the_ones_gone_from_jira()
    {
        var request = NewRequest(Guid.CreateVersion7(), []);
        var key = "SOP-" + Random.Shared.Next(1, int.MaxValue);
        request.RecordTicket(key);
        request.MarkReceived();
        var written = new DateTime(2026, 12, 2, 13, 0, 0, DateTimeKind.Utc);
        try
        {
            await factory.InTransactionAsync(services =>
            {
                services.GetRequiredService<IHelpdeskRequestRepository>().Add(request);
                return Task.CompletedTask;
            });

            await SyncAsync(key, HelpdeskTicketStatus.InProgress,
                [new("10001", "Lo estamos viendo.", written), new("10002", "¿Pasa siempre?", written.AddMinutes(1))], written.AddMinutes(2));
            await SyncAsync(key, HelpdeskTicketStatus.InProgress, [new("10002", "¿Te pasa siempre?", written.AddMinutes(1))], written.AddMinutes(3));

            var saved = Assert.Single(await factory.ExecuteScopeAsync(services =>
                services.GetRequiredService<IHelpdeskRequestRepository>().ListForSyncAsync([key], Ct)));
            Assert.Equal((HelpdeskTicketStatus.InProgress, written.AddMinutes(3)), (saved.TicketStatus, saved.NewsAtUtc));
            var comment = Assert.Single(saved.SupportComments);
            Assert.Equal(("10002", "¿Te pasa siempre?", written.AddMinutes(1)), (comment.JiraCommentId, comment.Text, comment.WrittenAtUtc));
        }
        finally
        {
            await RemoveAsync(request.Id, []);
        }
    }

    [Fact]
    public async Task A_reply_is_saved_for_its_request_and_goes_away_with_it()
    {
        var request = NewRequest(Guid.CreateVersion7(), []);
        request.RecordTicket("SOP-" + Random.Shared.Next(1, int.MaxValue));
        request.MarkReceived();
        var reply = HelpdeskReply.Create(request, request.RequesterUserId!.Value, request.RequesterName, "Sí, pasa siempre.", DateTime.UnixEpoch).Value;
        await factory.InTransactionAsync(services =>
        {
            services.GetRequiredService<IHelpdeskRequestRepository>().Add(request);
            services.GetRequiredService<IHelpdeskReplyRepository>().Add(reply);
            return Task.CompletedTask;
        });

        var saved = await factory.ExecuteScopeAsync(services => services.GetRequiredService<IHelpdeskReplyRepository>().GetAsync(reply.Id, Ct));
        await RemoveAsync(request.Id, []);
        var removed = await factory.ExecuteScopeAsync(services => services.GetRequiredService<IHelpdeskReplyRepository>().GetAsync(reply.Id, Ct));

        Assert.NotNull(saved);
        Assert.Equal((request.Id, request.TicketKey, "Ana Pruebas", "Sí, pasa siempre.", HelpdeskReplyState.Sending, factory.Clock.GetUtcNow().UtcDateTime),
            (saved.RequestId, saved.TicketKey, saved.AuthorName, saved.Text, saved.State, saved.CreatedAtUtc));
        Assert.Null(removed);
    }

    [Fact]
    public async Task Saving_identical_helpdesk_settings_neither_inserts_at_revision_zero_nor_increments_revision_when_stored()
    {
        try
        {
            await factory.ExecuteDbContextAsync(db =>
                db.Database.ExecuteSqlRawAsync($"DELETE FROM \"HelpdeskSettings\" WHERE \"Id\" = '{HelpdeskSettings.SingletonIdValue}'", Ct));

            var defaults = await factory.ExecuteScopeAsync(services =>
                services.GetRequiredService<IHelpdeskSettingsService>().UpdateAsync(new UpdateHelpdeskSettingsRequest(0, 100, 5, 90, 7), Ct));
            Assert.True(defaults.IsSuccess);
            Assert.Equal(0, defaults.Value.Revision);
            Assert.False(await factory.ExecuteDbContextAsync(db => db.Set<HelpdeskSettings>().AnyAsync(Ct)));

            var firstSave = await factory.ExecuteScopeAsync(services =>
                services.GetRequiredService<IHelpdeskSettingsService>().UpdateAsync(new UpdateHelpdeskSettingsRequest(0, 80, 5, 90, 7), Ct));
            Assert.True(firstSave.IsSuccess);
            Assert.Equal(1, firstSave.Value.Revision);

            var modifiedBefore = await factory.ExecuteDbContextAsync(db =>
                db.Set<HelpdeskSettings>().AsNoTracking().Select(row => row.ModifiedAtUtc).SingleAsync(Ct));
            factory.Clock.Advance(TimeSpan.FromMinutes(5));

            var sameSave = await factory.ExecuteScopeAsync(services =>
                services.GetRequiredService<IHelpdeskSettingsService>().UpdateAsync(new UpdateHelpdeskSettingsRequest(1, 80, 5, 90, 7), Ct));
            Assert.True(sameSave.IsSuccess);
            Assert.Equal(1, sameSave.Value.Revision);
            Assert.Equal(modifiedBefore, await factory.ExecuteDbContextAsync(db =>
                db.Set<HelpdeskSettings>().AsNoTracking().Select(row => row.ModifiedAtUtc).SingleAsync(Ct)));
        }
        finally
        {
            await factory.ExecuteDbContextAsync(db =>
                db.Database.ExecuteSqlRawAsync($"DELETE FROM \"HelpdeskSettings\" WHERE \"Id\" = '{HelpdeskSettings.SingletonIdValue}'", Ct));
        }
    }

    [Fact]
    public async Task The_migration_seeds_the_only_sync_row_and_a_query_takes_it_inside_its_transaction()
    {
        var sync = await factory.InTransactionAsync(services => services.GetRequiredService<IHelpdeskSyncRepository>().GetLockedAsync(Ct));

        Assert.Equal(HelpdeskSync.SingletonId, sync.Id);
        await Assert.ThrowsAsync<InvalidOperationException>(() => factory.ExecuteScopeAsync(services =>
            services.GetRequiredService<IHelpdeskSyncRepository>().GetLockedAsync(Ct)));
    }

    [Fact]
    public async Task Followers_adhesions_and_search_text_are_saved_enforced_by_database_and_deleted_with_the_request()
    {
        var requester = Guid.CreateVersion7();
        var follower = Guid.CreateVersion7();
        var request = HelpdeskRequest.Create(
            HelpdeskRequestType.Problem,
            "¡Los totales del Tablero no dan!",
            "En el año 2026 falla el camión en pingüino.",
            requester,
            "Ana Pruebas",
            "ana@example.com",
            "Pedidos",
            "/orders",
            null,
            "abc1234",
            [],
            DateTime.UnixEpoch).Value;
        var key = "SOP-" + Random.Shared.Next(1, int.MaxValue);
        request.RecordTicket(key);
        request.MarkReceived();
        var adhesion = request.Join(
            follower,
            "Luis Pruebas",
            "luis@example.com",
            "Respuestas",
            "/forms/1/responses",
            "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01",
            "def5678",
            "En el listado también pasa.",
            DateTime.UnixEpoch).Value;

        try
        {
            await factory.InTransactionAsync(services =>
            {
                services.GetRequiredService<IHelpdeskRequestRepository>().Add(request);
                services.GetRequiredService<IHelpdeskReplyRepository>().Add(adhesion);
                return Task.CompletedTask;
            });

            var savedRequest = await factory.ExecuteScopeAsync(services =>
                services.GetRequiredService<IHelpdeskRequestRepository>().GetAsync(request.Id, Ct));
            Assert.NotNull(savedRequest);
            Assert.Equal("¡los totales del tablero no dan! en el ano 2026 falla el camion en pinguino.", savedRequest.SearchText);
            var savedFollower = Assert.Single(savedRequest.Followers);
            Assert.Equal((request.Id, follower, (DateTime?)null), (savedFollower.RequestId, savedFollower.UserId, savedFollower.NewsAtUtc));

            var syncedAt = new DateTime(2026, 12, 3, 10, 0, 0, DateTimeKind.Utc);
            await SyncAsync(key, HelpdeskTicketStatus.InProgress, [new("20001", "Lo revisamos.", syncedAt)], syncedAt);

            var reloaded = await factory.ExecuteScopeAsync(services =>
                services.GetRequiredService<IHelpdeskRequestRepository>().GetAsync(request.Id, Ct));
            Assert.Equal(syncedAt, Assert.Single(reloaded!.Followers).NewsAtUtc);

            var duplicate = await Assert.ThrowsAsync<PostgresException>(() => factory.InTransactionAsync(async services =>
            {
                var db = services.GetRequiredService<ApplicationDbContext>();
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"INSERT INTO \"HelpdeskRequestFollowers\" (\"Id\", \"RequestId\", \"UserId\") VALUES ({Guid.CreateVersion7()}, {request.Id}, {follower})",
                    Ct);
            }));
            Assert.Equal(("23505", "IX_HelpdeskRequestFollowers_RequestId_UserId"), (duplicate.SqlState, duplicate.ConstraintName));

            var savedAdhesion = await factory.ExecuteScopeAsync(services =>
                services.GetRequiredService<IHelpdeskReplyRepository>().GetAsync(adhesion.Id, Ct));
            Assert.NotNull(savedAdhesion);
            Assert.Equal(
                (HelpdeskReplyKind.MeToo, follower, "Luis Pruebas", "luis@example.com", "Respuestas", "/forms/1/responses",
                    "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01", "def5678", "En el listado también pasa."),
                (savedAdhesion.Kind, savedAdhesion.AuthorUserId, savedAdhesion.AuthorName, savedAdhesion.AuthorEmail,
                    savedAdhesion.ScreenName, savedAdhesion.ScreenPath, savedAdhesion.LastTraceId, savedAdhesion.AppVersion, savedAdhesion.Text));
        }
        finally
        {
            await RemoveAsync(request.Id, []);
        }

        var remainingFollowers = await factory.ExecuteDbContextAsync(db =>
            db.Set<HelpdeskRequestFollower>().CountAsync(row => row.RequestId == request.Id, Ct));
        Assert.Equal(0, remainingFollowers);
    }

    [Fact]
    public async Task Migrating_existing_requests_and_replies_backfills_search_text_and_reply_author_and_kind()
    {
        const string before = "20261204014527_AddWhatsAppAssistantSupportCase";
        await using var database = factory.WithWebHostBuilder(builder => builder.UseSetting(
            $"ConnectionStrings:{InfrastructureSetup.DatabaseConnectionName}", factory.NewDatabaseConnectionString("helpdesksimilar")));
        await using var scope = database.Services.CreateAsyncScope();
        await using var dbContext = new ApplicationDbContext(scope.ServiceProvider.GetRequiredService<DbContextOptions<ApplicationDbContext>>());
        var migrator = dbContext.GetService<IMigrator>();
        var requestId = Guid.CreateVersion7();
        var requester = Guid.CreateVersion7();
        var replyId = Guid.CreateVersion7();
        var createdAt = new DateTime(2026, 12, 2, 15, 0, 0, DateTimeKind.Utc);

        try
        {
            await migrator.MigrateAsync(before, Ct);
            await dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO "HelpdeskRequests"
                    ("Id", "Type", "Origin", "Title", "Description", "RequesterUserId", "RequesterName", "RequesterEmail",
                     "ScreenName", "ScreenPath", "AppVersion", "State", "TicketKey", "TicketNumber", "Attempts", "LastAttemptUncertain", "CreatedAtUtc")
                VALUES
                    ({requestId}, 'Problem', 'App', '¡Año de CAMIÓN!', 'Falla la contraseña en pingüino.', {requester}, 'Ana Pruebas', 'ana@example.com',
                     'Pedidos', '/orders', 'abc1234', 'Received', 'SOP-501', 501, 0, FALSE, {createdAt})
                """,
                Ct);
            await dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO "HelpdeskReplies"
                    ("Id", "RequestId", "TicketKey", "AuthorName", "Text", "State", "Attempts", "LastAttemptUncertain", "CreatedAtUtc")
                VALUES
                    ({replyId}, {requestId}, 'SOP-501', 'Ana Pruebas', 'Sigue igual.', 'Sent', 0, FALSE, {createdAt})
                """,
                Ct);

            await migrator.MigrateAsync(cancellationToken: Ct);

            var migratedRequest = await dbContext.Set<HelpdeskRequest>().AsNoTracking().SingleAsync(x => x.Id == requestId, Ct);
            var migratedReply = await dbContext.Set<HelpdeskReply>().AsNoTracking().SingleAsync(x => x.Id == replyId, Ct);

            Assert.Equal("¡ano de camion! falla la contrasena en pinguino.", migratedRequest.SearchText);
            Assert.Equal((HelpdeskReplyKind.Reply, requester), (migratedReply.Kind, migratedReply.AuthorUserId));
            Assert.Null(migratedReply.AuthorEmail);
        }
        finally
        {
            await dbContext.Database.EnsureDeletedAsync(Ct);
        }
    }

    [Fact]
    public async Task Going_back_before_the_channel_origin_refuses_while_a_request_came_from_a_channel_and_without_one_goes_back_and_up_again()
    {
        const string migration = "20261203183830_AddHelpdeskChannelRequestOrigin";
        await using var database = factory.WithWebHostBuilder(builder => builder.UseSetting(
            $"ConnectionStrings:{InfrastructureSetup.DatabaseConnectionName}", factory.NewDatabaseConnectionString("helpdeskorigin")));
        await using var scope = database.Services.CreateAsyncScope();
        await using var dbContext = new ApplicationDbContext(scope.ServiceProvider.GetRequiredService<DbContextOptions<ApplicationDbContext>>());
        var migrator = dbContext.GetService<IMigrator>();
        var migrations = dbContext.Database.GetMigrations().ToList();
        var previous = migrations[migrations.IndexOf(migration) - 1];
        var requestId = Guid.CreateVersion7();
        var proposalId = Guid.CreateVersion7();
        var createdAt = new DateTime(2026, 12, 3, 19, 0, 0, DateTimeKind.Utc);

        try
        {
            await migrator.MigrateAsync(migration, Ct);
            await dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO "HelpdeskRequests"
                    ("Id", "Type", "Origin", "ProposalId", "Title", "Description", "RequesterUserId", "RequesterName", "RequesterEmail",
                     "ScreenName", "ScreenPath", "AppVersion", "State", "Attempts", "LastAttemptUncertain", "CreatedAtUtc")
                VALUES
                    ({requestId}, 'Problem', 'WhatsApp', {proposalId}, 'No guarda el filtro', 'Queda cargando.', {Guid.CreateVersion7()},
                     'Ana Pruebas', 'ana@example.com', '', '', 'abc1234', 'Sending', 0, FALSE, {createdAt})
                """,
                Ct);

            // The previous schema has no origin nor proposal: going back would lose that the request came from a chat.
            var refused = await Assert.ThrowsAsync<PostgresException>(() => migrator.MigrateAsync(previous, Ct));
            Assert.Equal("P0001", refused.SqlState);
            Assert.Contains(migration, await dbContext.Database.GetAppliedMigrationsAsync(Ct));
            Assert.Equal(1, await dbContext.Database
                .SqlQuery<int>($"""SELECT COUNT(*)::int AS "Value" FROM "HelpdeskRequests" WHERE "Origin" = 'WhatsApp' AND "ProposalId" = {proposalId}""")
                .SingleAsync(Ct));

            await dbContext.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM "HelpdeskRequests" WHERE "Id" = {requestId}""", Ct);
            await migrator.MigrateAsync(previous, Ct);
            Assert.DoesNotContain(migration, await dbContext.Database.GetAppliedMigrationsAsync(Ct));

            await migrator.MigrateAsync(cancellationToken: Ct);
            Assert.False(dbContext.Database.HasPendingModelChanges());
        }
        finally
        {
            await dbContext.Database.EnsureDeletedAsync(Ct);
        }
    }

    [Fact]
    public async Task Requests_closed_before_the_closure_date_get_their_best_date_and_the_daily_pass_deletes_them()
    {
        const string closure = "20261203123233_AddHelpdeskRequestClosureAndDeletedStatus";
        await using var database = factory.WithWebHostBuilder(builder => builder.UseSetting(
            $"ConnectionStrings:{InfrastructureSetup.DatabaseConnectionName}", factory.NewDatabaseConnectionString("helpdeskclosedbefore")));
        await using var scope = database.Services.CreateAsyncScope();
        await using var dbContext = new ApplicationDbContext(scope.ServiceProvider.GetRequiredService<DbContextOptions<ApplicationDbContext>>());
        var migrator = dbContext.GetService<IMigrator>();
        var (closedBefore, open, closedWithDate) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        var createdAt = new DateTime(2024, 11, 2, 15, 0, 0, DateTimeKind.Utc);
        var lastChange = new DateTime(2025, 1, 10, 9, 30, 0, DateTimeKind.Utc);
        var closedAt = new DateTime(2025, 1, 5, 8, 0, 0, DateTimeKind.Utc);

        try
        {
            await migrator.MigrateAsync(closure, Ct);
            foreach (var (id, status, closed) in new[] { (closedBefore, "Done", (DateTime?)null), (open, "InProgress", null), (closedWithDate, "Done", closedAt) })
            {
                var ticketKey = "SOP-" + id.ToString("N")[^8..];
                await dbContext.Database.ExecuteSqlInterpolatedAsync(
                    $"""
                    INSERT INTO "HelpdeskRequests"
                        ("Id", "Type", "Title", "Description", "RequesterUserId", "RequesterName", "RequesterEmail", "ScreenName", "ScreenPath",
                         "AppVersion", "State", "TicketKey", "TicketStatus", "Attempts", "LastAttemptUncertain", "CreatedAtUtc", "ModifiedAtUtc",
                         "ClosedAtUtc")
                    VALUES
                        ({id}, 'Improvement', 'Exportar a planilla', 'Quisiera bajar la lista.', {Guid.CreateVersion7()}, 'Ana Pruebas',
                         'ana@example.com', 'Pedidos', '/orders', 'abc1234', 'Received', {ticketKey}, {status}, 0, FALSE, {createdAt},
                         {lastChange}, {closed})
                    """,
                    Ct);
            }

            await migrator.MigrateAsync(cancellationToken: Ct);

            var dates = await dbContext.Set<HelpdeskRequest>().AsNoTracking()
                .ToDictionaryAsync(request => request.Id, request => request.ClosedAtUtc, Ct);
            Assert.Equal(((DateTime?)lastChange, (DateTime?)null, (DateTime?)closedAt), (dates[closedBefore], dates[open], dates[closedWithDate]));

            await using (var purge = database.Services.CreateAsyncScope())
            {
                Assert.True((await purge.ServiceProvider.GetRequiredService<IHelpdeskClosedRequestRetentionService>().PurgeBatchAsync(Ct)).IsSuccess);
            }

            Assert.Equal([open], await dbContext.Set<HelpdeskRequest>().AsNoTracking().Select(request => request.Id).ToListAsync(Ct));
        }
        finally
        {
            await dbContext.Database.EnsureDeletedAsync(Ct);
        }
    }

    private Task SyncAsync(string key, HelpdeskTicketStatus status, IReadOnlyList<HelpdeskSupportCommentContent> comments, DateTime nowUtc) =>
        factory.InTransactionAsync(async services =>
        {
            var request = Assert.Single(await services.GetRequiredService<IHelpdeskRequestRepository>().ListForSyncAsync([key], Ct));
            request.SyncTicket(status, comments, nowUtc);
        });

    private static HelpdeskRequest NewRequest(Guid requester, IReadOnlyList<Guid> files, Guid? videoFileId = null) =>
        HelpdeskRequest.Create(
            HelpdeskRequestType.Improvement,
            "Exportar a planilla",
            "Quisiera bajar la lista de pedidos.",
            requester,
            "Ana Pruebas",
            "ana@example.com",
            "Pedidos",
            "/orders",
            null,
            "abc1234",
            files,
            DateTime.UnixEpoch,
            videoFileId).Value;

    private static StoredFile NewFile(Guid owner)
    {
        var key = "tests/helpdesk/" + Guid.CreateVersion7().ToString("N");
        return StoredFile.Create(owner, "captura.png", "image/png", 10, new string('0', 64), key, null);
    }

    private Task RemoveAsync(Guid requestId, IReadOnlyCollection<StoredFile> files) => factory.InTransactionAsync(async services =>
    {
        var dbContext = services.GetRequiredService<ApplicationDbContext>();
        var request = await dbContext.Set<HelpdeskRequest>().Include(x => x.Attachments).SingleOrDefaultAsync(x => x.Id == requestId, Ct);
        if (request is not null)
        {
            dbContext.Remove(request);
            await dbContext.SaveChangesAsync(Ct);
        }

        var ids = files.Select(file => file.Id).ToArray();
        dbContext.RemoveRange(await dbContext.Set<StoredFile>().Where(file => ids.Contains(file.Id)).ToListAsync(Ct));
    });
}
