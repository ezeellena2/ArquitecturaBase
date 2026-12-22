using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Interfaces.Integrations.Request;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;
using P = ArquitecturaBase.Domain.Modules.BusinessForms.BusinessFormsPermissions;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services;

/// <summary>
/// The emoji of a form or a catalog (IW1-B), saved on its own under the lock of the item and only if the one that was read is still
/// there. It belongs neither to the draft nor to its revision, so a form never shows unpublished changes because of it.
/// </summary>
internal sealed class FormItemIconService(ICurrentUser currentUser, IPermissionService permissions, IUserReader users,
    IFormDraftRepository forms, IFormCatalogRepository catalogs, IUnitOfWork unitOfWork, ILogger<FormItemIconService> logger) : IFormItemIconService
{
    public Task<Result<FormItemIconResponse>> SetAsync(FormFolderItemKind kind, Guid itemId, SetFormItemIconRequest request,
        CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<FormItemIconResponse>>(logger, "SetFormItemIcon", async () =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (currentUser.UserId is not { } actor) return FormDefinitionErrors.Unauthorized;
            if (!await CanManageAsync(actor, kind, cancellationToken)) return FormDefinitionErrors.Forbidden;
            return await unitOfWork.ExecuteInTransactionAsync<Result<FormItemIconResponse>>(async inner =>
            {
                Result changed;
                if (kind == FormFolderItemKind.Form)
                {
                    await forms.LockDefinitionAsync(itemId, inner);
                    if (!await CanManageAsync(actor, kind, inner)) return FormDefinitionErrors.Forbidden;
                    if (await forms.GetAsync(itemId, inner) is not { } form) return FormDefinitionErrors.NotFound;
                    changed = form.ChangeIcon(request.ExpectedIcon, request.Icon);
                }
                else
                {
                    await catalogs.LockAsync(itemId, inner);
                    if (!await CanManageAsync(actor, kind, inner)) return FormDefinitionErrors.Forbidden;
                    if (await catalogs.GetAsync(itemId, inner) is not { } catalog) return FormCatalogErrors.NotFound;
                    changed = catalog.ChangeIcon(request.ExpectedIcon, request.Icon);
                }
                if (changed.IsFailure) return changed.Error == FormIconErrors.Invalid ? FieldErrors.On(changed.Error, "icon") : changed.Error;
                return new FormItemIconResponse(request.Icon);
            }, CommitPolicy.OnSuccess, cancellationToken);
        });

    private async Task<bool> CanManageAsync(Guid actor, FormFolderItemKind kind, CancellationToken cancellationToken)
    {
        if (await users.FindByIdAsync(actor, cancellationToken) is not { IsActive: true }) return false;
        var (read, manage) = kind == FormFolderItemKind.Form ? (P.Read, P.Manage) : (P.CatalogsRead, P.CatalogsManage);
        return await permissions.HasPermissionAsync(actor, read, cancellationToken) && await permissions.HasPermissionAsync(actor, manage, cancellationToken);
    }
}
