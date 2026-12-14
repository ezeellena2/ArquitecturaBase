using System.Collections.Concurrent;
using Microsoft.Extensions.Http;

namespace ArquitecturaBase.Api.IntegrationTests.Support;

/// <summary>
/// R4, terceros a pedido (paso 16 de la revisión integral del 12/12): cuenta los pedidos que salen por cada cliente HTTP con
/// nombre del host. Todos los terceros (Meta, Jira, los proveedores de IA, ARCA, MCP, Google) van por el
/// <see cref="IHttpClientFactory"/>, y este filtro pone el contador delante de los handlers de cada cliente, también delante
/// del doble que lo atiende en las pruebas.
/// </summary>
public sealed class ExternalCallCounter : IHttpMessageHandlerBuilderFilter
{
    private readonly ConcurrentQueue<string> calls = new();

    /// <summary>Cada pedido como «cliente MÉTODO host/ruta», en orden.</summary>
    public IReadOnlyList<string> Calls => [.. calls];

    public void Clear() => calls.Clear();

    public Action<HttpMessageHandlerBuilder> Configure(Action<HttpMessageHandlerBuilder> next)
    {
        ArgumentNullException.ThrowIfNull(next);

        return builder =>
        {
            next(builder);
            builder.AdditionalHandlers.Insert(0, new CountingHandler(builder.Name ?? "(sin nombre)", calls));
        };
    }

    private sealed class CountingHandler(string client, ConcurrentQueue<string> calls) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            calls.Enqueue($"{client} {request.Method} {request.RequestUri?.Host}{request.RequestUri?.AbsolutePath}");
            return base.SendAsync(request, cancellationToken);
        }
    }
}
