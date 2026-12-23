namespace ArquitecturaBase.Domain.Modules.Lighthouse;

public static class LighthousePermissions
{
    public const string Read = "lighthouse.read";
    public const string Export = "lighthouse.export";

    public static IReadOnlyCollection<string> All { get; } = [Read, Export];

    public static IReadOnlyDictionary<string, IReadOnlyCollection<string>> Includes { get; } =
        new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.Ordinal) { [Export] = [Read] }.AsReadOnly();
}
