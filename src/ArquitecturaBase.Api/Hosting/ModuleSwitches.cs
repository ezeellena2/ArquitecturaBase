namespace ArquitecturaBase.Api.Hosting;

internal sealed class ModuleSwitches(IConfiguration configuration)
{
    // Both service and route composition use the flags captured at startup.
    private readonly Dictionary<string, bool> enabled = configuration.GetSection("Modules").GetChildren()
        .ToDictionary(section => section.Key, section => section.GetValue("Enabled", true), StringComparer.OrdinalIgnoreCase);

    internal bool IsModuleEnabled(string module) => enabled.GetValueOrDefault(module, true);

    internal bool BelongsToDisabledModule(string? qualifiedName)
    {
        if (qualifiedName?.StartsWith("ArquitecturaBase.", StringComparison.Ordinal) != true)
        {
            return false;
        }

        var parts = qualifiedName.Split('.', 5);
        return parts.Length >= 4 && parts[2] == "Modules" && !IsModuleEnabled(parts[3]);
    }
}
