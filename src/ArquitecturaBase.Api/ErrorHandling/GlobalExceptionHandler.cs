using ArquitecturaBase.Api.RequestContext;
using ArquitecturaBase.Application.Resources;
using ArquitecturaBase.Domain.Results;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Localization;
using System.Globalization;

namespace ArquitecturaBase.Api.ErrorHandling;

/// <summary>
/// Convierte cualquier excepción en ProblemDetails. Los errores de binding (JSON inválido, fecha sin offset)
/// son un 400 "Request.Invalid"; el resto, un 500 genérico con traceId y el detalle solo en el log.
/// </summary>
internal sealed partial class GlobalExceptionHandler(
    IProblemDetailsService problemDetailsService,
    ILogger<GlobalExceptionHandler> logger)
    : IExceptionHandler
{
    public ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var culture = httpContext.Features.Get<IRequestCultureFeature>()?.RequestCulture;
        if (culture is not null)
        {
            CultureInfo.CurrentCulture = culture.Culture;
            CultureInfo.CurrentUICulture = culture.UICulture;
        }

        ProblemDetails problem;

        if (exception is BadHttpRequestException badRequest)
        {
            problem = ProblemDetailsMapper.Create(
                ErrorType.Validation, ApiErrorCodes.InvalidRequest, ErrorMessages.Get(ApiErrorCodes.InvalidRequest), badRequest.StatusCode);
        }
        else
        {
            // La excepción ya salió del scope del pedido: el log del 500 lleva quién pedía en uno propio (N10). La ruta va en el log
            // mismo (Route), como plantilla y nunca con sus valores: el manejo de errores ya sacó el endpoint del pedido.
            var route = (httpContext.Features.Get<IExceptionHandlerFeature>()?.Endpoint as RouteEndpoint)?.RoutePattern.RawText;
            using (UserLogScope.Begin(logger, httpContext))
            {
                LogUnhandledException(logger, route, exception);
            }

            problem = ProblemDetailsMapper.Create(
                ErrorType.Failure, ApiErrorCodes.Unexpected, ErrorMessages.Get(ApiErrorCodes.Unexpected));
        }

        httpContext.Response.StatusCode = problem.Status ?? StatusCodes.Status500InternalServerError;

        // No se pasa la excepción al contexto: así ningún detalle interno llega a la respuesta.
        return problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problem,
        });
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled exception while processing the request for route {Route}")]
    private static partial void LogUnhandledException(ILogger logger, string? route, Exception exception);
}
