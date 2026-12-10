using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Modules.Arca.Channels;
using ArquitecturaBase.Application.Modules.Arca.Channels.Invoicing;
using ArquitecturaBase.Application.Modules.Arca.Channels.Registry;
using ArquitecturaBase.Application.Modules.Arca.Configuration;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Channels.Connection;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Integrations.Invoicing;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Integrations.Registry;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Services.Connection;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Services.Invoicing;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Services.Registry;
using ArquitecturaBase.Application.Modules.Arca.Models.Invoicing;
using ArquitecturaBase.Application.Modules.Arca.Services.Connection;
using ArquitecturaBase.Application.Modules.Arca.Services.Invoicing;
using ArquitecturaBase.Application.Modules.Arca.Services.Registry;
using ArquitecturaBase.Application.Modules.Arca.Validation.Invoicing;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArquitecturaBase.Application.Modules.Arca;

/// Una línea por familia de servicios (ADR 0025): quitar una familia es borrar sus carpetas y su línea.
public static class ArcaApplicationRegistration
{
    public static IServiceCollection AddArcaApplication(this IServiceCollection services)
    {
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPermissionCatalogSource, ArcaPermissionCatalogSource>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IClientCapabilitySource, ArcaClientCapabilitySource>());
        AddConnection(services);
        AddRegistry(services);
        AddInvoicing(services);
        return services;
    }

    private static void AddConnection(IServiceCollection services)
    {
        services.AddOptions<ArcaPlatformOptions>().BindConfiguration("Arca:Platform")
            .Validate(x => x.IsValid(), "Configure Arca:Platform with a valid CUIT and the name the guide shows, or leave both empty.").ValidateOnStart();
        services.TryAddScoped<ArcaServiceCatalogPolicy>();
        services.TryAddScoped<ArcaServiceSessionIssuer>();
        services.TryAddScoped<ArcaConnectionTicketCacheRevoker>();
        services.TryAddScoped<IArcaAccessTicketStore, ArcaAccessTicketStore>();
        services.TryAddScoped<IArcaConnectionService, ArcaConnectionService>();
        services.TryAddScoped<IArcaDisconnectionService, ArcaDisconnectionService>();
        services.TryAddScoped<IArcaConnectionTestService, ArcaConnectionTestService>();
        services.TryAddScoped<ArcaConnectionTestRecorder>();
        services.TryAddScoped<IArcaCertificateNoticeService, ArcaCertificateNoticeService>();
        services.AddOptions<ArcaRobotOptions>().BindConfiguration("Arca:Robot")
            .Validate(x => x.IsValid(), "Configure Arca:Robot with positive lapses, a lease of 30 seconds or more, 1 to 20 attempts and a valid alert email, or leave it empty.")
            .ValidateOnStart();
        services.TryAddScoped<ArcaConnectionPolicy>();
        services.TryAddScoped<ArcaRobotAlertPolicy>();
        services.TryAddScoped<IArcaRobotRunStore, ArcaRobotRunStore>();
        services.TryAddScoped<IArcaRobotService, ArcaRobotService>();
        services.TryAddScoped<IArcaPlatformRobotRoundService, ArcaPlatformRobotRoundService>();
    }

    private static void AddRegistry(IServiceCollection services)
    {
        services.TryAddScoped<IArcaRegistryCompanyService, ArcaRegistryCompanyService>();
        services.TryAddScoped<IArcaRegistryLookup, ArcaRegistryLookup>();
        services.TryAddScoped<IArcaCompanyProfileSource, ArcaRegistryCompanyProfileSource>();
        services.TryAddScoped<IArcaPartySource, ArcaRegistryPartySource>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IArcaServiceDefinition, ArcaRegistryServiceDefinition>());
    }

    private static void AddInvoicing(IServiceCollection services)
    {
        services.TryAddScoped<IArcaInvoicingSetupService, ArcaInvoicingSetupService>();
        services.TryAddScoped<ArcaInvoicingSettingsGuard>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IValidator<ChooseArcaPointOfSaleRequest>, ChooseArcaPointOfSaleRequestValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IValidator<SetArcaVoucherDataRequest>, SetArcaVoucherDataRequestValidator>());
        services.TryAddScoped<IArcaVoucherService, ArcaVoucherService>();
        services.TryAddScoped<IArcaVoucherReviewService, ArcaVoucherReviewService>();
        services.TryAddScoped<IArcaVoucherStore, ArcaVoucherStore>();
        services.TryAddScoped<IArcaVoucherRoundService, ArcaVoucherRoundService>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IPrivateFileRetentionSource, ArcaPrivateFileRetentionSource>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IStructuredRecordIssuer, ArcaStructuredRecordIssuer>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IStructuredPartyLookup, ArcaStructuredPartyLookup>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IStructuredCatalogFeed, ArcaStructuredCatalogFeed>());
        services.TryAddScoped<IArcaCatalogFeedSource, ArcaCatalogFeedSource>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IStructuredFormStandardSource, ArcaInvoiceStandardSource>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IArcaServiceDefinition, ArcaInvoicingServiceDefinition>());
    }
}
