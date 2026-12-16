namespace ArquitecturaBase.Application.Modules.BusinessForms.Models;

/// <summary>A fed catalog: its key, when its source last answered or failed, and until when a host holds its refresh.</summary>
public sealed record FormCatalogFeedRow(string Key, DateTime? RefreshedAtUtc, DateTime? FailedAtUtc, DateTime? LeaseUntilUtc)
{
    public static readonly TimeSpan RefreshEvery = TimeSpan.FromDays(1);
    public static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(15);

    public DateTime NextCheckUtc(DateTime nowUtc)
    {
        var due = FailedAtUtc is { } failed ? failed + RetryAfter : RefreshedAtUtc + RefreshEvery ?? nowUtc;
        return LeaseUntilUtc is { } lease && lease > due ? lease : due;
    }
}
