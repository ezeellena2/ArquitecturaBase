namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures;
internal static class ResponseContractCapture
{
    // Cada cohorte tiene su variable: por omisión, la de las respuestas de Formularios. Otro módulo pasa la suya, o sus
    // ejemplos caerían en la carpeta de esa cohorte y la exportación conjunta no cerraría su inventario.
    public static async Task WriteAsync(HttpResponseMessage response, string name, CancellationToken cancellationToken, string extension = "json",
        string environment = "FORM_RESPONSES_HTTP_OUTPUT")
    {
        var output = Environment.GetEnvironmentVariable(environment);
        if (string.IsNullOrWhiteSpace(output)) return;
        Directory.CreateDirectory(output);
        await File.WriteAllBytesAsync(Path.Combine(output, name + "." + extension), await response.Content.ReadAsByteArrayAsync(cancellationToken), cancellationToken);
    }
}
