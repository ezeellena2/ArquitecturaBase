using ArquitecturaBase.Application.Interfaces.Integrations.Files;

namespace ArquitecturaBase.Api.Hosting;

internal static class SecurityHeadersExtensions
{
    /// <summary>
    /// Encabezados de seguridad de la sección 6.9 del spec. La CSP permite exactamente lo que hace el SPA: sus
    /// propios archivos (scripts, estilos y fuentes con hash, servidos desde este mismo origen), los estilos en
    /// línea que escriben los componentes accesibles, sus llamadas a esta misma Api (y, con el almacenamiento privado
    /// prendido, la subida directa de objetos con permiso de un solo uso), el iframe de renovación silenciosa
    /// (/silent-renew.html, del mismo origen), las copias PDF privadas en blob, la vista oficial de un formulario en
    /// WhatsApp (la página de Meta en business.facebook.com, en un iframe) y el formulario que puede terminar en Google.
    /// </summary>
    public static WebApplication UseSecurityHeaders(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var uploadOrigin = app.Services.GetService<IPrivateFileUploadGrantIssuer>()?.UploadOrigin;
        var contentSecurityPolicy = BuildContentSecurityPolicy(uploadOrigin, allowInlineScripts: false);
        var hangfireContentSecurityPolicy = BuildContentSecurityPolicy(uploadOrigin, allowInlineScripts: true);

        app.Use(async (context, next) =>
        {
            // Se decide al entrar al pipeline: MapHangfireDashboard usa UsePathBase y mueve "/hangfire" de Path a PathBase
            // antes de que arranque la respuesta (OnStarting).
            var policy = context.Request.Path.StartsWithSegments(HangfireDashboardExtensions.PathPrefix, StringComparison.OrdinalIgnoreCase)
                ? hangfireContentSecurityPolicy
                : contentSecurityPolicy;

            // Los encabezados se escriben recién cuando arranca la respuesta, no acá: UseExceptionHandler limpia
            // la respuesta antes de armar el 500 y se llevaría puesto todo lo que hubiéramos puesto antes.
            context.Response.OnStarting(state =>
            {
                var headers = ((HttpResponse)state).Headers;
                headers.XContentTypeOptions = "nosniff";
                headers["Referrer-Policy"] = "no-referrer";
                if (headers.ContentSecurityPolicy.Count == 0) headers.ContentSecurityPolicy = policy;

                return Task.CompletedTask;
            }, context.Response);

            await next(context);
        });

        return app;
    }

    private static string BuildContentSecurityPolicy(string? uploadOrigin, bool allowInlineScripts)
    {
        var connectSrc = string.IsNullOrWhiteSpace(uploadOrigin)
            ? "connect-src 'self'; "
            : $"connect-src 'self' {uploadOrigin}; ";
        var scriptSrc = allowInlineScripts
            ? "script-src 'self' 'unsafe-inline'; "
            : "script-src 'self'; ";

        return
            "default-src 'self'; " +
            scriptSrc +
            "style-src 'self' 'unsafe-inline'; " +
            "img-src 'self' data: blob: https:; " +
            "font-src 'self' data:; " +
            connectSrc +
            "media-src 'self' blob:; " +
            "frame-src 'self' blob: https://business.facebook.com; " +
            "frame-ancestors 'self'; " +
            "form-action 'self' https://accounts.google.com; " +
            "base-uri 'self'";
    }
}
