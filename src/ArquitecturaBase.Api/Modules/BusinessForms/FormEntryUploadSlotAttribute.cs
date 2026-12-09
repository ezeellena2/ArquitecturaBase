using ArquitecturaBase.Api.RateLimiting;
using ArquitecturaBase.Application.Interfaces.Integrations.Request;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace ArquitecturaBase.Api.Modules.BusinessForms;

[AttributeUsage(AttributeTargets.Method)]
public sealed class FormEntryUploadSlotAttribute : Attribute, IAsyncResourceFilter
{
    internal const long MaximumRequestBytes = 101L * 1024 * 1024;

    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        var http = context.HttpContext;
        if (!MediaTypeHeaderValue.TryParse(http.Request.ContentType, out var mediaType)
            || !mediaType.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase))
        {
            await next();
            return;
        }

        var services = http.RequestServices;
        var person = services.GetRequiredService<ICurrentUser>().UserId
            ?? throw new InvalidOperationException("An entry upload slot needs the person of the request.");
        using var lease = await services.GetRequiredService<FormEntryUploadLimiter>().AcquireAsync(person, http.RequestAborted);
        if (!lease.IsAcquired)
        {
            await RateLimitingExtensions.WriteRejectionAsync(http, lease);
            context.Result = new EmptyResult();
            return;
        }

        try
        {
            var options = services.GetRequiredService<IOptions<FormOptions>>().Value;
            http.Request.Form = await FormEntryMultipart.ReadAsync(http, mediaType, options, http.RequestAborted);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException)
        {
            // Match the validation response from MVC when its multipart value provider cannot read a form.
            context.ModelState.TryAddModelError(string.Empty, exception, services.GetRequiredService<IModelMetadataProvider>()
                .GetMetadataForType(typeof(IFormCollection)));
            context.Result = services.GetRequiredService<IOptions<ApiBehaviorOptions>>().Value.InvalidModelStateResponseFactory(context);
            return;
        }
        await next();
    }
}
