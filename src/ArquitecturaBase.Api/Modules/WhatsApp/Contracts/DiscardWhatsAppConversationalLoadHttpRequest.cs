namespace ArquitecturaBase.Api.Modules.WhatsApp.Contracts;

/// <summary>CC-D9: the revision of the load the operator saw, so another one is not discarded (409).</summary>
public sealed record DiscardWhatsAppConversationalLoadHttpRequest(long ExpectedRevision);
