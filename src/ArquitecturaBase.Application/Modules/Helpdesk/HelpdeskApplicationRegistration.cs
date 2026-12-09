using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Modules.Helpdesk.Channels;
using ArquitecturaBase.Application.Modules.Helpdesk.Configuration;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Application.Modules.Helpdesk.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Validation;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Application.Modules.Helpdesk;

/// <summary>
/// Lo de Application del módulo Soporte (ADR 0036): los permisos, la capacidad del front, la validación de la conexión y
/// el alta de un pedido con sus topes, la lista «Mis pedidos», el envío a Jira, la consulta a pedido y la respuesta de la persona con su envío.
/// Las opciones las enlaza AddHelpdeskInfrastructure con la configuración del host.
/// </summary>
public static class HelpdeskApplicationRegistration
{
    public static IServiceCollection AddHelpdeskApplication(this IServiceCollection services)
    {
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPermissionCatalogSource, HelpdeskPermissionCatalogSource>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IClientCapabilitySource, HelpdeskClientCapabilitySource>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAssistantCapabilitySource, HelpdeskAssistantCapabilitySource>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAssistantCapabilitySource, HelpdeskClassificationAssistantCapabilitySource>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAssistantOperationCompletionSignal, HelpdeskAssistantOperationCompletionSignal>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<HelpdeskOptions>, HelpdeskOptionsValidator>());
        services.AddOptions<HelpdeskOptions>().ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IValidator<CreateHelpdeskRequestRequest>, CreateHelpdeskRequestRequestValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IValidator<ListHelpdeskRequestsRequest>, ListHelpdeskRequestsRequestValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IValidator<ListSimilarHelpdeskRequestsRequest>, ListSimilarHelpdeskRequestsRequestValidator>());
        services.TryAddScoped<HelpdeskAccessPolicy>();
        services.TryAddScoped<HelpdeskRequestRecorder>();
        services.TryAddScoped<HelpdeskChannelRequestRecorder>();
        services.TryAddScoped<HelpdeskReplyRecorder>();
        services.TryAddScoped<IHelpdeskRequestService, HelpdeskRequestService>();
        services.TryAddScoped<IHelpdeskLimitsService, HelpdeskLimitsService>();
        services.TryAddScoped<IHelpdeskChannelRequestService, HelpdeskChannelRequestService>();
        services.Replace(ServiceDescriptor.Scoped<ISupportRequestChannel, HelpdeskSupportRequestChannel>());
        services.TryAddScoped<IHelpdeskRequestQueryService, HelpdeskRequestQueryService>();
        services.TryAddScoped<IHelpdeskCaptureService, HelpdeskCaptureService>();
        services.TryAddScoped<IHelpdeskSimilarRequestService, HelpdeskSimilarRequestService>();
        services.TryAddScoped<IHelpdeskRequestDeleteService, HelpdeskRequestDeleteService>();
        services.TryAddScoped<IHelpdeskDispatchService, HelpdeskDispatchService>();
        services.TryAddScoped<IHelpdeskDispatchRoundService, HelpdeskDispatchRoundService>();
        services.TryAddScoped<IHelpdeskClassificationSteps, HelpdeskClassificationSteps>();
        services.TryAddScoped<IHelpdeskClassificationService, HelpdeskClassificationService>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IValidator<ReplyToHelpdeskRequestRequest>, ReplyToHelpdeskRequestRequestValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IValidator<ConfirmHelpdeskRequestRequest>, ConfirmHelpdeskRequestRequestValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IValidator<JoinHelpdeskRequestRequest>, JoinHelpdeskRequestRequestValidator>());
        services.TryAddScoped<IHelpdeskReplyService, HelpdeskReplyService>();
        services.TryAddScoped<IHelpdeskJoinService, HelpdeskJoinService>();
        services.TryAddScoped<IHelpdeskReplyDispatchService, HelpdeskReplyDispatchService>();
        services.TryAddScoped<IHelpdeskSyncSteps, HelpdeskSyncSteps>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ILiveNoticeTypeSource, HelpdeskLiveNoticeTypeSource>());
        services.TryAddScoped<IHelpdeskSyncQueueService, HelpdeskSyncQueueService>();
        services.TryAddScoped<IHelpdeskSyncRoundService, HelpdeskSyncRoundService>();
        services.TryAddScoped<HelpdeskSyncTargetPolicy>();
        services.TryAddScoped<IHelpdeskSyncService, HelpdeskSyncService>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IValidator<UpdateHelpdeskSettingsRequest>, UpdateHelpdeskSettingsRequestValidator>());
        services.TryAddScoped<IHelpdeskSettingsService, HelpdeskSettingsService>();
        services.TryAddScoped<IHelpdeskVideoUploadService, HelpdeskVideoUploadService>();
        services.TryAddScoped<IHelpdeskClosedRequestRetentionService, HelpdeskClosedRequestRetentionService>();
        services.TryAddScoped<IHelpdeskSystemRequestService, HelpdeskSystemRequestService>();
        return services;
    }
}
