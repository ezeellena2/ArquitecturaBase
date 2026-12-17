using System.Text.Json;
using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Channels;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;
using ArquitecturaBase.Domain.Modules.ExternalDatabases;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Application.UnitTests.Modules.ExternalDatabases;

public sealed class AssistantDatabaseSourceTests : IExternalDatabaseReader, IPermissionService, IAssistantDatabaseQuery
{
    private readonly FakeTimeProvider clock = new();
    private readonly Guid id = Guid.NewGuid();
    private readonly Guid user = Guid.NewGuid();
    private bool enabled = true;
    private bool allowed = true;
    private int reads;
    private long revision = 1;
    private bool expired;

    private AssistantDatabaseSource Source(bool reports = true) => new(this, this, this, Options.Create(new AssistantDatabaseOptions
    {
        EnableEmployeeReports = reports, Datasets = [new() { ConnectionId = id, Name = "items", Table = "Products", Key = "id", Fields = ["id"] }]
    }), clock);

    private AssistantCapabilityRequest Request(bool report, bool own = true)
    {
        var capability = report ? AssistantReportPayload.Reference : new AssistantCapabilityReference("externaldb.read", 1);
        AssistantChannelContext context = new(report ? "whatsapp-assistant" : "home", user, report ? own ? user : Guid.NewGuid() : null,
            "es", "UTC", new([], []), [capability], [])
        { InteractionMode = report ? AssistantInteractionMode.Assistant : AssistantInteractionMode.Unspecified };
        return new(Guid.NewGuid(), context, capability,
            """{"entity":"items","operation":"count","fields":[],"filters":[],"limit":5}""", []);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Reads_a_live_total_for_both_authorized_channels(bool report)
    {
        var source = Source();
        var request = Request(report);
        var result = await source.ExecuteAsync(request, TestContext.Current.CancellationToken);
        Assert.True(result.IsSuccess);
        Assert.Equal(1, reads);
        var payload = result.Value.Payload;
        var json = JsonSerializer.Serialize(payload, payload.GetType(), JsonSerializerOptions.Web);
        Assert.Contains("42", json, StringComparison.Ordinal);
        Assert.True(source.ParseOutput(request.Capability, json).IsSuccess);
        if (report) Assert.IsType<AssistantReportPayload>(payload);
        else Assert.Single(result.Value.Evidences);
    }

    [Fact]
    public async Task Denies_unlinked_manual_disabled_and_stale_reads_before_querying_sql()
    {
        var ct = TestContext.Current.CancellationToken;
        var source = Source();
        var request = Request(true);
        Assert.True((await Source(false).ExecuteAsync(request, ct)).IsFailure);
        Assert.True((await source.ExecuteAsync(Request(true, false), ct)).IsFailure);
        Assert.True((await source.ExecuteAsync(request with { Context = request.Context with { InteractionMode = AssistantInteractionMode.Manual } }, ct)).IsFailure);
        allowed = false;
        Assert.True((await source.ExecuteAsync(Request(false), ct)).IsFailure);
        allowed = true;
        enabled = false;
        Assert.True((await source.ExecuteAsync(request, ct)).IsFailure);
        enabled = true;
        expired = true;
        Assert.True((await source.ExecuteAsync(request, ct)).IsFailure);
        Assert.Equal(0, reads);
    }

    [Fact]
    public async Task Discards_rows_if_the_connection_changes_during_the_read()
    {
        revision = 2;
        var result = await Source().ExecuteAsync(Request(false), TestContext.Current.CancellationToken);
        Assert.True(result.IsFailure);
        Assert.Equal(1, reads);
    }

    public Task<Result<AssistantQueryResult>> ReadAsync(ExternalDatabaseTestRow snapshot, AssistantQuery query, CancellationToken cancellationToken)
    {
        reads++;
        return Task.FromResult<Result<AssistantQueryResult>>(new AssistantQueryResult([["42"]], false));
    }

    public Task<bool> HasPermissionAsync(Guid userId, string permission, CancellationToken cancellationToken) =>
        Task.FromResult(allowed && userId == user && permission == ExternalDatabasesPermissions.Manage);
    public Task<IReadOnlyCollection<string>> GetPermissionsAsync(Guid userId, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<PagedResult<ExternalDatabaseConnectionResponse>> ListAsync(ListExternalDatabasesRequest request, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
    public Task<ExternalDatabaseConnectionResponse?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult<ExternalDatabaseConnectionResponse?>(new(id, "erp", "ERP", "localhost", 1, "db", "reader", ExternalDatabaseTlsMode.Strict,
            null, null, 10, enabled, clock.GetUtcNow().UtcDateTime.AddDays(expired ? -1 : 0), ExternalDatabaseTestStatus.Succeeded, 1, null, reads == 0 ? 1 : revision));
    public Task<ExternalDatabaseTestRow?> FindTestRowAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult<ExternalDatabaseTestRow?>(new(id, new("localhost", 1, "db", "reader", ExternalDatabaseTlsMode.Strict, null, 10), null, new("k", [], [], []), 1));
}
