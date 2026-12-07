using ArquitecturaBase.Domain.Modules.Helpdesk;

namespace ArquitecturaBase.Domain.UnitTests.Modules.Helpdesk;

public sealed class HelpdeskSettingsTests
{
    [Fact]
    public void Created_settings_start_with_defaults_at_revision_zero()
    {
        var settings = HelpdeskSettings.Create();

        Assert.Equal(HelpdeskSettings.SingletonId, settings.Id);
        Assert.Equal((100, 5, 90, 7, 0L), Values(settings));
    }

    [Theory]
    [InlineData(1, 1, 1, 1)]
    [InlineData(100, 10, 3650, 90)]
    [InlineData(50, 3, 180, 14)]
    public void Update_within_bounds_saves_values_and_advances_the_revision(int maxVideoMiB, int maxRecordingMinutes, int retentionDays,
        int confirmationDays)
    {
        var settings = HelpdeskSettings.Create();

        var updated = settings.Update(0, maxVideoMiB, maxRecordingMinutes, retentionDays, confirmationDays);

        Assert.True(updated.IsSuccess);
        Assert.Equal((maxVideoMiB, maxRecordingMinutes, retentionDays, confirmationDays, 1L), Values(settings));
    }

    [Fact]
    public void Update_with_a_stale_revision_conflicts_without_changing_values()
    {
        var settings = HelpdeskSettings.Create();
        Assert.True(settings.Update(0, 40, 4, 60, 10).IsSuccess);

        var conflict = settings.Update(0, 80, 8, 120, 20);

        Assert.Equal(HelpdeskSettingsErrors.RevisionConflict, conflict.Error);
        Assert.Equal((40, 4, 60, 10, 1L), Values(settings));
    }

    [Fact]
    public void Update_with_the_same_values_keeps_the_revision()
    {
        var settings = HelpdeskSettings.Create();

        Assert.True(settings.Update(0, 100, 5, 90, 7).IsSuccess);
        Assert.Equal((100, 5, 90, 7, 0L), Values(settings));

        Assert.True(settings.Update(0, 50, 3, 180, 14).IsSuccess);
        Assert.Equal((50, 3, 180, 14, 1L), Values(settings));

        Assert.True(settings.Update(1, 50, 3, 180, 14).IsSuccess);
        Assert.Equal((50, 3, 180, 14, 1L), Values(settings));

        var stale = settings.Update(0, 50, 3, 180, 14);
        Assert.Equal(HelpdeskSettingsErrors.RevisionConflict, stale.Error);
    }

    [Theory]
    [InlineData(0, 5, 90, 7)]
    [InlineData(101, 5, 90, 7)]
    [InlineData(100, 0, 90, 7)]
    [InlineData(100, 11, 90, 7)]
    [InlineData(100, 5, 0, 7)]
    [InlineData(100, 5, 3651, 7)]
    [InlineData(100, 5, 90, 0)]
    [InlineData(100, 5, 90, 91)]
    public void Update_out_of_bounds_fails_without_changing_values_or_revision(int maxVideoMiB, int maxRecordingMinutes, int retentionDays,
        int confirmationDays)
    {
        var settings = HelpdeskSettings.Create();

        var invalid = settings.Update(0, maxVideoMiB, maxRecordingMinutes, retentionDays, confirmationDays);

        Assert.Equal(HelpdeskSettingsErrors.Invalid, invalid.Error);
        Assert.Equal((100, 5, 90, 7, 0L), Values(settings));
    }

    private static (int, int, int, int, long) Values(HelpdeskSettings settings) =>
        (settings.MaxVideoMiB, settings.MaxRecordingMinutes, settings.ClosedRequestRetentionDays, settings.ConfirmationDays, settings.Revision);
}
