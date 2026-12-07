using System.Net;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

/// <summary>
/// ADR 0039 (MW2b), con PostgreSQL: lo que la entrada de un contacto lee para saber cuándo vuelve y a quién despierta el cierre de una
/// operación. Lo que espera a la IA no se mira más cada 2 s: el cierre encuentra el contacto por su pedido.
/// </summary>
public sealed partial class WhatsAppAssistantHttpTests
{
    [Fact]
    public async Task Only_the_unanswered_latest_source_of_an_assistant_chat_waits_for_its_turn()
    {
        await using var host=await WhatsAppAssistantScenario.CreateAsync(factory,Ct);
        var manual=await host.ContactAsync(Ct);
        var automatic=await host.ContactAsync(Ct,automatic:true);
        var now=host.Clock.GetUtcNow().UtcDateTime;

        Assert.Null(await host.ScopeAsync(services=>services.GetRequiredService<IWhatsAppAssistantReader>().FindWaitingSourceAsync(manual.ContactId,Ct)));
        Assert.Equal(now,await host.ScopeAsync(services=>services.GetRequiredService<IWhatsAppAssistantReader>().FindWaitingSourceAsync(automatic.ContactId,Ct)));

        await host.InTransactionAsync(async services=>
        {
            var source=await services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppMessage>().SingleAsync(row=>row.Id==automatic.SourceMessageId,Ct);
            return source.MarkAssistantProcessed(now);
        },Ct);
        Assert.Null(await host.ScopeAsync(services=>services.GetRequiredService<IWhatsAppAssistantReader>().FindWaitingSourceAsync(automatic.ContactId,Ct)));
    }

    [Fact]
    public async Task The_close_of_an_operation_finds_its_contact_by_the_request()
    {
        await using var host=await WhatsAppAssistantScenario.CreateAsync(factory,Ct);
        using var client=host.Client(host.FirstOperator);
        var contact=await host.ContactAsync(Ct);
        var requestId=Guid.NewGuid();

        using var accepted=await RequestAsync(client,contact,requestId);

        Assert.Equal(HttpStatusCode.Accepted,accepted.StatusCode);
        Assert.Equal(contact.ContactId,await host.ScopeAsync(services=>services.GetRequiredService<IWhatsAppAssistantReader>().FindOperationContactAsync(requestId,Ct)));
        Assert.Null(await host.ScopeAsync(services=>services.GetRequiredService<IWhatsAppAssistantReader>().FindOperationContactAsync(Guid.NewGuid(),Ct)));
    }
}
