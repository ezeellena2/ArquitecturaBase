using ArquitecturaBase.Domain.Common;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Domain.Modules.Helpdesk;

/// <summary>The bounds of a number of Configuración › Soporte and the value it has until someone saves another.</summary>
public readonly record struct HelpdeskSettingRange(int Minimum, int Maximum, int Default)
{
    public bool Contains(int value) => value >= Minimum && value <= Maximum;
}

/// <summary>
/// Configuración › Soporte (JT31, JT37, JT62, SO33 and SO63): the video caps, after how many days closed requests are removed from
/// the app and how long a resolved problem waits for «¿Se arregló?».
/// One row, whose key is <see cref="SingletonId"/>: without it every value is its default and the revision is 0.
/// </summary>
public sealed class HelpdeskSettings : Entity, IAuditable
{
    public const string SingletonIdValue = "0193a0c0-0000-7000-8000-000000000002";
    public static readonly Guid SingletonId = new(SingletonIdValue);

    public static readonly HelpdeskSettingRange MaxVideoMiBRange = new(1, 100, 100);
    public static readonly HelpdeskSettingRange MaxRecordingMinutesRange = new(1, 10, 5);
    public static readonly HelpdeskSettingRange ClosedRequestRetentionDaysRange = new(1, 3650, 90);

    /// <summary>«Esperar la confirmación» (JT62): the days a resolved problem asks «¿Se arregló?», counted from <c>ClosedAtUtc</c>.</summary>
    public static readonly HelpdeskSettingRange ConfirmationDaysRange = new(1, 90, 7);

    private HelpdeskSettings()
        : base(SingletonId)
    {
    }

    public int MaxVideoMiB { get; private set; } = MaxVideoMiBRange.Default;
    public int MaxRecordingMinutes { get; private set; } = MaxRecordingMinutesRange.Default;
    public int ClosedRequestRetentionDays { get; private set; } = ClosedRequestRetentionDaysRange.Default;
    public int ConfirmationDays { get; private set; } = ConfirmationDaysRange.Default;
    public long Revision { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public DateTime? ModifiedAtUtc { get; private set; }
    public Guid? ModifiedBy { get; private set; }

    public static HelpdeskSettings Create() => new();

    public Result Update(long expectedRevision, int maxVideoMiB, int maxRecordingMinutes, int closedRequestRetentionDays, int confirmationDays)
    {
        if (expectedRevision != Revision) return HelpdeskSettingsErrors.RevisionConflict;
        if (!MaxVideoMiBRange.Contains(maxVideoMiB)
            || !MaxRecordingMinutesRange.Contains(maxRecordingMinutes)
            || !ClosedRequestRetentionDaysRange.Contains(closedRequestRetentionDays)
            || !ConfirmationDaysRange.Contains(confirmationDays))
        {
            return HelpdeskSettingsErrors.Invalid;
        }

        if ((MaxVideoMiB, MaxRecordingMinutes, ClosedRequestRetentionDays, ConfirmationDays)
            == (maxVideoMiB, maxRecordingMinutes, closedRequestRetentionDays, confirmationDays))
        {
            return Result.Success();
        }

        (MaxVideoMiB, MaxRecordingMinutes, ClosedRequestRetentionDays, ConfirmationDays) =
            (maxVideoMiB, maxRecordingMinutes, closedRequestRetentionDays, confirmationDays);
        Revision = checked(Revision + 1);
        return Result.Success();
    }

    public override string ToString() => $"HelpdeskSettings {{ Revision = {Revision} }}";
}
