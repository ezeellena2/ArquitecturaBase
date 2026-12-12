namespace ArquitecturaBase.Domain.Modules.WhatsApp;

public static class WhatsAppResumeTemplateReply
{
    public const int RevisionLength = 64;

    public static bool IsRevision(string? revision) => revision is { Length: RevisionLength }
        && revision.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f');

    // Seal the approved preview into the same reply payload Meta sends back. It is neither a credential nor personal data.
    public static string Id(string revision) => IsRevision(revision)
        ? "CONTINUE:" + revision
        : throw new ArgumentException("The approval revision must be a lowercase SHA-256 value.", nameof(revision));
}
