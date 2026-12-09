using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;

internal sealed class UnusedWhatsAppFormService : IWhatsAppFormService
{
    public Task<Result<WhatsAppFormPreparationResponse>> PrepareAsync(Guid contactId, Guid definitionId, Guid versionId, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
    public Task<Result<WhatsAppFormsResponse>> ListAsync(ListWhatsAppFormsRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<WhatsAppFormContactResponse?> FindContactAsync(Guid contactId, bool hasLinkedAccount, CancellationToken cancellationToken) => throw new NotSupportedException();
}
