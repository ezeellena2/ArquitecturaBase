using ArquitecturaBase.Application.Models.Assistant;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures;

// Optional composition. Replace only the remote database, keeping the actual reader and its access checks.
internal interface IPersonalReadFixture
{
    string Permission { get; }
    IReadOnlyList<string> SimulateSql(IServiceCollection services, string marker, bool retry);
    Task<AssistantReadProposal> AddAsync(IServiceProvider services, string code, int port, CancellationToken ct);
    Task ChangeAsync(IServiceProvider services, AssistantReadProposal source, bool retest, CancellationToken ct);
}
