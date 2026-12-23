using System.Collections.Concurrent;
using System.Globalization;
using System.Resources;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Resources;

/// <summary>
/// Textos de Errors.resx. La clave de un error es su código (Area.Entidad.Motivo).
/// El idioma sale de <see cref="CultureInfo.CurrentUICulture"/>, que en la API fija RequestLocalization.
/// <para>
/// Un módulo privado no puede sumar los suyos acá, que es público (ADR 0048): los tiene en su
/// <c>Modules/&lt;Id&gt;/Resources/Errors.resx</c>, y sus códigos empiezan con su Id.
/// </para>
/// </summary>
public static class ErrorMessages
{
    internal static ResourceManager ResourceManager { get; } =
        new("ArquitecturaBase.Application.Resources.Errors", typeof(ErrorMessages).Assembly);

    private static readonly ConcurrentDictionary<string, ResourceManager?> ModuleResources = new(StringComparer.Ordinal);

    public static string? Find(string key) =>
        ResourceManager.GetString(key, CultureInfo.CurrentUICulture)
        ?? ModuleResources.GetOrAdd(key.Split('.', 2)[0], OfModule)?.GetString(key, CultureInfo.CurrentUICulture);

    public static string Get(string key) => Find(key) ?? key;

    public static string Title(ErrorType type) => Get("Title." + Enum.GetName(type));

    private static ResourceManager? OfModule(string module)
    {
        var name = $"ArquitecturaBase.Application.Modules.{module}.Resources.Errors";
        var assembly = typeof(ErrorMessages).Assembly;
        return assembly.GetManifestResourceInfo(name + ".resources") is null ? null : new ResourceManager(name, assembly);
    }
}
