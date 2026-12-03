using ArquitecturaBase.Application.Interfaces.Channels;

namespace ArquitecturaBase.ArchitectureTests;

public sealed class SupportRequestChannelBoundaryTests
{
    [Fact]
    public void The_support_request_channel_port_lives_in_interfaces_channels_without_naming_optional_modules()
    {
        var port = typeof(ISupportRequestChannel);

        Assert.True(port.IsInterface);
        Assert.Equal("ArquitecturaBase.Application.Interfaces.Channels", port.Namespace);

        var types = port.GetMethods()
            .SelectMany(method => method.GetParameters().Select(parameter => parameter.ParameterType).Append(method.ReturnType))
            .SelectMany(Unwrap)
            .Distinct()
            .ToArray();

        Assert.All(types, type => Assert.DoesNotContain(".Modules.", type.FullName ?? "", StringComparison.Ordinal));
    }

    private static IEnumerable<Type> Unwrap(Type type)
    {
        yield return type;
        if (!type.IsGenericType) yield break;
        foreach (var argument in type.GetGenericArguments().SelectMany(Unwrap))
        {
            yield return argument;
        }
    }
}
