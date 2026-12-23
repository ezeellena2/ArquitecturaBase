using System.Globalization;
using System.Threading.RateLimiting;
using ArquitecturaBase.Api.ErrorHandling;
using ArquitecturaBase.Application.Common.RateLimiting;
using ArquitecturaBase.Application.Interfaces.Integrations.Request;
using ArquitecturaBase.Application.Resources;
using ArquitecturaBase.Domain.Authentication;
using ArquitecturaBase.Domain.Results;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Api.RateLimiting;

internal static class RateLimitingExtensions
{
    public const string LoginCodePolicy = "login-code";
    public const string LoginVerifyPolicy = "login-verify";

    /// <summary>The files of a report and their preview, which hold memory and a core while they are made.</summary>
    public const string ReportFilesPolicy = "report-files";

    private const int ReportFilesAtOnce = 3;
    private const int ReportFilesWaiting = 10;

    public static IServiceCollection AddRateLimitingPolicies(this IServiceCollection services)
    {
        services.AddOptions<RateLimitingOptions>()
            .BindConfiguration(RateLimitingOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddRateLimiter(options =>
        {
            // El default es 503; el spec pide 429 con retryAfter.
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = WriteRejectionAsync;

            options.AddPolicy(LoginCodePolicy, context =>
            {
                var settings = SettingsOf(context);
                return FixedWindowByIp(context, settings.LoginCodePermitLimit, settings.LoginCodeWindowMinutes);
            });

            options.AddPolicy(LoginVerifyPolicy, context =>
            {
                var settings = SettingsOf(context);
                return FixedWindowByIp(context, settings.LoginVerifyPermitLimit, settings.LoginVerifyWindowMinutes);
            });

            // One at a time per person: whoever goes over the sheets of a preview leaves the last one waiting and the one before it goes. Then
            // the ones of the whole copy. In this order and here, because a policy of its own runs after the global limiter: the one that
            // waits for its own turn would take the place of another person.
            options.AddPolicy(ReportFilesPolicy, _ => RateLimitPartition.GetNoLimiter(string.Empty));
            options.GlobalLimiter = PartitionedRateLimiter.CreateChained(
                OfReportFiles(PersonOf, new() { PermitLimit = 1, QueueLimit = 1, QueueProcessingOrder = QueueProcessingOrder.NewestFirst }),
                OfReportFiles(_ => ReportFilesPolicy, new() { PermitLimit = ReportFilesAtOnce, QueueLimit = ReportFilesWaiting }));
        });

        return services;
    }

    private static PartitionedRateLimiter<HttpContext> OfReportFiles(Func<HttpContext, string> partition, ConcurrencyLimiterOptions limits) =>
        PartitionedRateLimiter.Create<HttpContext, string>(context =>
            context.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName == ReportFilesPolicy
                ? RateLimitPartition.GetConcurrencyLimiter(partition(context), _ => limits) : RateLimitPartition.GetNoLimiter(string.Empty));

    private static string PersonOf(HttpContext context) => context.RequestServices.GetRequiredService<ICurrentUser>().UserId?.ToString() ?? "anonymous";

    private static RateLimitingOptions SettingsOf(HttpContext context) =>
        context.RequestServices.GetRequiredService<IOptions<RateLimitingOptions>>().Value;

    /// <summary>
    /// Una ventana fija por IP, con una IPv6 agrupada por su /64 (<see cref="AddressPartition"/>, N20): la de /account y
    /// la de un módulo (el webhook de WhatsApp) salen de acá.
    /// </summary>
    internal static RateLimitPartition<string> FixedWindowByIp(HttpContext context, int permitLimit, int windowMinutes) =>
        RateLimitPartition.GetFixedWindowLimiter(
            AddressPartition.Of(context.Connection.RemoteIpAddress),
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = permitLimit,
                Window = TimeSpan.FromMinutes(windowMinutes),
                QueueLimit = 0,
            });

    private static async ValueTask WriteRejectionAsync(OnRejectedContext context, CancellationToken cancellationToken) =>
        await WriteRejectionAsync(context.HttpContext, context.Lease);

    /// <summary>
    /// El rechazo común: mismo formato que los demás errores, con retryAfter en segundos (encabezado y cuerpo). Lo usa también
    /// un límite que se toma fuera del middleware, como las subidas de un módulo.
    /// </summary>
    internal static async Task WriteRejectionAsync(HttpContext httpContext, RateLimitLease lease)
    {
        var previousCulture = CultureInfo.CurrentCulture;
        var previousUiCulture = CultureInfo.CurrentUICulture;
        if (httpContext.Features.Get<Microsoft.AspNetCore.Localization.IRequestCultureFeature>() is null)
        {
            var culture = Localization.LocalizationExtensions.ResolveHeaderOrDefaultCulture(httpContext);
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;
        }

        var problem = ProblemDetailsMapper.Create(
            ErrorType.TooManyRequests, ApiErrorCodes.TooManyRequests, ErrorMessages.Get(ApiErrorCodes.TooManyRequests));
        CultureInfo.CurrentCulture = previousCulture;
        CultureInfo.CurrentUICulture = previousUiCulture;

        var seconds = lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter)
            ? Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)) : 1;
        httpContext.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
        problem.Extensions[LoginCodeErrors.RetryAfterKey] = seconds;

        httpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;

        // TryWriteAsync y no WriteAsync: si el cliente no acepta JSON (Accept: text/plain), WriteAsync lanza y el
        // rechazo termina en un 500 sin Retry-After. Así sale igual el 429, y UseStatusCodePages le pone texto plano.
        await httpContext.RequestServices.GetRequiredService<IProblemDetailsService>().TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problem,
        });
    }
}
