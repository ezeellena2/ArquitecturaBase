using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.UnitTests.TestDoubles;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

public sealed class WhatsAppFormRetirementSignalTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Retirement_signal_publishes_deprecation_notice_once_in_the_active_unit_of_work(bool moduleFirst)
    {
        var unitOfWork = new FakeUnitOfWork();
        var outbox = new FakeMessageOutbox(unitOfWork);
        var services = new ServiceCollection().AddScoped<IMessageOutbox>(_ => outbox);
        if (moduleFirst)
        {
            services.AddWhatsAppApplication().AddApplication();
        }
        else
        {
            services.AddApplication().AddWhatsAppApplication();
        }

        services.AddWhatsAppApplication();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();

        await unitOfWork.ExecuteInTransactionAsync(_ =>
        {
            foreach (var signal in scope.ServiceProvider.GetServices<IStructuredFormRetirementSignal>())
            {
                signal.NotifyUnused();
            }

            return Task.FromResult(Result.Success());
        }, CommitPolicy.OnSuccess, Ct);

        Assert.Equal([new WhatsAppFlowDeprecationsPending()], outbox.Published.OfType<WhatsAppFlowDeprecationsPending>());
    }
}
