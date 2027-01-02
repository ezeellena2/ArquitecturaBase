namespace ArquitecturaBase.Application.Models.ExternalData;

/// <summary>What was read from another database and when.</summary>
public sealed record ExternalDataSnapshot<T>(T Content, DateTime ReadAtUtc)
{
    public override string ToString() => "ExternalDataSnapshot { Content = [REDACTED] }";
}
