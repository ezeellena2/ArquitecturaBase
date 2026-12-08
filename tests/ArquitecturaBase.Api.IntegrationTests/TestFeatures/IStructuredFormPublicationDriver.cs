using Microsoft.AspNetCore.Hosting;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures;

internal interface IStructuredFormPublicationDriver
{
    void EnableBackgroundPublication(IWebHostBuilder builder);
    Task ProcessAsync(Guid operationId, CancellationToken cancellationToken);
}
