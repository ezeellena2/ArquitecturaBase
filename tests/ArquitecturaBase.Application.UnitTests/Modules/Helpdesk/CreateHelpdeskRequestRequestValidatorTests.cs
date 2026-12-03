using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Application.Modules.Helpdesk.Validation;
using ArquitecturaBase.Application.Resources;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using FluentValidation.Results;

namespace ArquitecturaBase.Application.UnitTests.Modules.Helpdesk;

/// <summary>
/// El alta antes del límite: lo obligatorio, los largos de la entidad, la pantalla como ruta de la app, el último error con
/// la forma del traceId de ProblemDetails y las capturas, PNG o JPG por los bytes, hasta 5 de 5 MiB y sin repetir. Sin
/// almacenamiento privado el tope es 0, pero eso depende de la instalación y lo prueba el servicio.
/// </summary>
public sealed class CreateHelpdeskRequestRequestValidatorTests
{
    internal static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];
    internal static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 4, 5, 6];
    private const string TraceId = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01";

    [Fact]
    public async Task A_complete_request_with_a_png_and_a_jpg_is_valid()
    {
        var result = await ValidateAsync(Request() with { Captures = [Png, Jpeg] });

        Assert.True(result.IsValid, string.Join("; ", result.Errors));
    }

    [Theory]
    [InlineData("type", null, "Helpdesk.Request.TypeInvalid")]
    [InlineData("type", "bug", "Helpdesk.Request.TypeInvalid")]
    [InlineData("title", null, "Helpdesk.Request.TitleRequired")]
    [InlineData("title", "   ", "Helpdesk.Request.TitleRequired")]
    [InlineData("description", null, "Helpdesk.Request.DescriptionRequired")]
    [InlineData("screenName", null, "Helpdesk.Request.ScreenInvalid")]
    [InlineData("screenPath", null, "Helpdesk.Request.ScreenInvalid")]
    public async Task What_is_missing_or_unknown_is_rejected_on_its_field(string field, string? value, string code)
    {
        var request = field switch
        {
            "type" => Request() with { Type = value },
            "title" => Request() with { Title = value },
            "description" => Request() with { Description = value },
            "screenName" => Request() with { ScreenName = value },
            _ => Request() with { ScreenPath = value },
        };

        AssertSingle(await ValidateAsync(request), field, code);
    }

    [Theory]
    [InlineData("title", HelpdeskRequest.MaxTitleLength, "Helpdesk.Request.TitleTooLong")]
    [InlineData("description", HelpdeskRequest.MaxDescriptionLength, "Helpdesk.Request.DescriptionTooLong")]
    [InlineData("screenName", HelpdeskRequest.MaxScreenNameLength, "Helpdesk.Request.ScreenInvalid")]
    public async Task The_lengths_of_the_entity_are_the_limits(string field, int maxLength, string code)
    {
        CreateHelpdeskRequestRequest With(int length) => field switch
        {
            "title" => Request() with { Title = new string('a', length) },
            "description" => Request() with { Description = new string('a', length) },
            _ => Request() with { ScreenName = new string('a', length) },
        };

        Assert.True((await ValidateAsync(With(maxLength))).IsValid);
        AssertSingle(await ValidateAsync(With(maxLength + 1)), field, code);
    }

    [Fact]
    public async Task The_title_and_the_description_count_without_the_spaces_around()
    {
        var request = Request() with { Title = "  " + new string('a', HelpdeskRequest.MaxTitleLength) + "  " };

        Assert.True((await ValidateAsync(request)).IsValid);
    }

    [Theory]
    [InlineData("title", "No guarda\0", "Helpdesk.Request.TitleInvalid")]
    [InlineData("title", "No guarda {high}", "Helpdesk.Request.TitleInvalid")]
    [InlineData("description", "Al tocar\0 Guardar", "Helpdesk.Request.DescriptionInvalid")]
    [InlineData("description", "Al tocar {low} Guardar", "Helpdesk.Request.DescriptionInvalid")]
    [InlineData("screenName", "Formu\0larios", "Helpdesk.Request.ScreenInvalid")]
    [InlineData("screenName", "Formularios {high}", "Helpdesk.Request.ScreenInvalid")]
    [InlineData("screenPath", "/forms/\0", "Helpdesk.Request.ScreenInvalid")]
    [InlineData("screenPath", "/forms/\u0007/123", "Helpdesk.Request.ScreenInvalid")]
    [InlineData("screenPath", "/forms/{high}", "Helpdesk.Request.ScreenInvalid")]
    public async Task A_text_that_cannot_be_stored_is_rejected_on_its_field_before_uploading(string field, string text, string code)
    {
        // xUnit cambia una mitad suelta por U+FFFD al serializar los datos: se arma acá.
        var value = text.Replace("{high}", "\uD83D", StringComparison.Ordinal).Replace("{low}", "\uDE00", StringComparison.Ordinal);
        var request = field switch
        {
            "title" => Request() with { Title = value },
            "description" => Request() with { Description = value },
            "screenName" => Request() with { ScreenName = value },
            _ => Request() with { ScreenPath = value },
        };

        AssertSingle(await ValidateAsync(request), field, code);
    }

    [Fact]
    public async Task A_title_with_a_whole_emoji_is_valid()
    {
        Assert.True((await ValidateAsync(Request() with { Title = "No guarda 😀", ScreenName = "Formularios 😀" })).IsValid);
    }

    // El título es el resumen del ticket, y Jira rechaza uno con saltos de línea: se frena antes de subir las capturas.
    [Theory]
    [InlineData("Una línea\nY otra")]
    [InlineData("Con\ttabulación")]
    public async Task A_title_on_more_than_one_line_is_rejected_before_uploading(string title)
    {
        AssertSingle(await ValidateAsync(Request() with { Title = title }), "title", "Helpdesk.Request.TitleInvalid");
    }

    [Fact]
    public async Task A_description_on_several_lines_is_valid()
    {
        Assert.True((await ValidateAsync(Request() with { Description = "Al tocar Guardar.\nNo pasa nada." })).IsValid);
    }

    [Theory]
    [InlineData("/forms/123")]
    [InlineData("/")]
    [InlineData("/settings/users/0193a7e2")]
    public async Task A_screen_path_of_the_app_is_valid(string path)
    {
        Assert.True((await ValidateAsync(Request() with { ScreenPath = path })).IsValid);
    }

    [Theory]
    [InlineData("/forms?id=123")]
    [InlineData("/forms#top")]
    [InlineData("forms/123")]
    [InlineData("//evil.example.com/forms")]
    [InlineData("https://example.com/forms")]
    [InlineData("/forms with spaces")]
    public async Task A_screen_path_with_a_query_a_fragment_or_another_site_is_rejected(string path)
    {
        AssertSingle(await ValidateAsync(Request() with { ScreenPath = path }), "screenPath", "Helpdesk.Request.ScreenInvalid");
    }

    [Fact]
    public async Task A_screen_path_over_its_length_is_rejected()
    {
        var path = "/" + new string('a', HelpdeskRequest.MaxScreenPathLength);

        AssertSingle(await ValidateAsync(Request() with { ScreenPath = path }), "screenPath", "Helpdesk.Request.ScreenInvalid");
    }

    [Fact]
    public async Task Without_a_last_error_the_request_is_valid()
    {
        Assert.True((await ValidateAsync(Request() with { LastTraceId = null })).IsValid);
    }

    [Theory]
    [InlineData("0af7651916cd43dd8448eb211c80319c")]
    [InlineData("00-0AF7651916CD43DD8448EB211C80319C-B7AD6B7169203331-01")]
    [InlineData("00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331")]
    [InlineData("0HN7:00000001")]
    [InlineData("")]
    public async Task A_last_error_without_the_form_of_the_api_trace_id_is_rejected(string traceId)
    {
        AssertSingle(await ValidateAsync(Request() with { LastTraceId = traceId }), "lastTraceId", "Helpdesk.Request.TraceIdInvalid");
    }

    [Fact]
    public async Task A_screenshot_that_is_not_a_png_or_a_jpg_by_its_bytes_is_rejected()
    {
        byte[] gif = [0x47, 0x49, 0x46, 0x38, 0x39, 0x61, 1, 2];

        AssertSingle(await ValidateAsync(Request() with { Captures = [Png, gif] }), "files", "Helpdesk.Request.AttachmentTypeInvalid");
    }

    [Fact]
    public async Task An_empty_screenshot_or_one_over_five_mebibytes_is_rejected()
    {
        var large = new byte[HelpdeskRequest.MaxAttachmentBytes + 1];
        Png.CopyTo(large, 0);
        var exact = new byte[HelpdeskRequest.MaxAttachmentBytes];
        Png.CopyTo(exact, 0);

        Assert.True((await ValidateAsync(Request() with { Captures = [exact] })).IsValid);
        AssertSingle(await ValidateAsync(Request() with { Captures = [large] }), "files", "Helpdesk.Request.AttachmentTooLarge");
        AssertSingle(await ValidateAsync(Request() with { Captures = [[]] }), "files", "Helpdesk.Request.AttachmentTooLarge");
    }

    [Fact]
    public async Task More_screenshots_than_the_limit_are_rejected()
    {
        var captures = Enumerable.Range(0, HelpdeskRequest.MaxAttachments + 1).Select(Distinct).ToArray();

        Assert.True((await ValidateAsync(Request() with { Captures = captures[..^1] })).IsValid);
        AssertSingle(await ValidateAsync(Request() with { Captures = captures }), "files", "Helpdesk.Request.TooManyAttachments");
    }

    [Fact]
    public async Task The_same_screenshot_twice_is_rejected()
    {
        AssertSingle(await ValidateAsync(Request() with { Captures = [Png, [.. Png]] }), "files", "Helpdesk.Request.AttachmentRepeated");
    }

    [Fact]
    public async Task An_absent_or_well_formed_video_key_is_valid()
    {
        var key = HelpdeskRequest.VideoKeyFor(Guid.CreateVersion7(), Guid.CreateVersion7());

        Assert.True((await ValidateAsync(Request())).IsValid);
        Assert.True((await ValidateAsync(Request() with { VideoKey = key })).IsValid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("uploads/other/key")]
    [InlineData("helpdesk/videos/not-a-guid/0193a0c0-0000-7000-8000-000000000001")]
    [InlineData("helpdesk/videos/0193a0c0-0000-7000-8000-000000000001/../../etc")]
    public async Task A_malformed_video_key_is_rejected_on_video_key_before_uploading(string videoKey)
    {
        AssertSingle(await ValidateAsync(Request() with { VideoKey = videoKey }), "videoKey", "Helpdesk.Request.VideoKeyInvalid");
    }

    internal static CreateHelpdeskRequestRequest Request() =>
        new("problem", "No guarda el formulario", "Al tocar Guardar no pasa nada.", "Formularios", "/forms/123", TraceId, []);

    private static byte[] Distinct(int index) => [.. Png, (byte)index];

    private static Task<ValidationResult> ValidateAsync(CreateHelpdeskRequestRequest request) =>
        new CreateHelpdeskRequestRequestValidator().ValidateAsync(request, TestContext.Current.CancellationToken);

    private static void AssertSingle(ValidationResult result, string field, string code)
    {
        var error = Assert.Single(result.Errors);
        Assert.Equal(field, error.PropertyName, ignoreCase: true);
        Assert.Equal(ErrorMessages.Get(code), error.ErrorMessage);
    }
}
