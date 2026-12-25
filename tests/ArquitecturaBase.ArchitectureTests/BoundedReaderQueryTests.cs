using System.Reflection;
using System.Text.RegularExpressions;
using ArquitecturaBase.ArchitectureTests.Support;

namespace ArquitecturaBase.ArchitectureTests;

/// <summary>
/// R3, sin JSON ni tablas enteras al leer (paso 16 de la revisión integral del 12/12), lo que se ve sin correr nada:
/// el SQL de los lectores y repositorios no recorre JSON con un camino recursivo (<c>$.**</c>, <c>jsonb_path_query</c>) ni
/// compara con expresiones regulares, que leen y evalúan cada fila; y un método <c>ListAll*</c>, del núcleo o de un módulo, que trae
/// una tabla entera, sólo lo alcanzan, por cualquier ayudante, los casos de uso que declara su módulo en
/// <see cref="IModuleArchitectureContribution.FullLoadUseCases"/>; el núcleo hoy no tiene ninguno. Lo que se lee de más en la base lo mide
/// <c>RowReadBudgetTests</c>, en la integración.
/// </summary>
public sealed partial class BoundedReaderQueryTests
{
    private static readonly Assembly Application = Assembly.Load("ArquitecturaBase.Application");
    private static readonly Assembly Infrastructure = Assembly.Load("ArquitecturaBase.Infrastructure");

    [Fact]
    public void A_recursive_json_path_or_a_regular_expression_is_found_and_a_containment_is_not()
    {
        var owners = UnboundedSqlOwners([typeof(BoundedReaderQueryTests).Assembly],
            owner => owner.EndsWith("ReaderControl", StringComparison.Ordinal));

        Assert.Equal([typeof(RecursiveJsonReaderControl).FullName!, typeof(RegexReaderControl).FullName!], owners);
    }

    [Fact]
    public void Reader_and_repository_sql_does_not_walk_json_recursively_or_match_regular_expressions()
    {
        var found = UnboundedSqlOwners([Infrastructure], IsPersistenceOwner);
        var declared = ModuleTestContributions.All.SelectMany(contribution => contribution.UnboundedSqlReaders)
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);

        var unexpected = found.Where(owner => !declared.ContainsKey(owner)).ToArray();
        Assert.True(unexpected.Length == 0, "Reader SQL that walks JSON recursively or matches regular expressions over every row; keep "
            + $"the cross indexed at write time:{Environment.NewLine}{string.Join(Environment.NewLine, unexpected)}");
        var fixedOwners = declared.Keys.Where(owner => Infrastructure.GetType(owner) is not null && !found.Contains(owner)).ToArray();
        Assert.True(fixedOwners.Length == 0, $"They no longer do; take them out of UnboundedSqlReaders:{Environment.NewLine}"
            + string.Join(Environment.NewLine, fixedOwners));
    }

    [Fact]
    public void Only_declared_use_cases_reach_a_load_of_every_row_through_any_helper()
    {
        var fullLoads = Application.GetTypes()
            .Where(type => type.IsInterface && IsPersistencePort(type.Namespace))
            .SelectMany(type => type.GetMethods().Where(method => method.Name.StartsWith("ListAll", StringComparison.Ordinal))
                .Select(method => (type.FullName!, method.Name)))
            .ToArray();

        var calls = CallSites.ProjectCallsOnPublicPaths(Application);
        var reached = new HashSet<(string Owner, string Method)>(fullLoads);
        bool grew;
        do
        {
            grew = false;
            foreach (var call in calls)
            {
                if (reached.Contains((call.DeclaringType, call.Called)) && reached.Add((call.Owner, call.Method)))
                {
                    grew = true;
                    foreach (var contract in ContractsOf(call.Owner, call.Method))
                    {
                        reached.Add(contract);
                    }
                }
            }
        }
        while (grew);

        var useCases = reached.Where(path => IsUseCase(path.Owner, path.Method)).Select(path => $"{path.Owner}.{path.Method}")
            .Order(StringComparer.Ordinal).ToArray();
        // La igualdad también falla si la búsqueda deja de encontrar los declarados o si uno ya no carga todo.
        var declared = ModuleTestContributions.All.SelectMany(contribution => contribution.FullLoadUseCases.Keys)
            .Order(StringComparer.Ordinal).ToArray();
        Assert.True(useCases.SequenceEqual(declared, StringComparer.Ordinal),
            $"The use cases that load every row are:{Environment.NewLine}{string.Join(Environment.NewLine, useCases)}");
    }

    [Theory]
    [InlineData("ArquitecturaBase.Application.Interfaces.Persistence", true)]
    [InlineData("ArquitecturaBase.Application.Modules.Control.Interfaces.Persistence", true)]
    [InlineData("ArquitecturaBase.Application.Modules.Control.Interfaces.Services", false)]
    public void A_full_load_is_searched_in_the_core_and_in_every_module(string space, bool searched) =>
        Assert.Equal(searched, IsPersistencePort(space));

    private static bool IsPersistencePort(string? space) =>
        space is not null && ModuleNamespaces.Canonical(space) == "ArquitecturaBase.Application.Interfaces.Persistence";

    // El SQL fijo de los lectores y repositorios: también el de un tipo auxiliar de su carpeta (FormCatalogFilterSql).
    private static bool IsPersistenceOwner(string owner) =>
        owner.Contains(".Persistence.Readers.", StringComparison.Ordinal) || owner.Contains(".Persistence.Repositories.", StringComparison.Ordinal);

    private static string[] UnboundedSqlOwners(IEnumerable<Assembly> assemblies, Func<string, bool> inScope) =>
    [
        .. assemblies.SelectMany(CallSites.Literals)
            .Where(literal => inScope(literal.Owner) && UnboundedSql().IsMatch(literal.Value))
            .Select(literal => literal.Owner)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal),
    ];

    private static IEnumerable<(string Owner, string Method)> ContractsOf(string owner, string method)
    {
        if (Application.GetType(owner.Replace('/', '+')) is not { IsInterface: false } type)
        {
            return [];
        }

        return type.GetInterfaces().Where(contract => contract.Assembly == Application).SelectMany(contract =>
        {
            var map = type.GetInterfaceMap(contract);
            return map.TargetMethods.Select((target, index) => (target, index)).Where(pair => pair.target.Name == method)
                .Select(pair => (contract.FullName!, map.InterfaceMethods[pair.index].Name));
        });
    }

    private static bool IsUseCase(string owner, string method) =>
        Application.GetType(owner.Replace('/', '+'))?.GetInterfaces().Any(contract =>
            contract.Namespace is { } space && (space.EndsWith(".Interfaces.Services", StringComparison.Ordinal)
                || space.EndsWith(".Interfaces.Channels", StringComparison.Ordinal))
            && contract.GetMethods().Any(candidate => candidate.Name == method)) == true;

    // Un camino recursivo de JSON o una comparación con expresión regular: el operador ~ (también ~* y !~) entre espacios, una
    // función regexp_* o SIMILAR TO. La contención (@>) y un camino de una clave fija se resuelven con el índice.
    [GeneratedRegex(@"\$\.\*\*|jsonb_path_query|regexp_|SIMILAR\s+TO|\s!?~\*?\s", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UnboundedSql();
}

// Control only: never executed, only its literals are read.
file static class RecursiveJsonReaderControl
{
    public const string Sql = """SELECT jsonb_path_query(r."ValuesJson", '$.**') FROM "BusinessFormRecords" AS r""";

    public static string Read() => Sql + " ";
}

file static class RegexReaderControl
{
    public static string Read() => """SELECT i."Id" FROM "BusinessFormCatalogItems" AS i WHERE i."TextEs" ~ '^[A-Z]'""";
}

file static class ContainmentReaderControl
{
    public static string Read() => """SELECT r."Id" FROM "BusinessFormRecords" AS r WHERE r."ValuesJson" @> @filter::jsonb""";
}
