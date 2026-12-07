using System.Reflection;
using ArquitecturaBase.ArchitectureTests.Messaging;
using ArquitecturaBase.ArchitectureTests.Support;

namespace ArquitecturaBase.ArchitectureTests;

/// <summary>
/// ADR 0039: Wolverine entra sólo por el outbox de la unidad de trabajo. Sólo <c>MessageOutbox</c> se suma a la transacción y
/// libera lo guardado; nada confirma por su cuenta; Wolverine se nombra sólo en las carpetas Messaging y en los registros
/// de Infrastructure; y un handler es un adaptador cuyo mensaje lleva sólo ids. Las reglas leen el IL y los tipos de
/// Application, Infrastructure y Api. Los casos de control están en MessagingBoundaryControls.
/// </summary>
public sealed class MessagingBoundaryTests
{
    private const string Outbox = "ArquitecturaBase.Infrastructure.Messaging.MessageOutbox";

    // Sumarse a una transacción y liberar lo guardado es del outbox: en otro lado liberaría una sola vez por scope, o fuera
    // de la unidad de trabajo (AB-293, H1).
    private static readonly string[] OutboxOnly = ["EnlistInOutbox", "EnlistInOutboxAsync", "FlushOutgoingMessagesAsync"];

    // Confirman por su cuenta: el único límite es IUnitOfWork (ADR 0001).
    private static readonly string[] SelfCommitting = ["SaveChangesAndFlushMessagesAsync", "AutoApplyTransactions"];

    private static readonly Assembly[] Production =
    [
        Assembly.Load("ArquitecturaBase.Application"),
        Assembly.Load("ArquitecturaBase.Infrastructure"),
        Assembly.Load("ArquitecturaBase.Api"),
    ];

    [Fact]
    public void Only_the_outbox_enlists_in_a_transaction_and_releases_messages()
    {
        var calls = Production.SelectMany(CallSites.Calls)
            .Where(call => IsWolverine(call.DeclaringType) && OutboxOnly.Contains(call.Method))
            .ToList();

        // Si no viera al outbox, la regla pasaría en silencio.
        Assert.Contains(calls, call => call.Owner == Outbox);
        Assert.Empty(calls.Where(call => call.Owner != Outbox).Select(call => $"{call.Owner}: {call.Method}").Distinct());
    }

    [Fact]
    public void Nothing_commits_messages_on_its_own()
    {
        var calls = Production.SelectMany(CallSites.Calls)
            .Where(call => SelfCommitting.Contains(call.Method))
            .Select(call => $"{call.Owner}: {call.Method}");

        var transactional = Production.SelectMany(assembly => assembly.GetTypes())
            .SelectMany(type => type
                .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Cast<MemberInfo>()
                .Prepend(type))
            .Where(member => member.CustomAttributes.Any(attribute =>
                attribute.AttributeType.Name == "TransactionalAttribute" && IsWolverine(attribute.AttributeType.FullName ?? "")))
            .Select(member => $"{member.DeclaringType?.FullName ?? member.Name}: [Transactional]");

        Assert.Empty(calls.Concat(transactional).Distinct());
    }

    [Fact]
    public void Wolverine_is_named_only_by_messaging_and_registrations()
    {
        // Sólo nuestro código: el generador de JasperFx emite su propio tipo (JasperFx.Generated) en el ensamblado.
        var owners = Production.SelectMany(CallSites.TypeUses)
            .Where(use => IsWolverine(use.Type) && use.Owner.StartsWith("ArquitecturaBase.", StringComparison.Ordinal))
            .Select(use => use.Owner)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        // Un servicio, repositorio o controller que inyectara el bus publicaría fuera de la unidad de trabajo.
        Assert.Contains(Outbox, owners);
        Assert.DoesNotContain(owners, owner => !NamesWolverineByDesign(owner));
    }

    [Fact]
    public void A_handler_is_an_adapter_and_its_message_carries_only_ids()
    {
        // Los controles: el que inyecta una interfaz de servicio y recibe sólo ids pasa; el que lleva un texto y el que
        // resuelve servicios por su cuenta no.
        Assert.Equal(
            [typeof(ControlNamedHandler).FullName!, typeof(ControlResolvingHandler).FullName!],
            HandlerProblems(typeof(MessagingBoundaryTests).Assembly)
                .Select(problem => problem.Handler)
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal));

        Assert.Empty(HandlerProblems(Assembly.Load("ArquitecturaBase.Infrastructure")));
    }

    private static bool IsWolverine(string type) =>
        type.StartsWith("Wolverine.", StringComparison.Ordinal) || type.StartsWith("JasperFx.", StringComparison.Ordinal);

    // El outbox y su registro, en Infrastructure/Messaging, y el registro de cada área, que suma sus handlers.
    private static bool NamesWolverineByDesign(string owner) =>
        owner.StartsWith("ArquitecturaBase.Infrastructure.", StringComparison.Ordinal)
        && (owner.Contains(".Messaging.", StringComparison.Ordinal) || owner.EndsWith("Registration", StringComparison.Ordinal));

    private static IEnumerable<(string Handler, string Problem)> HandlerProblems(Assembly assembly) =>
        assembly.GetTypes()
            .Where(IsHandler)
            .SelectMany(handler => Problems(handler).Select(problem => (handler.FullName!, problem)));

    // Un handler de Wolverine vive en una carpeta Messaging y se llama *Handler (ADR 0039).
    private static bool IsHandler(Type type) =>
        type.IsClass
        && type.Name.EndsWith("Handler", StringComparison.Ordinal)
        && (type.Namespace?.EndsWith(".Messaging", StringComparison.Ordinal) ?? false);

    private static IEnumerable<string> Problems(Type handler)
    {
        if (!handler.IsPublic || !handler.IsSealed)
        {
            yield return "is not public and sealed";
        }

        foreach (var parameter in handler.GetConstructors().SelectMany(constructor => constructor.GetParameters()))
        {
            if (!IsServiceContract(parameter.ParameterType))
            {
                yield return $"injects {parameter.ParameterType.Name}";
            }
        }

        var handles = handler.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(method => method.Name is "Handle" or "HandleAsync")
            .ToList();
        if (handles.Count != 1 || handles[0].GetParameters() is not [var message, .. var rest])
        {
            yield return "does not have a single Handle method with its message";
            yield break;
        }

        foreach (var extra in rest.Where(parameter => parameter.ParameterType != typeof(CancellationToken)))
        {
            yield return $"receives {extra.ParameterType.Name}";
        }

        foreach (var property in message.ParameterType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!IsId(property.PropertyType))
            {
                yield return $"its message carries {property.PropertyType.Name} {property.Name}";
            }
        }
    }

    private static bool IsServiceContract(Type type) =>
        type.IsInterface
        && type.Namespace is { } contracts
        && contracts.StartsWith("ArquitecturaBase.Application.", StringComparison.Ordinal)
        && contracts.EndsWith(".Interfaces.Services", StringComparison.Ordinal);

    // Ids, enums y números: el contenido sigue en nuestras tablas, cifrado (ADR 0015).
    private static bool IsId(Type type)
    {
        var value = Nullable.GetUnderlyingType(type) ?? type;
        return value == typeof(Guid) || value.IsEnum || value == typeof(int) || value == typeof(long);
    }
}
