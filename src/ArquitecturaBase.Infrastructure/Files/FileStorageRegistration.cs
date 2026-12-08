using ArquitecturaBase.Application.Interfaces.Integrations.Files;
using ArquitecturaBase.Infrastructure.Jobs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArquitecturaBase.Infrastructure.Files;

internal static class FileStorageRegistration
{
    public static IServiceCollection AddFileStorage(this IServiceCollection services)
    {
        services.AddOptions<FileStorageOptions>().BindConfiguration(FileStorageOptions.SectionName)
            .Validate(options => options.IsValid(), "FileStorage requires a private container and an explicit Azure credential mode.")
            .ValidateOnStart();
        services.AddSingleton<IPrivateFileStore, AzureBlobFileStore>();
        services.AddSingleton<IPrivateFileUploadGrantIssuer, AzureBlobUploadGrantIssuer>();
        services.AddSingleton<IFileContentProcessor, FileContentProcessor>();
        services.AddSingleton<IImageInspector, SkiaImageInspector>();
        services.AddSingleton<PrivateFileCleanupJob>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHangfireRecurringJob, PrivateFileCleanupJob>(
            provider => provider.GetRequiredService<PrivateFileCleanupJob>()));
        return services;
    }
}
