namespace ArquitecturaBase.Application.Models.Reports;

/// <summary>What a state says with its color, on the screen and in the PDF. The text always says it too.</summary>
public enum ReportTone
{
    Neutral,
    Success,
    Warning,
    Danger,

    /// <summary>In grey: what is not there.</summary>
    Muted,
}
