using System.Globalization;
using System.Net;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Notifications;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Notifications;
using ArquitecturaBase.Domain.Authorization;
using ArquitecturaBase.Domain.Notifications;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.Users;
using ArquitecturaBase.Domain.ValueObjects;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace ArquitecturaBase.Api.IntegrationTests.LiveNotices;

[Collection(ApiTestGroup.Name)]
public sealed class LiveNoticesEndpointsTests(ApiFactory factory)
{
    private const string TestNoticeType = "users.changed";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Rejects_anonymous_and_unknown_users_with_problem_details_and_streams_uncompressed_ready_frame_for_active_user()
    {
        var userId = await CreateUserWithPermissionsAsync();
        using var client = factory.CreateClient();

        using var anonymous = await client.GetAsync(new Uri("/api/live-notices", UriKind.Relative), HttpCompletionOption.ResponseHeadersRead, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        var anonymousProblem = await anonymous.ReadJsonAsync();
        Assert.False(string.IsNullOrWhiteSpace(anonymousProblem.GetProperty("traceId").GetString()));

        using var unknownReq = AuthenticatedGet("/api/live-notices", Guid.CreateVersion7());
        using var unknown = await client.SendAsync(unknownReq, HttpCompletionOption.ResponseHeadersRead, Ct);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        var unknownProblem = await unknown.ReadJsonAsync();
        Assert.Equal(UserErrors.NotFoundCode, unknownProblem.GetProperty("code").GetString());

        using var sseCts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        using var sseReq = AuthenticatedGet("/api/live-notices", userId);
        sseReq.Headers.AcceptEncoding.ParseAdd("br");
        sseReq.Headers.AcceptEncoding.ParseAdd("gzip");

        using var sseRes = await client.SendAsync(sseReq, HttpCompletionOption.ResponseHeadersRead, sseCts.Token);
        Assert.Equal(HttpStatusCode.OK, sseRes.StatusCode);
        Assert.Equal("text/event-stream", sseRes.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain("br", sseRes.Content.Headers.ContentEncoding, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("gzip", sseRes.Content.Headers.ContentEncoding, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("no-cache", sseRes.Headers.CacheControl?.ToString() ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("no-store", sseRes.Headers.CacheControl?.ToString() ?? string.Empty, StringComparison.OrdinalIgnoreCase);

        await using var reader = await SseStreamReader.OpenAsync(sseRes, Ct, sseCts);
        var ready = await reader.ReadNextEventAsync(Ct);
        Assert.Equal("ready", ready.Event);
        Assert.Equal("3000", ready.Retry);
        // M14: where the tab resumes on its next reconnection, and that this one started from scratch.
        using var readyJson = JsonDocument.Parse(ready.Data);
        Assert.Equal(1, readyJson.RootElement.GetProperty("v").GetInt32());
        Assert.Matches("^[0-9a-f]{32}$", readyJson.RootElement.GetProperty("epoch").GetString());
        Assert.False(readyJson.RootElement.GetProperty("resumed").GetBoolean());
        Assert.True(readyJson.RootElement.GetProperty("last").GetInt64() >= 0);
    }

    [Fact]
    public async Task A_tab_that_reconnects_with_last_event_id_resumes_instead_of_starting_over()
    {
        var userId = await CreateUserWithPermissionsAsync(Permissions.Users.Read);
        using var client = factory.CreateClient();

        string resumeFrom;
        using (var firstCts = CancellationTokenSource.CreateLinkedTokenSource(Ct))
        using (var firstReq = AuthenticatedGet("/api/live-notices", userId))
        using (var firstRes = await client.SendAsync(firstReq, HttpCompletionOption.ResponseHeadersRead, firstCts.Token))
        {
            await using var reader = await SseStreamReader.OpenAsync(firstRes, Ct, firstCts);
            using var ready = JsonDocument.Parse((await reader.ReadNextEventAsync(Ct)).Data);
            resumeFrom = $"{ready.RootElement.GetProperty("epoch").GetString()}.{ready.RootElement.GetProperty("last").GetInt64()}";
        }

        using var secondCts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        using var secondReq = AuthenticatedGet("/api/live-notices", userId);
        secondReq.Headers.Add("Last-Event-ID", resumeFrom);
        using var secondRes = await client.SendAsync(secondReq, HttpCompletionOption.ResponseHeadersRead, secondCts.Token);
        await using var second = await SseStreamReader.OpenAsync(secondRes, Ct, secondCts);
        using var resumed = JsonDocument.Parse((await second.ReadNextEventAsync(Ct)).Data);
        Assert.True(resumed.RootElement.GetProperty("resumed").GetBoolean());
    }

    [Fact]
    public async Task Delivers_notices_only_after_commit_and_discards_them_on_rollback_or_exception()
    {
        await using var host = WithTestNoticeSource();
        var viewerId = await CreateUserWithPermissionsAsync(Permissions.Users.Read);
        using var client = host.CreateClient();

        using var sseCts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        using var sseReq = AuthenticatedGet("/api/live-notices", viewerId);
        using var sseRes = await client.SendAsync(sseReq, HttpCompletionOption.ResponseHeadersRead, sseCts.Token);
        await using var reader = await SseStreamReader.OpenAsync(sseRes, Ct, sseCts);
        Assert.Equal("ready", (await reader.ReadNextEventAsync(Ct)).Event);

        // Fuera de una unidad de trabajo no se puede publicar.
        await using (var bareScope = host.Services.CreateAsyncScope())
        {
            var bareOutbox = bareScope.ServiceProvider.GetRequiredService<ILiveNoticeOutbox>();
            Assert.Throws<InvalidOperationException>(() => bareOutbox.Publish(LiveNotice.Permitted(TestNoticeType, Guid.CreateVersion7())));
        }

        // Rollback por Result fallido (CommitPolicy.OnSuccess): no sale ningún aviso.
        var rolledBackId = Guid.CreateVersion7();
        await using (var failedScope = host.Services.CreateAsyncScope())
        {
            var uow = failedScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var liveNotices = failedScope.ServiceProvider.GetRequiredService<ILiveNoticeOutbox>();

            var failed = await uow.ExecuteInTransactionAsync(_ =>
            {
                liveNotices.Publish(LiveNotice.Permitted(TestNoticeType, rolledBackId));
                return Task.FromResult(Result.Failure(UserErrors.NotFound));
            }, CommitPolicy.OnSuccess, Ct);

            Assert.True(failed.IsFailure);
        }

        // Rollback por excepción durante la unidad de trabajo: tampoco sale ningún aviso.
        var crashedId = Guid.CreateVersion7();
        await using (var throwingScope = host.Services.CreateAsyncScope())
        {
            var uow = throwingScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var liveNotices = throwingScope.ServiceProvider.GetRequiredService<ILiveNoticeOutbox>();

            await Assert.ThrowsAsync<InvalidOperationException>(() => uow.ExecuteInTransactionAsync<Result>(_ =>
            {
                liveNotices.Publish(LiveNotice.Permitted(TestNoticeType, crashedId));
                throw new InvalidOperationException("Simulated failure before commit.");
            }, CommitPolicy.OnSuccess, Ct));
        }

        // Commit exitoso: llega solo el aviso confirmado.
        var committedId = Guid.CreateVersion7();
        await using (var committedScope = host.Services.CreateAsyncScope())
        {
            var uow = committedScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var liveNotices = committedScope.ServiceProvider.GetRequiredService<ILiveNoticeOutbox>();

            var succeeded = await uow.ExecuteInTransactionAsync(_ =>
            {
                liveNotices.Publish(LiveNotice.Permitted(TestNoticeType, committedId));
                liveNotices.Publish(LiveNotice.Permitted(TestNoticeType, committedId));
                return Task.FromResult(Result.Success());
            }, CommitPolicy.OnSuccess, Ct);

            Assert.True(succeeded.IsSuccess);
        }

        var notice = await reader.ReadNextEventAsync(Ct);
        Assert.Equal("notice", notice.Event);
        using var json = JsonDocument.Parse(notice.Data);
        Assert.Equal(TestNoticeType, json.RootElement.GetProperty("type").GetString());
        Assert.Equal(committedId, json.RootElement.GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Enforces_permissions_reloads_live_grants_on_role_change_and_closes_stream_when_account_is_deactivated()
    {
        await using var host = WithTestNoticeSource();
        var (permittedId, roleId, roleName) = await CreateUserAndRoleAsync(Permissions.Users.Read);
        var unpermittedId = await CreateUserWithPermissionsAsync();

        using var client = host.CreateClient();
        using var permittedCts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        using var unpermittedCts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        using var permittedRes = await client.SendAsync(AuthenticatedGet("/api/live-notices", permittedId), HttpCompletionOption.ResponseHeadersRead, permittedCts.Token);
        using var unpermittedRes = await client.SendAsync(AuthenticatedGet("/api/live-notices", unpermittedId), HttpCompletionOption.ResponseHeadersRead, unpermittedCts.Token);

        await using var permittedReader = await SseStreamReader.OpenAsync(permittedRes, Ct, permittedCts);
        await using var unpermittedReader = await SseStreamReader.OpenAsync(unpermittedRes, Ct, unpermittedCts);
        Assert.Equal("ready", (await permittedReader.ReadNextEventAsync(Ct)).Event);
        Assert.Equal("ready", (await unpermittedReader.ReadNextEventAsync(Ct)).Event);

        var firstTarget = Guid.CreateVersion7();
        await PublishCommittedAsync(host.Services, LiveNotice.Permitted(TestNoticeType, firstTarget));

        var received = await permittedReader.ReadNextEventAsync(Ct);
        Assert.Equal("notice", received.Event);
        Assert.Contains(firstTarget.ToString("D", CultureInfo.InvariantCulture), received.Data, StringComparison.OrdinalIgnoreCase);

        // Quitar el permiso del rol recarga permisos en caliente y avisa system.permissions.
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var roles = scope.ServiceProvider.GetRequiredService<IRoleRepository>();
            await uow.ExecuteInTransactionAsync(async token =>
            {
                await roles.UpdateAsync(roleId, roleName, null, [], token);
                return Result.Success();
            }, CommitPolicy.OnSuccess, Ct);
        }

        var permChanged = await permittedReader.ReadNextEventAsync(Ct);
        Assert.Equal("notice", permChanged.Event);
        using (var permJson = JsonDocument.Parse(permChanged.Data))
        {
            Assert.Equal(SystemLiveNotices.Permissions, permJson.RootElement.GetProperty("type").GetString());
            Assert.Equal(JsonValueKind.Null, permJson.RootElement.GetProperty("id").ValueKind);
        }

        // Con el permiso ya revocado, un nuevo aviso restringido no le llega; un aviso directo a su usuario sí, demostrando orden.
        var forbiddenId = Guid.CreateVersion7();
        var directMarkerId = Guid.CreateVersion7();
        await PublishCommittedAsync(
            host.Services,
            LiveNotice.Permitted(TestNoticeType, forbiddenId),
            LiveNotice.ForUser(TestNoticeType, permittedId, directMarkerId),
            LiveNotice.ForUser(TestNoticeType, unpermittedId, directMarkerId));

        var afterRevoke = await permittedReader.ReadNextEventAsync(Ct);
        Assert.Contains(directMarkerId.ToString("D", CultureInfo.InvariantCulture), afterRevoke.Data, StringComparison.OrdinalIgnoreCase);

        // El usuario sin permiso nunca recibió firstTarget ni forbiddenId, y tampoco system.permissions: el rol cambió, pero sus
        // permisos no, así que no relee /api/me (M14). Su primer aviso es directMarkerId.
        var unpermittedFirst = await unpermittedReader.ReadNextEventAsync(Ct);
        Assert.Contains(directMarkerId.ToString("D", CultureInfo.InvariantCulture), unpermittedFirst.Data, StringComparison.OrdinalIgnoreCase);

        // Desactivar la cuenta cierra la conexión SSE activa en el acto.
        await using (var deactivateScope = host.Services.CreateAsyncScope())
        {
            var uow = deactivateScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var users = deactivateScope.ServiceProvider.GetRequiredService<IUserRepository>();
            await uow.ExecuteInTransactionAsync(async token =>
            {
                await users.SetActiveAsync(permittedId, isActive: false, token);
                return Result.Success();
            }, CommitPolicy.OnSuccess, Ct);
        }

        Assert.Null(await permittedReader.TryReadNextEventAsync(Ct));
    }

    [Fact]
    public async Task Exempts_streams_from_short_request_concurrency_evicts_oldest_at_five_answers_429_at_total_cap_and_stops_cleanly()
    {
        var firstUser = await CreateUserWithPermissionsAsync();
        var secondUser = await CreateUserWithPermissionsAsync();

        await using var host = factory.WithWebHostBuilder(builder => builder
            .UseSetting("RequestLimits:ConcurrentRequests", "1")
            .UseSetting("RequestLimits:QueuedRequests", "0")
            .UseSetting("LiveNotices:MaxConnectionsPerUser", "5")
            .UseSetting("LiveNotices:MaxConnectionsTotal", "5")
            .UseSetting("LiveNotices:LimitExceededRetryAfterSeconds", "4"));

        using var client = host.CreateClient();
        var responses = new List<HttpResponseMessage>();
        var readers = new List<SseStreamReader>();

        try
        {
            for (var index = 0; index < 5; index++)
            {
                var response = await client.SendAsync(AuthenticatedGet("/api/live-notices", firstUser), HttpCompletionOption.ResponseHeadersRead, Ct);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                responses.Add(response);
                var streamReader = await SseStreamReader.OpenAsync(response, Ct);
                readers.Add(streamReader);
                Assert.Equal("ready", (await streamReader.ReadNextEventAsync(Ct)).Event);
            }

            // Con 5 streams SSE abiertos y ConcurrentRequests=1, un pedido HTTP corto pasa sin bloqueo ni 429.
            using var meResponse = await client.SendAsync(AuthenticatedGet("/api/me", firstUser), Ct);
            Assert.Equal(HttpStatusCode.OK, meResponse.StatusCode);

            // Otra cuenta que intenta abrir la conexión #6 de la instalación recibe 429 ProblemDetails + Retry-After.
            using var overCap = await client.SendAsync(AuthenticatedGet("/api/live-notices", secondUser), HttpCompletionOption.ResponseHeadersRead, Ct);
            Assert.Equal(HttpStatusCode.TooManyRequests, overCap.StatusCode);
            Assert.Equal(TimeSpan.FromSeconds(4), overCap.Headers.RetryAfter?.Delta);
            var problem = await overCap.ReadJsonAsync();
            Assert.Equal(LiveNoticeErrors.ConnectionLimitExceededCode, problem.GetProperty("code").GetString());
            Assert.Equal(4, problem.GetProperty("retryAfter").GetInt32());

            // La misma cuenta que abre su 6ta pestaña desplaza a la más vieja con event: replaced.
            var sixthResponse = await client.SendAsync(AuthenticatedGet("/api/live-notices", firstUser), HttpCompletionOption.ResponseHeadersRead, Ct);
            Assert.Equal(HttpStatusCode.OK, sixthResponse.StatusCode);
            responses.Add(sixthResponse);
            var sixthReader = await SseStreamReader.OpenAsync(sixthResponse, Ct);
            readers.Add(sixthReader);
            Assert.Equal("ready", (await sixthReader.ReadNextEventAsync(Ct)).Event);

            var evicted = await readers[0].ReadNextEventAsync(Ct);
            Assert.Equal("replaced", evicted.Event);
            Assert.Equal("{\"reason\":\"connection-limit\"}", evicted.Data);
            Assert.Null(await readers[0].TryReadNextEventAsync(Ct));

            // Al detener la aplicación, las conexiones SSE abiertas terminan en menos de 1 segundo.
            var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
            lifetime.StopApplication();

            using var shutdownTimeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            shutdownTimeout.CancelAfter(TimeSpan.FromSeconds(2));
            Assert.Null(await sixthReader.TryReadNextEventAsync(shutdownTimeout.Token));
        }
        finally
        {
            foreach (var reader in readers)
            {
                await reader.DisposeAsync();
            }

            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> WithTestNoticeSource() =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<ILiveNoticeTypeSource>(new UsersTestLiveNoticeTypeSource())));

    private static HttpRequestMessage AuthenticatedGet(string url, Guid userId)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, new Uri(url, UriKind.Relative));
        request.Headers.Add(TestAuthHandler.UserIdHeader, userId.ToString("D", CultureInfo.InvariantCulture));
        return request;
    }

    private static async Task PublishCommittedAsync(IServiceProvider rootProvider, params LiveNotice[] notices)
    {
        await using var scope = rootProvider.CreateAsyncScope();
        var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var outbox = scope.ServiceProvider.GetRequiredService<ILiveNoticeOutbox>();

        await uow.ExecuteInTransactionAsync(_ =>
        {
            foreach (var notice in notices)
            {
                outbox.Publish(notice);
            }

            return Task.FromResult(Result.Success());
        }, CommitPolicy.OnSuccess, Ct);
    }

    private async Task<Guid> CreateUserWithPermissionsAsync(params string[] permissions) =>
        (await CreateUserAndRoleAsync(permissions)).UserId;

    private Task<(Guid UserId, Guid RoleId, string RoleName)> CreateUserAndRoleAsync(params string[] permissions) =>
        factory.InTransactionAsync(async services =>
        {
            var roleName = "sse-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
            var roleId = await services.GetRequiredService<IRoleRepository>().CreateAsync(roleName, null, permissions, Ct);
            var users = services.GetRequiredService<IUserRepository>();
            var user = await users.CreateAsync(
                Email.Create(roleName + "@example.com").Value,
                null,
                false,
                "Operador SSE",
                "es",
                Ct);
            await users.SetRolesAsync(user.Id, [roleName], Ct);
            return (user.Id, roleId, roleName);
        });

    private sealed class UsersTestLiveNoticeTypeSource : ILiveNoticeTypeSource
    {
        public IReadOnlyDictionary<string, IReadOnlyCollection<string>> NoticePermissions =>
            new Dictionary<string, IReadOnlyCollection<string>>
            {
                [TestNoticeType] = [Permissions.Users.Read],
            };
    }
}

internal sealed record SseWireEvent(string Event, string Data, string? Id, string? Retry);

internal sealed class SseStreamReader : IAsyncDisposable
{
    private readonly Stream _stream;
    private readonly StreamReader _reader;
    private readonly CancellationTokenSource? _requestCts;

    private SseStreamReader(Stream stream, CancellationTokenSource? requestCts)
    {
        _stream = stream;
        _reader = new StreamReader(stream);
        _requestCts = requestCts;
    }

    public static async Task<SseStreamReader> OpenAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken,
        CancellationTokenSource? requestCts = null) =>
        new(await response.Content.ReadAsStreamAsync(cancellationToken), requestCts);

    public async Task<SseWireEvent> ReadNextEventAsync(CancellationToken cancellationToken) =>
        await TryReadNextEventAsync(cancellationToken)
            ?? throw new EndOfStreamException("The SSE stream closed before producing the expected event.");

    public async Task<SseWireEvent?> TryReadNextEventAsync(CancellationToken cancellationToken)
    {
        string? eventName = null;
        string? eventId = null;
        string? retry = null;
        var dataLines = new List<string>();
        var sawField = false;

        while (true)
        {
            var line = await _reader.ReadLineAsync(cancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
            if (line is null)
            {
                return sawField ? new SseWireEvent(eventName ?? "message", string.Join('\n', dataLines), eventId, retry) : null;
            }

            if (line.Length == 0)
            {
                if (!sawField)
                {
                    continue;
                }

                return new SseWireEvent(eventName ?? "message", string.Join('\n', dataLines), eventId, retry);
            }

            if (line.StartsWith(':'))
            {
                continue;
            }

            sawField = true;
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            var field = colon >= 0 ? line[..colon] : line;
            var value = colon >= 0 ? line[(colon + 1)..] : string.Empty;
            if (value.StartsWith(' '))
            {
                value = value[1..];
            }

            switch (field)
            {
                case "event":
                    eventName = value;
                    break;
                case "data":
                    dataLines.Add(value);
                    break;
                case "id":
                    eventId = value;
                    break;
                case "retry":
                    retry = value;
                    break;
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_requestCts is not null)
        {
            await _requestCts.CancelAsync();
        }

        _reader.Dispose();
        await _stream.DisposeAsync();
    }
}
