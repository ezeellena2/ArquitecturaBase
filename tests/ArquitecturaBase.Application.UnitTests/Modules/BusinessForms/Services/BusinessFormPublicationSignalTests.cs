using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.UnitTests.TestDoubles;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Application.UnitTests.Modules.BusinessForms.Services;

public sealed class BusinessFormPublicationSignalTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Publication_signal_publishes_notice_in_the_active_unit_of_work_regardless_of_registration_order(bool moduleFirst)
    {
        var unitOfWork = new FakeUnitOfWork();
        var outbox = new FakeMessageOutbox(unitOfWork);
        var services = new ServiceCollection().AddScoped<IMessageOutbox>(_ => outbox);
        if (moduleFirst)
        {
            services.AddBusinessFormsApplication().AddApplication();
        }
        else
        {
            services.AddApplication().AddBusinessFormsApplication();
        }

        services.AddBusinessFormsApplication();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();

        var operationId = Guid.NewGuid();
        await unitOfWork.ExecuteInTransactionAsync(_ =>
        {
            scope.ServiceProvider.GetRequiredService<IStructuredFormPublicationSignal>().NotifyUpdated(operationId);
            return Task.FromResult(Result.Success());
        }, CommitPolicy.OnSuccess, Ct);

        Assert.Equal([new FormPublicationsPending(operationId)], outbox.Published.OfType<FormPublicationsPending>());
    }
}
