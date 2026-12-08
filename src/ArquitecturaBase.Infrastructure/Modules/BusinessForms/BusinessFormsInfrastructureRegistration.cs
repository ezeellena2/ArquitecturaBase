using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Infrastructure.Jobs;
using ArquitecturaBase.Infrastructure.Modules.BusinessForms.Messaging;
using ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Readers;
using ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Repositories;
using ArquitecturaBase.Infrastructure.Modules.BusinessForms.Security;
using ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Seed;
using ArquitecturaBase.Infrastructure.Persistence.Seed;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Wolverine;
namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms;
public static class BusinessFormsInfrastructureRegistration
{
    internal const string PublicationQueue = "form-publications";
    internal const string ActionQueue = "form-actions";
    internal const string DocumentRereadQueue = "form-document-rereads";

    public static IServiceCollection AddBusinessFormsInfrastructure(this IServiceCollection services, IConfiguration? configuration = null)
    {
        // F18: its traces, with the context each action run and publication operation keeps.
        services.AddOpenTelemetry().WithTracing(tracing => tracing.AddSource(FormsTelemetry.SourceName));
        services.AddScoped<ISaveChangesInterceptor, FormsTraceInterceptor>();
        services.AddOptions<Workers.FormPublicationWorkerOptions>().BindConfiguration("BusinessForms:PublicationWorker");
        services.AddSingleton<Workers.FormPublicationProcessor>();
        services.AddSingleton<IFormPublicationProcessor>(provider => provider.GetRequiredService<Workers.FormPublicationProcessor>());
        AddPublicationQueue(services, configuration);
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IDatabaseSeedParticipant, FormVersionPresentationSeeder>());
        services.TryAddSingleton<IFormWorkbookWriter, Export.ClosedXmlFormWorkbookWriter>();
        services.TryAddSingleton<IFormSpreadsheetReader, Import.ClosedXmlFormSpreadsheetReader>();
        // The tests that build only this module read documents without a host, so without logging: they get the reader with no log.
        services.TryAddSingleton<IFormDocumentReader>(provider => new Documents.FormDocumentReader(
            provider.GetService<ILogger<Documents.FormDocumentReader>>() ?? NullLogger<Documents.FormDocumentReader>.Instance));
        services.TryAddScoped<IFormPdfDesignReader, FormPdfDesignReader>();
        services.TryAddScoped<IFormPdfDesignRepository, FormPdfDesignRepository>();
        services.TryAddScoped<IFormPdfRenderer, Pdf.SkiaFormPdfRenderer>();
        services.AddOptions<Workers.FormActionWorkerOptions>().BindConfiguration("BusinessForms:ActionWorker");
        services.AddSingleton<Workers.FormActionProcessor>();
        services.AddSingleton<IFormActionProcessor>(provider => provider.GetRequiredService<Workers.FormActionProcessor>());
        AddActionQueue(services, configuration);
        services.AddOptions<Workers.FormCatalogFeedWorkerOptions>().BindConfiguration("BusinessForms:CatalogFeedWorker")
            .Validate(value => value.PollInterval > TimeSpan.Zero, "BusinessForms:CatalogFeedWorker:PollInterval must be positive.").ValidateOnStart();
        services.AddSingleton<Workers.FormCatalogFeedProcessor>();
        services.AddSingleton<Workers.FormCatalogFeedJob>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHangfireRecurringJob, Workers.FormCatalogFeedJob>(
            provider => provider.GetRequiredService<Workers.FormCatalogFeedJob>()));
        services.TryAddScoped<IFormApprovalReader, FormApprovalReader>();
        services.TryAddScoped<IFormSettingsReader, FormSettingsReader>();
        services.TryAddScoped<IFormSettingsRepository, FormSettingsRepository>();
        services.TryAddScoped<IFormApprovalRepository, FormApprovalRepository>();
        services.TryAddScoped<IFormActionRunRepository, FormActionRunRepository>();
        services.TryAddScoped<IFormActionRunReader, FormActionRunReader>();
        services.TryAddScoped<IFormActionRecipientReader, FormActionRecipientReader>();
        services.TryAddScoped<IFormDocumentRepository, FormDocumentRepository>();
        services.TryAddScoped<IFormRecordResultRepository, FormRecordResultRepository>();
        services.TryAddScoped<IFormRecordResultReader, FormRecordResultReader>();
        services.TryAddScoped<IFormMissingRequestReader, FormMissingRequestReader>();
        services.TryAddScoped<IFormMissingRequestRepository, FormMissingRequestRepository>();
        services.TryAddScoped<IFormSuggestionRepository, FormSuggestionRepository>();
        services.TryAddScoped<IFormSuggestionReader, FormSuggestionReader>();
        services.TryAddScoped<IFormRuleRepository, FormRuleRepository>();
        services.TryAddScoped<IFormRuleReader, FormRuleReader>();
        services.TryAddScoped<IFormPublicationRepository, FormPublicationRepository>();
        services.TryAddScoped<IFormPublicationReader, FormPublicationReader>();
        services.TryAddScoped<IFormSelectionReader, FormSelectionReader>();
        services.TryAddScoped<IFormEntryReader, FormEntryReader>();
        services.TryAddScoped<IFormRecordRepository, FormRecordRepository>();
        services.TryAddScoped<IFormRecordReader, FormRecordReader>();
        services.TryAddScoped<IFormResponseReader, FormResponseReader>();
        services.TryAddScoped<IFormDashboardReader, FormDashboardReader>();
        services.TryAddScoped<IFormOverviewReader, FormOverviewReader>();
        services.TryAddScoped<IFormFileReader, FormFileReader>();
        services.TryAddScoped<IFormCaptureReceiptReader, FormCaptureReceiptReader>();
        services.TryAddSingleton<IFormPublicationProtector, DataProtectionFormPublicationProtector>();
        services.TryAddScoped<IFormDraftRepository, FormDraftRepository>();
        services.TryAddScoped<IFormPersonDataReader, FormPersonDataReader>();
        services.TryAddScoped<IFormPersonDataRepository, FormPersonDataRepository>();
        services.TryAddScoped<IFormCatalogRepository, FormCatalogRepository>();
        services.TryAddScoped<IFormCatalogReader, FormCatalogReader>();
        services.TryAddScoped<IFormCatalogFeedReader, FormCatalogFeedReader>();
        services.TryAddScoped<IFormCatalogItemCodeReader, FormCatalogItemCodeReader>();
        services.TryAddScoped<IFormRecordIssuanceReader, FormRecordIssuanceReader>();
        services.TryAddScoped<IFormCatalogFilterReader, FormCatalogFilterReader>();
        services.TryAddScoped<IFormAuthoringReader, FormAuthoringReader>();
        services.TryAddScoped<IFormLibraryReader, FormLibraryReader>();
        services.TryAddScoped<IFormDocumentReadingReader, FormDocumentReadingReader>();
        services.TryAddScoped<IFormLibraryRepository, FormLibraryRepository>();
        services.TryAddScoped<IFormFolderRepository, FormFolderRepository>();
        services.TryAddScoped<IFormFolderReader, FormFolderReader>();
        services.TryAddScoped<IFormDefinitionReader, FormDefinitionReader>();
        services.TryAddScoped<IFormLifecycleReader, FormLifecycleReader>();
        services.TryAddScoped<IFormUnusedVersionReader, FormUnusedVersionReader>();
        services.TryAddSingleton<IFormChangeProtector, DataProtectionFormChangeProtector>();
        services.AddSingleton<Workers.FormDraftRetentionJob>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHangfireRecurringJob, Workers.FormDraftRetentionJob>(
            provider => provider.GetRequiredService<Workers.FormDraftRetentionJob>()));
        // Task 7: the inbox «Documentos recibidos», its protection and its purge.
        services.TryAddScoped<IFormReceivedDocumentRepository, FormReceivedDocumentRepository>();
        services.TryAddScoped<IFormReceivedDocumentReader, FormReceivedDocumentReader>();
        services.TryAddSingleton<IFormReceivedDocumentProtector, DataProtectionFormReceivedDocumentProtector>();
        services.AddSingleton<Workers.FormReceivedDocumentRetentionJob>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHangfireRecurringJob, Workers.FormReceivedDocumentRetentionJob>(
            provider => provider.GetRequiredService<Workers.FormReceivedDocumentRetentionJob>()));
        // Task 14 (DOC6): the requests of «Armar formulario con la IA» and the re-reading of their documents after publishing.
        services.TryAddScoped<IFormDocumentProposalRepository, FormDocumentProposalRepository>();
        services.TryAddScoped<IFormDocumentProposalReader, FormDocumentProposalReader>();
        services.AddOptions<Workers.FormDocumentRereadWorkerOptions>().BindConfiguration("BusinessForms:DocumentRereadWorker")
            .Validate(value => value.PollInterval > TimeSpan.Zero, "BusinessForms:DocumentRereadWorker:PollInterval must be positive.").ValidateOnStart();
        services.AddSingleton<Workers.FormDocumentRereadProcessor>();
        services.AddSingleton<IFormDocumentRereadProcessor>(provider => provider.GetRequiredService<Workers.FormDocumentRereadProcessor>());
        AddDocumentRereadQueue(services, configuration);
        return services;
    }

    private static void AddPublicationQueue(IServiceCollection services, IConfiguration? configuration)
    {
        if (configuration is null || !configuration.GetValue("BusinessForms:PublicationWorker:ProcessInBackground", true))
        {
            return;
        }

        services.AddHostedService<FormPublicationStartup>();
        services.ConfigureWolverine(wolverine =>
        {
            wolverine.Discovery.IncludeType<FormPublicationsPendingHandler>();
            wolverine.CodeGeneration.AlwaysUseServiceLocationFor<IFormPublicationRoundService>();
            wolverine.LocalQueue(PublicationQueue).Sequential();
            wolverine.PublishMessage<FormPublicationsPending>().ToLocalQueue(PublicationQueue);
        });
    }

    private static void AddActionQueue(IServiceCollection services, IConfiguration? configuration)
    {
        if (configuration is null || !configuration.GetValue("BusinessForms:ActionWorker:ProcessInBackground", true))
        {
            return;
        }

        services.AddHostedService<FormActionStartup>();
        services.ConfigureWolverine(wolverine =>
        {
            wolverine.Discovery.IncludeType<FormActionsPendingHandler>();
            wolverine.CodeGeneration.AlwaysUseServiceLocationFor<IFormActionRoundService>();
            wolverine.LocalQueue(ActionQueue).Sequential();
            wolverine.PublishMessage<FormActionsPending>().ToLocalQueue(ActionQueue);
        });
    }

    private static void AddDocumentRereadQueue(IServiceCollection services, IConfiguration? configuration)
    {
        if (configuration is null || !configuration.GetValue("BusinessForms:DocumentRereadWorker:ProcessInBackground", true))
        {
            return;
        }

        services.AddHostedService<FormDocumentRereadStartup>();
        services.ConfigureWolverine(wolverine =>
        {
            wolverine.Discovery.IncludeType<FormDocumentRereadsPendingHandler>();
            wolverine.CodeGeneration.AlwaysUseServiceLocationFor<IFormDocumentRereadRoundService>();
            wolverine.LocalQueue(DocumentRereadQueue).Sequential();
            wolverine.PublishMessage<FormDocumentRereadsPending>().ToLocalQueue(DocumentRereadQueue);
        });
    }
}
