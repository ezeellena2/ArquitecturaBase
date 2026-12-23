namespace ArquitecturaBase.Api.Hosting;

/// <summary>
/// Code of one company inside the application (ADR 0048). <paramref name="Id"/> is opaque and stable: it names its folder
/// <c>Modules/&lt;Id&gt;</c>, never the company. Only <paramref name="Installations"/> may turn it on.
/// </summary>
internal sealed record PrivateModule(
    string Id,
    IReadOnlyCollection<string> Installations,
    Action<IServiceCollection, IConfiguration> AddServices);
