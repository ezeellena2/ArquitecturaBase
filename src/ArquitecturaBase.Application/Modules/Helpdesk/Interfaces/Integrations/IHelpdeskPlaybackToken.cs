namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;

/// <summary>Emite el permiso temporal de reproducción para un adjunto de video y una persona.</summary>
public interface IHelpdeskPlaybackToken
{
    string Issue(Guid actorUserId, Guid requestId, Guid fileId);
}
