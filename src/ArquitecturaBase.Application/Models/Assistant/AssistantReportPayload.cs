namespace ArquitecturaBase.Application.Models.Assistant;

/// <summary>One personal, server-rendered report. The model can select it, never supply its contents or recipient.</summary>
public sealed record AssistantReportPayload(string Text) : AssistantCapabilityPayload
{
    public static AssistantCapabilityReference Reference { get; } = new("business.report", 1);
    public const int MaximumLength = 1600;
}
