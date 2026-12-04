using System.Globalization;
using ArquitecturaBase.Application.Channels;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Resources;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

/// <summary>
/// Assembles the screen view of the main WhatsApp assistant agent: stored or default settings, sendable forms, business knowledge,
/// engine availability and the built-in Support case when Support is installed.
/// </summary>
internal sealed class WhatsAppAssistantAgentReadPolicy(
    IWhatsAppAssistantAgentReader reader,
    IStructuredFormSource forms,
    IBusinessKnowledgeSource knowledge,
    IAssistantOperations operations,
    ISupportRequestChannel support)
{
    private readonly ISupportRequestChannel supportChannel = support ?? new UnavailableSupportRequestChannel();

    public async Task<bool> IsSupportInstalledAsync(CancellationToken cancellationToken) =>
        (await supportChannel.FindAccessAsync(Guid.Empty, cancellationToken)).IsEnabled;

    public async Task<Result<WhatsAppAssistantAgentResponse>> ReadAsync(CancellationToken cancellationToken)
    {
        var culture = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en" ? "en" : "es";
        var row = await reader.FindMainAsync(cancellationToken);
        var defaults = WhatsAppAssistantAgent.Create(culture);
        var formRows = await forms.ListAssistantFormsAsync(culture, cancellationToken);
        var businessKnowledge = await knowledge.ReadAsync(culture, cancellationToken);
        var availability = await operations.GetAvailabilityAsync(cancellationToken);
        var supportInstalled = await IsSupportInstalledAsync(cancellationToken);
        var supportCase = supportInstalled
            ? new WhatsAppAssistantSupportCaseResponse(
                AssistantTerminalTexts.Get("SupportCaseWhen", culture),
                row?.SupportCaseActive ?? defaults.SupportCaseActive)
            : null;
        return new WhatsAppAssistantAgentResponse(
            row?.Revision ?? 0,
            row?.OriginalCulture ?? culture,
            row?.Profile ?? defaults.Profile,
            row?.Cases ?? defaults.Cases,
            row?.Fallback ?? defaults.Fallback,
            row?.Limits ?? defaults.Limits,
            [.. formRows.Select(form => new WhatsAppAssistantFormResponse(form.DefinitionId, form.Name, form.OfferWhen))],
            businessKnowledge,
            availability,
            supportCase);
    }
}
