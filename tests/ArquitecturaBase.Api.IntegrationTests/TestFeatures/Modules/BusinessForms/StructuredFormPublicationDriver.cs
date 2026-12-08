using ArquitecturaBase.Infrastructure.Modules.BusinessForms.Workers;
using Microsoft.AspNetCore.Hosting;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.BusinessForms;

internal sealed class StructuredFormPublicationDriver(FormPublicationProcessor worker) : IStructuredFormPublicationDriver
{
    public void EnableBackgroundPublication(IWebHostBuilder builder) =>
        builder.UseSetting("BusinessForms:PublicationWorker:ProcessInBackground", "true");

    public Task ProcessAsync(Guid operationId, CancellationToken cancellationToken) => worker.ProcessNextAsync(operationId, cancellationToken);
}
