using Microsoft.AspNetCore.Localization;
using ArquitecturaBase.Application.Interfaces.Services;

namespace ArquitecturaBase.Api.Localization;

internal static class LocalizationExtensions
{
    private static readonly string[] SupportedCultures = ["es", "en"];

    /// <summary>
    /// Resuelve en memoria el idioma del encabezado <c>Accept-Language</c> sin tocar Redis ni la base (EC-1: para rechazos
    /// tempranos de <c>UseGlobalRequestLimits</c> antes de <c>UseRequestLocalization</c>).
    /// </summary>
    internal static System.Globalization.CultureInfo ResolveHeaderOrDefaultCulture(HttpContext context)
    {
        var requested = context.Request.GetTypedHeaders().AcceptLanguage;
        foreach (var entry in requested.OrderByDescending(item => item.Quality ?? 1.0))
        {
            var value = entry.Value.Value;
            if (string.IsNullOrWhiteSpace(value)) continue;
            var separator = value.IndexOf('-');
            var neutral = separator > 0 ? value[..separator] : value;
            var matched = SupportedCultures.FirstOrDefault(culture =>
                string.Equals(culture, neutral, StringComparison.OrdinalIgnoreCase));
            if (matched is not null)
            {
                return System.Globalization.CultureInfo.GetCultureInfo(matched);
            }
        }

        return System.Globalization.CultureInfo.GetCultureInfo(SupportedCultures[0]);
    }

    /// <summary>Español por defecto e inglés. El idioma sale de Accept-Language, que envía el front.</summary>
    public static IServiceCollection AddRequestLocalizationDefaults(this IServiceCollection services) =>
        services.Configure<RequestLocalizationOptions>(options =>
        {
            options.SetDefaultCulture(SupportedCultures[0])
                .AddSupportedCultures(SupportedCultures)
                .AddSupportedUICultures(SupportedCultures);

            options.RequestCultureProviders =
            [
                new AcceptLanguageHeaderRequestCultureProvider(),
                new CustomRequestCultureProvider(async context =>
                {
                    if (!context.Request.Path.StartsWithSegments("/api")
                        && !context.Request.Path.StartsWithSegments("/account")
                        && !context.Request.Path.StartsWithSegments("/connect"))
                    {
                        return null;
                    }

                    var settings = await context.RequestServices.GetRequiredService<ISystemSettingsService>()
                        .GetPresentationAsync(context.RequestAborted);
                    return new ProviderCultureResult(settings.Value.DefaultCulture);
                }),
            ];
            options.ApplyCurrentCultureToResponseHeaders = true;
        });
}
