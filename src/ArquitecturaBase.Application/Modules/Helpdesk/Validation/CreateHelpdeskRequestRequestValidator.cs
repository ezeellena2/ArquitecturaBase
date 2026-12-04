using System.Security.Cryptography;
using System.Text.RegularExpressions;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Application.Resources;
using ArquitecturaBase.Domain.Common;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;
using FluentValidation;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Validation;

/// <summary>
/// Antes de subir nada: el tipo, el título y la descripción (recortados) con los largos de la entidad, la pantalla como una
/// ruta de la app sin consulta, fragmento ni caracteres de control, los cuatro textos sólo con lo que Postgres guarda
/// (<see cref="StorableText"/>), el título en una sola línea (<see cref="HelpdeskRequest.IsTitleText"/>), el último error con la forma del traceId de ProblemDetails (W3C) y las capturas: hasta 5 de
/// 5 MiB, PNG o JPG por sus bytes y sin repetir. Si la instalación puede guardarlas lo decide el servicio.
/// </summary>
internal sealed partial class CreateHelpdeskRequestRequestValidator : AbstractValidator<CreateHelpdeskRequestRequest>
{
    public CreateHelpdeskRequestRequestValidator()
    {
        RuleFor(request => request.Type).Must(type => HelpdeskRequestCodes.TypeOf(type) is not null)
            .WithMessage(_ => Message(HelpdeskRequestErrors.TypeInvalid));

        RuleFor(request => request.Title).Cascade(CascadeMode.Stop)
            .Must(title => title?.Trim().Length > 0).WithMessage(_ => Message(HelpdeskRequestErrors.TitleRequired))
            .Must(title => title!.Trim().Length <= HelpdeskRequest.MaxTitleLength).WithMessage(_ => Message(HelpdeskRequestErrors.TitleTooLong))
            .Must(title => HelpdeskRequest.IsTitleText(title!.Trim())).WithMessage(_ => Message(HelpdeskRequestErrors.TitleInvalid));

        RuleFor(request => request.Description).Cascade(CascadeMode.Stop)
            .Must(description => description?.Trim().Length > 0).WithMessage(_ => Message(HelpdeskRequestErrors.DescriptionRequired))
            .Must(description => description!.Trim().Length <= HelpdeskRequest.MaxDescriptionLength)
            .WithMessage(_ => Message(HelpdeskRequestErrors.DescriptionTooLong))
            .Must(description => StorableText.IsStorable(description!.Trim())).WithMessage(_ => Message(HelpdeskRequestErrors.DescriptionInvalid));

        RuleFor(request => request.ScreenName)
            .Must(name => !string.IsNullOrWhiteSpace(name) && name.Length <= HelpdeskRequest.MaxScreenNameLength && StorableText.IsStorable(name))
            .WithMessage(_ => Message(HelpdeskRequestErrors.ScreenInvalid));

        RuleFor(request => request.ScreenPath)
            .Must(path => path is { Length: <= HelpdeskRequest.MaxScreenPathLength } && ScreenPathFormat().IsMatch(path) && StorableText.IsStorable(path))
            .WithMessage(_ => Message(HelpdeskRequestErrors.ScreenInvalid));

        RuleFor(request => request.LastTraceId).Must(traceId => traceId is null || TraceIdFormat().IsMatch(traceId))
            .WithMessage(_ => Message(HelpdeskRequestErrors.TraceIdInvalid));

        RuleFor(request => request.Captures).Cascade(CascadeMode.Stop)
            .Must(captures => captures.Count <= HelpdeskRequest.MaxAttachments).WithMessage(_ => Message(HelpdeskRequestErrors.TooManyAttachments))
            .Must(captures => captures.All(capture => capture is { Length: > 0 and <= HelpdeskRequest.MaxAttachmentBytes }))
            .WithMessage(_ => Message(HelpdeskRequestErrors.AttachmentTooLarge))
            .Must(captures => captures.All(capture => HelpdeskRequest.AttachmentContentTypeOf(capture) is not null))
            .WithMessage(_ => Message(HelpdeskRequestErrors.AttachmentTypeInvalid))
            .Must(captures => captures.Select(capture => Convert.ToHexString(SHA256.HashData(capture))).Distinct(StringComparer.Ordinal).Count() == captures.Count)
            .WithMessage(_ => Message(HelpdeskRequestErrors.AttachmentRepeated))
            .OverridePropertyName("files");

        RuleFor(request => request.VideoKey)
            .Must(videoKey => videoKey is null || HelpdeskRequest.TryParseVideoKey(videoKey, out _))
            .WithMessage(_ => Message(HelpdeskRequestErrors.VideoKeyInvalid));
    }

    private static string Message(Error error) => ErrorMessages.Get(error.Code);

    internal static bool IsValidScreenPath(string? path) =>
        path is { Length: <= HelpdeskRequest.MaxScreenPathLength } && ScreenPathFormat().IsMatch(path) && StorableText.IsStorable(path);

    internal static bool IsValidTraceId(string? traceId) => traceId is null || TraceIdFormat().IsMatch(traceId);

    // Una ruta de la app: empieza con una sola barra y no trae consulta, fragmento, espacios, caracteres de control ni barras
    // invertidas.
    [GeneratedRegex(@"^/(?!/)[^\s\p{Cc}?#\\]*$", RegexOptions.CultureInvariant)]
    private static partial Regex ScreenPathFormat();

    // Activity.Id en formato W3C, el que ProblemDetailsMapper pone en traceId: versión, trace-id, parent-id y flags.
    [GeneratedRegex("^00-[0-9a-f]{32}-[0-9a-f]{16}-[0-9a-f]{2}$", RegexOptions.CultureInvariant)]
    private static partial Regex TraceIdFormat();
}
