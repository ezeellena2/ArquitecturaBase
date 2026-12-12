using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Services.Invoicing;
using ArquitecturaBase.Application.Modules.Arca.Models.Invoicing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Arca.Invoicing;

[Collection(ApiTestGroup.Name)]
public sealed class ArcaVouchersModuleSwitchTests(ApiFactory factory)
{
    [Fact]
    public Task A_queued_arca_voucher_notice_resumes_after_the_module_is_reenabled() =>
        ModuleMessageSwitchScenario.VerifyAsync(factory, "Arca", new ArcaVouchersPending(),
            (services, acknowledge) => services.Replace(ServiceDescriptor.Singleton<IArcaVoucherRoundService>(new Probe(acknowledge))),
            TestContext.Current.CancellationToken);

    private sealed class Probe(Func<Task<TimeSpan?>> acknowledge) : IArcaVoucherRoundService
    {
        public Task<TimeSpan?> RunAsync(CancellationToken cancellationToken) => acknowledge();
    }
}
