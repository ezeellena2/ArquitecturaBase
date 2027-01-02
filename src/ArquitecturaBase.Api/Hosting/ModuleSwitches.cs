namespace ArquitecturaBase.Api.Hosting;

/// <summary>Both service and route composition use the flags captured at startup (ADR 0040).</summary>
internal sealed class ModuleSwitches
{
    private readonly Dictionary<string, bool> enabled;

    // The modules that Program.cs composes: the template asks for each of its own by name.
    private readonly HashSet<string> packaged = new(StringComparer.OrdinalIgnoreCase);

    private readonly HashSet<string> enabledPrivate = new(StringComparer.Ordinal);

    internal ModuleSwitches(IConfiguration configuration, IReadOnlyCollection<PrivateModule> privateModules)
    {
        enabled = configuration.GetSection("Modules").GetChildren()
            .ToDictionary(section => section.Key, section => section.GetValue("Enabled", true), StringComparer.OrdinalIgnoreCase);

        // A private module is off by default, and only an installation that the operator assigned it to can turn it on (ADR 0048).
        foreach (var module in privateModules)
        {
            packaged.Add(module.Id);
            enabled[module.Id] = configuration.GetValue($"Modules:{module.Id}:Enabled", false);
            if (enabled[module.Id] && !module.Installations.Contains(configuration["Installation:Id"], StringComparer.Ordinal))
            {
                throw new InvalidOperationException($"The module {module.Id} is not assigned to this installation (Installation:Id).");
            }

            if (enabled[module.Id])
            {
                enabledPrivate.Add(module.Id);
            }
        }
    }

    internal bool IsModuleEnabled(string module)
    {
        packaged.Add(module);
        return enabled.GetValueOrDefault(module, true);
    }

    /// <summary>A private module that this installation has: by its exact Id, which also names the folder of its web files.</summary>
    internal bool IsPrivateModuleEnabled(string module) => enabledPrivate.Contains(module);

    /// <summary>After composing: turning on a module that this package does not carry stops the start instead of being ignored.</summary>
    internal void EnsureEveryEnabledModuleIsPackaged()
    {
        if (enabled.FirstOrDefault(flag => flag.Value && !packaged.Contains(flag.Key)).Key is { } unknown)
        {
            throw new InvalidOperationException($"This package does not carry the module {unknown}, which the configuration turns on.");
        }
    }

    internal bool BelongsToDisabledModule(string? qualifiedName)
    {
        if (qualifiedName?.StartsWith("ArquitecturaBase.", StringComparison.Ordinal) != true)
        {
            return false;
        }

        var parts = qualifiedName.Split('.', 5);
        return parts.Length >= 4 && parts[2] == "Modules" && !enabled.GetValueOrDefault(parts[3], true);
    }
}
