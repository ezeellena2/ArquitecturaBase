using ArquitecturaBase.Api.Hosting;

/// <summary>
/// The private modules that this package carries (ADR 0048). The public application has none and runs without them. The private
/// build (harnesses/private-build) adds the other part of this class, with the modules of its manifest: nothing is discovered.
/// </summary>
public partial class Program
{
    internal static IReadOnlyList<PrivateModule> PrivateModules { get; } = ListPrivateModules();

    private static List<PrivateModule> ListPrivateModules()
    {
        List<PrivateModule> modules = [];
        AddPackagedModules(modules);
        return modules;
    }

    static partial void AddPackagedModules(ICollection<PrivateModule> modules);
}
