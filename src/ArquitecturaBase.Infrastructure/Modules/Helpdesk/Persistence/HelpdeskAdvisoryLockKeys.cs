using System.Globalization;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk.Persistence;

internal static class HelpdeskAdvisoryLockKeys
{
    public static readonly string Settings = "helpdesk:settings";
    public static readonly string Retention = "helpdesk:retention";

    public static string Requester(Guid requesterUserId) => "helpdesk:requester:" + requesterUserId.ToString("D");

    /// <summary>Los hosts que guardan la misma falla (fase 6) se turnan antes de leer su pedido «Sistema».</summary>
    public static string SystemFailure(string fingerprint) => "helpdesk:failure:" + fingerprint;

    /// <summary>Los pedidos «Sistema» nuevos de un día UTC se cuentan y se crean de a uno, para que el tope valga con varios hosts.</summary>
    public static string SystemRequestsOfDay(DateTime dayUtc) =>
        "helpdesk:system-day:" + dayUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
