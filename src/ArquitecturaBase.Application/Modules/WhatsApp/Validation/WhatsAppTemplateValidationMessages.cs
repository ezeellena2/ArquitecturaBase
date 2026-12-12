using System.Globalization;
using System.Resources;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Validation;

/// <summary>The texts of the sends through an approved template (resume and form), in the module's own resources.</summary>
internal static class WhatsAppTemplateValidationMessages
{
    internal static ResourceManager ResourceManager { get; } = new("ArquitecturaBase.Application.Modules.WhatsApp.Resources.TemplateValidation",
        typeof(WhatsAppTemplateValidationMessages).Assembly);

    public static string BodyFixed => Get(nameof(BodyFixed));
    public static string RevisionInvalid => Get(nameof(RevisionInvalid));
    public static string ConsentRequired => Get(nameof(ConsentRequired));

    private static string Get(string key) => ResourceManager.GetString(key, CultureInfo.CurrentUICulture)
        ?? throw new InvalidOperationException("The WhatsApp template validation text is missing.");
}
