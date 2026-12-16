using System.Reflection;
using ArquitecturaBase.ArchitectureTests.Messaging;
using ArquitecturaBase.ArchitectureTests.Support;

namespace ArquitecturaBase.ArchitectureTests;

/// <summary>La unidad de trabajo persiste los mensajes y sólo Infrastructure/Messaging usa el cliente AMQP.</summary>
public sealed class MessagingBoundaryTests
{
    [Fact]
    public void RabbitMQ_is_the_only_message_transport_in_the_application()
    {
        var references = Production.SelectMany(assembly => assembly.GetReferencedAssemblies()).Select(name => name.Name).ToArray();
        Assert.Contains("RabbitMQ.Client", references);
        Assert.DoesNotContain(references, name => name?.StartsWith("Wolverine", StringComparison.Ordinal) == true);
    }

    private const string Outbox = "ArquitecturaBase.Infrastructure.Messaging.MessageOutbox";

    private static readonly Assembly[] Production =
    [
        Assembly.Load("ArquitecturaBase.Application"),
        Assembly.Load("ArquitecturaBase.Infrastructure"),
        Assembly.Load("ArquitecturaBase.Api"),
    ];

    [Fact]
    public void Only_the_unit_of_work_flushes_the_outbox()
    {
        var calls = Production.SelectMany(CallSites.Calls)
            .Where(call => call.DeclaringType == Outbox && call.Method == "SaveAsync")
            .ToArray();
        Assert.NotEmpty(calls);
        Assert.All(calls, call => Assert.Equal("ArquitecturaBase.Infrastructure.Persistence.UnitOfWork", call.Owner));
    }

    [Fact]
    public void Only_messaging_uses_the_broker_client()
    {
        var owners = Production.SelectMany(CallSites.TypeUses)
            .Where(use => use.Type.StartsWith("RabbitMQ.Client.", StringComparison.Ordinal))
            .Select(use => use.Owner)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        Assert.Contains("ArquitecturaBase.Infrastructure.Messaging.RabbitDispatch", owners);
        Assert.All(owners, owner => Assert.StartsWith("ArquitecturaBase.Infrastructure.Messaging.", owner, StringComparison.Ordinal));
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

    private static IEnumerable<(string Handler, string Problem)> HandlerProblems(Assembly assembly) =>
        assembly.GetTypes()
            .Where(IsHandler)
            .SelectMany(handler => Problems(handler).Select(problem => (handler.FullName!, problem)));

    // Un handler de mensajes vive en una carpeta Messaging y se llama *Handler (ADR 0039).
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
        type.IsInterface && type.ResidesIn("ArquitecturaBase.Application.Interfaces.Services");

    // Ids, enums y números: el contenido sigue en nuestras tablas, cifrado (ADR 0015).
    private static bool IsId(Type type)
    {
        var value = Nullable.GetUnderlyingType(type) ?? type;
        return value == typeof(Guid) || value.IsEnum || value == typeof(int) || value == typeof(long);
    }
}
