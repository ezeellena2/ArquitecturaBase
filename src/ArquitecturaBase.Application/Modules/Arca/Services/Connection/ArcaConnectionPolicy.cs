using ArquitecturaBase.Application.Modules.Arca.Configuration;
using ArquitecturaBase.Application.Modules.Arca.Models.Connection;
using ArquitecturaBase.Domain.Modules.Arca;
using ArquitecturaBase.Domain.Modules.Arca.Connection;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Application.Modules.Arca.Services.Connection;

/// <summary>
/// Los modos de acceso y servicios que esta instalación ofrece para configurar la conexión con ARCA.
/// </summary>
internal sealed class ArcaConnectionPolicy(ArcaServiceCatalogPolicy catalog, IOptions<ArcaPlatformOptions> platform, IOptions<ArcaRobotOptions> robot)
{
    public Result<ArcaConnection> Start(string cuit, ArcaEnvironment environment, IReadOnlyCollection<ArcaServiceCode> chosen,
        ArcaAccessMode mode, long firstRevision)
    {
        if (mode == ArcaAccessMode.CompanyCertificate)
            return ArcaConnection.Start(cuit, environment, chosen, catalog.InstalledCodes, catalog.RequiredCodes, firstRevision);
        if (!OffersDelegation(mode)) return ArcaConnectionErrors.ModeUnavailable;
        if (platform.Value.ToResponse() is not { } configured) return ArcaConnectionErrors.PlatformNotConfigured;
        return ArcaConnection.StartDelegated(cuit, configured.Cuit, environment, chosen, catalog.InstalledCodes, catalog.RequiredCodes, mode, firstRevision);
    }

    public Result ChooseServices(ArcaConnection connection, IReadOnlyCollection<ArcaServiceCode> chosen) =>
        connection.ChooseServices(chosen, catalog.InstalledCodes, catalog.RequiredCodes);

    public ArcaConnectionResponse Describe(ArcaConnectionRow? row, DateTime nowUtc) =>
        ArcaConnectionResponse.From(row, catalog.Installed, platform.Value.ToResponse(), nowUtc);

    private bool OffersDelegation(ArcaAccessMode mode) => mode switch
    {
        ArcaAccessMode.PlatformDelegation => true,
        ArcaAccessMode.PlatformDelegationAutomated => robot.Value.Enabled,
        _ => false,
    };
}
