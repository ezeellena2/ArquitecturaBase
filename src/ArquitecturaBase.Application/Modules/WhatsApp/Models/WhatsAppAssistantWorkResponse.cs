using ArquitecturaBase.Application.Models.Assistant;
namespace ArquitecturaBase.Application.Modules.WhatsApp.Models;
public sealed record WhatsAppAssistantWorkResponse(Guid RequestId,AssistantOperationRequest? Operation)
{
    public bool ShouldSubmit {get;init;}=true;
    public bool RecoverOnly {get;init;}
    /// <summary>
    /// AB-437: the wamid of the person's message on which Meta shows «escribiendo…» while the engine prepares the answer. Only a turn
    /// that starts now and that the saved agent answers carries it; a turn that only waits for the engine, or Atención manual, never.
    /// </summary>
    public string? TypingMessageId {get;init;}
    public override string ToString()=>"WhatsAppAssistantWorkResponse { Content = [REDACTED] }";
}
