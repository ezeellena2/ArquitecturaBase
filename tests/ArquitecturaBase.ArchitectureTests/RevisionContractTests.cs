using System.Reflection;
using ArquitecturaBase.ArchitectureTests.Support;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Routing;

namespace ArquitecturaBase.ArchitectureTests;

/// <summary>
/// Toda edición de configuración interna compara una revisión bajo el lock de la fila y responde 409 si cambió (N2, ADR 0018):
/// el cuerpo de cada PUT o PATCH, del núcleo o de un módulo, lleva la revisión que leyó la pantalla. Sin ella, el último en
/// guardar pisa al anterior sin aviso. Lo que no la lleva se declara con su motivo: acá lo del núcleo, y en
/// <see cref="IModuleArchitectureContribution.WritesWithoutRevision"/> lo de cada módulo.
/// </summary>
public sealed class RevisionContractTests
{
    private static readonly Assembly ApiAssembly = Assembly.Load("ArquitecturaBase.Api");

    private static readonly Dictionary<string, string> CoreWritesWithoutRevision = new(StringComparer.Ordinal)
    {
        ["MeController.ConfirmEmail"] = "Lo confirma un código, no edita un borrador.",
    };

    [Fact]
    public void Every_write_of_a_resource_carries_the_expected_revision_or_declares_why_not()
    {
        var writes = ResourceWrites(ApiAssembly.GetTypes().Where(type => typeof(ControllerBase).IsAssignableFrom(type)));
        var declared = CoreWritesWithoutRevision.Concat(ModuleTestContributions.All.SelectMany(contribution => contribution.WritesWithoutRevision))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);

        var offenders = OffendersAmong(writes);
        var undeclared = offenders.Except(declared.Keys, StringComparer.Ordinal).ToArray();
        Assert.True(
            undeclared.Length == 0,
            "These PUT or PATCH actions edit the resource without a long ExpectedRevision in their body (N2, ADR 0018): "
            + string.Join(", ", undeclared));

        // Una excepción que ya lleva la revisión, o que ya no existe, sale de la lista.
        var stale = declared.Keys.Except(offenders, StringComparer.Ordinal).ToArray();
        Assert.True(stale.Length == 0, "They carry the revision or no longer exist; take them out: " + string.Join(", ", stale));

        // Si la búsqueda dejara de encontrarlas, la regla pasaría en silencio: el núcleo solo tiene la edición de una cuenta, de
        // un rol, del perfil, de una sección de la configuración y de las tareas programadas.
        Assert.True(writes.Length - offenders.Length >= 5, $"Expected at least 5 resource writes with revision, found {writes.Length - offenders.Length}: the search broke.");
    }

    [Fact]
    public void The_rule_reports_a_resource_write_without_the_expected_revision()
    {
        var writes = ResourceWrites([typeof(ControllerWithoutRevision)]);

        Assert.Equal(["ControllerWithoutRevision.Update", "ControllerWithoutRevision.UpdateSection"], OffendersAmong(writes));
    }

    private static MethodInfo[] ResourceWrites(IEnumerable<Type> controllers) =>
        [.. controllers
            .SelectMany(controller => controller.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
            .Where(action => action.GetCustomAttributes<HttpMethodAttribute>().Any(attribute => attribute is HttpPutAttribute or HttpPatchAttribute))];

    private static string[] OffendersAmong(IEnumerable<MethodInfo> writes) =>
        [.. writes
            .Where(action => BodyOf(action)?.GetProperty("ExpectedRevision") is not { PropertyType: var type } || (type != typeof(long) && type != typeof(long?)))
            .Select(action => $"{action.DeclaringType!.Name}.{action.Name}")];

    // El cuerpo se marca con [FromBody] o lo infiere [ApiController]: el parámetro de un contrato propio, sin otro origen.
    private static Type? BodyOf(MethodInfo action) =>
        action.GetParameters().SingleOrDefault(parameter =>
            parameter.GetCustomAttribute<FromBodyAttribute>() is not null
            || (parameter.ParameterType is { IsClass: true, Namespace: { } space } && space.StartsWith("ArquitecturaBase.", StringComparison.Ordinal)
                && !parameter.GetCustomAttributes().OfType<IBindingSourceMetadata>().Any()))?.ParameterType;

    /// <summary>Ediciones sin revisión y con ella, para ver que la regla separa las dos.</summary>
    private sealed class ControllerWithoutRevision
    {
        public object? Received { get; private set; }

        [HttpPut("{id:guid}")]
        public void Update([FromRoute] Guid id, [FromBody] BodyWithoutRevision body) => Received = (id, body);

        [HttpPut("{id:guid}/section")]
        public void UpdateSection([FromRoute] Guid id, [FromBody] BodyWithoutRevision body) => Received = (id, body);

        [HttpPatch]
        public void Patch([FromBody] BodyWithRevision body) => Received = body;

        [HttpPut]
        public void Replace([FromBody] BodyWithRequiredRevision body) => Received = body;

        [HttpPut("inferred")]
        public void ReplaceInferred(BodyWithRevision body) => Received = body;
    }

    private sealed record BodyWithoutRevision(string Name);

    private sealed record BodyWithRevision(string Name, long ExpectedRevision);

    private sealed record BodyWithRequiredRevision(string Name, long? ExpectedRevision);
}
