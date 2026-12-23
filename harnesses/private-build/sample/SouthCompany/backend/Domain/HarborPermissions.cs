namespace ArquitecturaBase.Domain.Modules.Harbor;

public static class HarborPermissions
{
    public const string Read = "harbor.read";
    public const string Export = "harbor.export";

    public static IReadOnlyCollection<string> All { get; } = [Read, Export];

    public static IReadOnlyDictionary<string, IReadOnlyCollection<string>> Includes { get; } =
        new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.Ordinal) { [Export] = [Read] }.AsReadOnly();
}
