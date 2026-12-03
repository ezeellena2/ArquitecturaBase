using ArquitecturaBase.Domain.Modules.Helpdesk;

namespace ArquitecturaBase.Domain.UnitTests.Modules.Helpdesk;

public sealed class HelpdeskSettingsTests
{
    [Fact]
    public void Created_settings_start_with_defaults_at_revision_zero()
    {
        var settings = HelpdeskSettings.Create();

        Assert.Equal(HelpdeskSettings.SingletonId, settings.Id);
        Assert.Equal((100, 5, 90, 0L), (settings.MaxVideoMiB, settings.MaxRecordingMinutes, settings.ClosedRequestRetentionDays, settings.Revision));
    }

    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(100, 10, 3650)]
    [InlineData(50, 3, 180)]
    public void Update_within_bounds_saves_values_and_advances_the_revision(int maxVideoMiB, int maxRecordingMinutes, int retentionDays)
    {
        var settings = HelpdeskSettings.Create();

        var updated = settings.Update(0, maxVideoMiB, maxRecordingMinutes, retentionDays);

        Assert.True(updated.IsSuccess);
        Assert.Equal((maxVideoMiB, maxRecordingMinutes, retentionDays, 1L),
            (settings.MaxVideoMiB, settings.MaxRecordingMinutes, settings.ClosedRequestRetentionDays, settings.Revision));
    }

    [Fact]
    public void Update_with_a_stale_revision_conflicts_without_changing_values()
    {
        var settings = HelpdeskSettings.Create();
        Assert.True(settings.Update(0, 40, 4, 60).IsSuccess);

        var conflict = settings.Update(0, 80, 8, 120);

        Assert.Equal(HelpdeskSettingsErrors.RevisionConflict, conflict.Error);
        Assert.Equal((40, 4, 60, 1L), (settings.MaxVideoMiB, settings.MaxRecordingMinutes, settings.ClosedRequestRetentionDays, settings.Revision));
    }

    [Theory]
    [InlineData(0, 5, 90)]
    [InlineData(101, 5, 90)]
    [InlineData(100, 0, 90)]
    [InlineData(100, 11, 90)]
    [InlineData(100, 5, 0)]
    [InlineData(100, 5, 3651)]
    public void Update_out_of_bounds_fails_without_changing_values_or_revision(int maxVideoMiB, int maxRecordingMinutes, int retentionDays)
    {
        var settings = HelpdeskSettings.Create();

        var invalid = settings.Update(0, maxVideoMiB, maxRecordingMinutes, retentionDays);

        Assert.Equal(HelpdeskSettingsErrors.Invalid, invalid.Error);
        Assert.Equal((100, 5, 90, 0L), (settings.MaxVideoMiB, settings.MaxRecordingMinutes, settings.ClosedRequestRetentionDays, settings.Revision));
    }
}
