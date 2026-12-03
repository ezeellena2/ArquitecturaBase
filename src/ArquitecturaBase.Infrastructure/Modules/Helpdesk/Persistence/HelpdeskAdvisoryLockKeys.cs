namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk.Persistence;

internal static class HelpdeskAdvisoryLockKeys
{
    public static readonly string Settings = "helpdesk:settings";
    public static readonly string Retention = "helpdesk:retention";

    public static string Requester(Guid requesterUserId) => "helpdesk:requester:" + requesterUserId.ToString("D");
}
