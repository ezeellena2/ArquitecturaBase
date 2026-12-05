using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Application.Modules.Helpdesk.Services;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Files;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging.Abstractions;

namespace ArquitecturaBase.Application.UnitTests.Modules.Helpdesk;

/// <summary>
/// Los topes de «Nuevo pedido»: las capturas y el video según el almacenamiento privado y Configuración › Soporte, los largos,
/// la versión y, desde la fase 5, si la instalación clasifica los pedidos, que es sólo mientras su IA está disponible.
/// </summary>
public sealed class HelpdeskLimitsServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_limits_follow_the_entity_the_settings_the_private_storage_and_the_version()
    {
        var defaults = await LimitsAsync(new MemoryPrivateFileStore());
        var configured = await LimitsAsync(new MemoryPrivateFileStore(), new HelpdeskSettingsResponse(40, 8, 120, 7, 3));
        var off = await LimitsAsync(new MemoryPrivateFileStore(available: false), new HelpdeskSettingsResponse(40, 8, 120, 7, 3));

        Assert.Equal((5, 5L * 1024 * 1024, 100L * 1024 * 1024, 300, 120, 4000, "abc1234"),
            (defaults.MaxCaptures, defaults.MaxCaptureBytes, defaults.MaxVideoBytes, defaults.MaxRecordingSeconds,
                defaults.MaxTitleLength, defaults.MaxDescriptionLength, defaults.Version));
        Assert.Equal(["image/png", "image/jpeg"], defaults.AcceptedTypes);
        Assert.Equal(["video/mp4", "video/quicktime", "video/webm"], defaults.VideoTypes);

        Assert.Equal((40L * 1024 * 1024, 480), (configured.MaxVideoBytes, configured.MaxRecordingSeconds));
        // Without private storage there is no video: its caps and types are not sent (AB-257), as classifies only when true.
        Assert.Equal((0, 0L, 0, null), (off.MaxCaptures, off.MaxVideoBytes, off.MaxRecordingSeconds, off.VideoTypes));
    }

    [Theory]
    [InlineData("available", true)]
    [InlineData("notConfigured", false)]
    [InlineData("paused", false)]
    [InlineData("modelNotQualified", false)]
    [InlineData("notInstalled", false)]
    public async Task The_installation_classifies_the_requests_only_while_its_assistant_is_available(string availability, bool classifies)
    {
        var withStorage = await LimitsAsync(new MemoryPrivateFileStore(), availability: availability);
        var withoutStorage = await LimitsAsync(new MemoryPrivateFileStore(available: false), availability: availability);

        Assert.Equal((classifies, classifies), (withStorage.Classifies, withoutStorage.Classifies));
    }

    private static async Task<HelpdeskLimitsResponse> LimitsAsync(MemoryPrivateFileStore store, HelpdeskSettingsResponse? settings = null,
        string availability = "notConfigured") =>
        (await new HelpdeskLimitsService(store, new FakeSettings(settings), new FixedVersion(), new FixedAvailability(availability),
            NullLogger<HelpdeskLimitsService>.Instance).GetAsync(Ct)).Value;

    private sealed class FakeSettings(HelpdeskSettingsResponse? response) : IHelpdeskSettingsReader
    {
        public Task<HelpdeskSettingsResponse> FindAsync(CancellationToken cancellationToken) =>
            Task.FromResult(response ?? HelpdeskSettingsResponse.From(HelpdeskSettings.Create()));
    }

    private sealed class FixedVersion : IHelpdeskAppVersion
    {
        public string Version => "abc1234";
    }

    /// <summary>El motor de IA que sólo dice su disponibilidad: los topes no le piden nada más.</summary>
    private sealed class FixedAvailability(string state) : IAssistantOperations
    {
        public Task<AssistantAvailabilityResponse> GetAvailabilityAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new AssistantAvailabilityResponse(state));

        public Task<Result<AssistantOperationAcceptedResponse>> SubmitAsync(AssistantOperationRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The limits only ask whether the assistant is available.");

        public Task<Result> CancelAsync(AssistantChannelContext context, Guid requestId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The limits only ask whether the assistant is available.");

        public Task<Result<AssistantOperationResponse>> GetAsync(AssistantChannelContext context, Guid requestId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The limits only ask whether the assistant is available.");
    }
}
