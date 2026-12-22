namespace ArquitecturaBase.Application.Models.StructuredData;

/// <summary>The name of a form as a channel writes it: with its emoji in front when it has one (IW2-B).</summary>
public static class StructuredFormTitle
{
    public static string With(string? icon, string name) => string.IsNullOrEmpty(icon) ? name : icon + " " + name;
}
