using System.Data;
using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Models.ExternalData;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Channels;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Services;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;
using ArquitecturaBase.Domain.ExternalData;
using ArquitecturaBase.Domain.Modules.ExternalDatabases;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Application.UnitTests.Modules.ExternalDatabases;

/// <summary>
/// The read of a module over a connection of this installation: which one it uses and when it can. What SQL Server does with the query
/// is checked against a real one in the integration tests.
/// </summary>
public sealed class ExternalDataReaderTests
{
    private static readonly DateTime Now = new(2026, 12, 23, 15, 0, 0, DateTimeKind.Utc);
    private static readonly ExternalDataQuery Query = new("docks.list", "SELECT Code FROM dbo.Docks", 10);
    private static readonly ExternalDatabaseConnectionResponse Ready = new(Guid.CreateVersion7(), "erp", "ERP", "127.0.0.1", 14330, "erp", "reader",
        ExternalDatabaseTlsMode.Mandatory, null, null, 10, IsEnabled: true, Now.AddHours(-1), ExternalDatabaseTestStatus.Succeeded, 20, null, Revision: 7);

    private readonly Connections connections = new();
    private readonly Session session = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task It_reads_with_the_connection_of_that_code_as_it_was_verified()
    {
        connections.Saved = Ready;

        var read = await ReadAsync("erp");

        Assert.Equal(["D-1"], read.Value);
        Assert.Equal((Ready.Id, 7), Assert.Single(session.Used));
        Assert.Equal(0, connections.Tests);
    }

    public static TheoryData<ExternalDatabaseConnectionResponse?> NotReady => new()
    {
        (ExternalDatabaseConnectionResponse?)null,
        Ready with { IsEnabled = false },
        Ready with { LastTestStatus = ExternalDatabaseTestStatus.Untested, LastTestedAtUtc = null },
        Ready with { LastTestStatus = ExternalDatabaseTestStatus.Failed, LastTestErrorCode = ExternalDatabaseErrors.AuthenticationFailed.Code },
        Ready with { LastTestStatus = ExternalDatabaseTestStatus.Failed, LastTestErrorCode = ExternalDatabaseErrors.WritePrivilegeDetected.Code },
    };

    // A wrong password is not tried again by itself: SQL Server could lock the account.
    [Theory]
    [MemberData(nameof(NotReady))]
    public async Task Without_a_connection_that_an_administrator_left_ready_nothing_is_opened(ExternalDatabaseConnectionResponse? saved)
    {
        connections.Saved = saved;

        Assert.Equal(ExternalDataErrors.NotReady, (await ReadAsync("erp")).Error);
        Assert.Equal(0, connections.Tests);
        Assert.Empty(session.Used);
    }

    [Fact]
    public async Task A_verification_that_expired_is_renewed_before_reading()
    {
        connections.Saved = Ready with { LastTestedAtUtc = Now.AddHours(-24) };
        connections.OnTest = row => row with { LastTestedAtUtc = Now, Revision = row.Revision + 1 };

        Assert.True((await ReadAsync("erp")).IsSuccess);
        Assert.Equal(1, connections.Tests);
        Assert.Equal((Ready.Id, 8), Assert.Single(session.Used));
    }

    [Fact]
    public async Task A_server_that_was_down_is_tried_again_without_waiting_for_an_administrator()
    {
        connections.Saved = Ready with { LastTestStatus = ExternalDatabaseTestStatus.Failed, LastTestErrorCode = ExternalDatabaseErrors.Unavailable.Code };
        connections.OnTest = row => row with { LastTestStatus = ExternalDatabaseTestStatus.Succeeded, LastTestErrorCode = null, LastTestedAtUtc = Now, Revision = 8 };

        Assert.True((await ReadAsync("erp")).IsSuccess);
        Assert.Equal((Ready.Id, 8), Assert.Single(session.Used));
    }

    [Theory]
    [InlineData("ExternalDatabases.Connection.Unavailable", "ExternalData.Source.Unavailable")]
    [InlineData("ExternalDatabases.Connection.WritePrivilegeDetected", "ExternalData.Source.NotReady")]
    public async Task A_renewal_that_fails_says_whether_it_is_worth_trying_again(string failure, string expected)
    {
        connections.Saved = Ready with { LastTestedAtUtc = Now.AddDays(-2) };
        connections.OnTest = row => row with { LastTestStatus = ExternalDatabaseTestStatus.Failed, LastTestErrorCode = failure, LastTestedAtUtc = Now, Revision = 8 };

        Assert.Equal(expected, (await ReadAsync("erp")).Error.Code);
        Assert.Empty(session.Used);
    }

    [Fact]
    public async Task A_renewal_that_another_read_made_first_is_enough()
    {
        connections.Saved = Ready with { LastTestedAtUtc = Now.AddDays(-2) };
        connections.OnTest = row => row with { LastTestedAtUtc = Now, Revision = 8 };
        connections.TestError = ExternalDatabaseErrors.RevisionConflict;

        Assert.True((await ReadAsync("erp")).IsSuccess);
        Assert.Equal((Ready.Id, 8), Assert.Single(session.Used));
    }

    [Fact]
    public async Task Its_own_check_that_fails_stops_it_even_if_another_one_passed()
    {
        connections.Saved = Ready with { LastTestedAtUtc = Now.AddDays(-2) };
        connections.OnTest = row => row with { LastTestedAtUtc = Now, Revision = 8 };
        connections.TestError = ExternalDatabaseErrors.Unavailable;

        Assert.Equal(ExternalDataErrors.Unavailable, (await ReadAsync("erp")).Error);
        Assert.Empty(session.Used);
    }

    [Fact]
    public async Task A_connection_that_changed_after_being_verified_is_not_read()
    {
        connections.Saved = Ready;
        connections.SnapshotRevision = 9;

        Assert.Equal(ExternalDataErrors.Unavailable, (await ReadAsync("erp")).Error);
        Assert.Empty(session.Used);
    }

    private Task<Result<IReadOnlyList<string>>> ReadAsync(string connection) =>
        new ExternalDataReader(connections, connections, session, new FakeTimeProvider(new DateTimeOffset(Now)))
            .ListAsync(connection, Query, record => record.GetString(0), Token);

    private sealed class Connections : IExternalDatabaseReader, IExternalDatabaseVerificationService
    {
        public ExternalDatabaseConnectionResponse? Saved { get; set; }
        public Func<ExternalDatabaseConnectionResponse, ExternalDatabaseConnectionResponse>? OnTest { get; set; }
        public Error? TestError { get; set; }
        public long? SnapshotRevision { get; set; }
        public int Tests { get; private set; }

        public Task<ExternalDatabaseConnectionResponse?> FindByCodeAsync(string code, CancellationToken cancellationToken) =>
            Task.FromResult(Saved?.Code == code ? Saved : null);

        public Task<Result<ExternalDatabaseConnectionResponse>> TestAsync(Guid id, CancellationToken cancellationToken, long? expectedRevision = null)
        {
            Tests++;
            Assert.Equal((Saved!.Id, Saved.Revision), (id, expectedRevision));
            Saved = OnTest!(Saved);
            return Task.FromResult<Result<ExternalDatabaseConnectionResponse>>(TestError is { } error ? error : Saved);
        }

        public Task<ExternalDatabaseTestRow?> FindTestRowAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult<ExternalDatabaseTestRow?>(new(id, new("127.0.0.1", 14330, "erp", "reader", ExternalDatabaseTlsMode.Mandatory, null, 10),
                null, null!, SnapshotRevision ?? Saved!.Revision));

        public Task<PagedResult<ExternalDatabaseConnectionResponse>> ListAsync(ListExternalDatabasesRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ExternalDatabaseConnectionResponse?> FindAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class Session : IExternalDataSession
    {
        public List<(Guid Id, long Revision)> Used { get; } = [];

        public Task<Result<IReadOnlyList<T>>> ListAsync<T>(ExternalDatabaseTestRow connection, ExternalDataQuery query, Func<IDataRecord, T> map,
            CancellationToken cancellationToken)
        {
            Assert.Same(Query, query);
            Used.Add((connection.Id, connection.Revision));
            using var table = new DataTable();
            table.Columns.Add("Code", typeof(string));
            table.Rows.Add("D-1");
            using var record = table.CreateDataReader();
            record.Read();
            return Task.FromResult<Result<IReadOnlyList<T>>>(new List<T> { map(record) });
        }
    }
}
