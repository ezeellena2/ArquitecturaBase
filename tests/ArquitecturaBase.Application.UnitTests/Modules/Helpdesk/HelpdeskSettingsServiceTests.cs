using System.Globalization;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Application.Modules.Helpdesk.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Validation;
using ArquitecturaBase.Application.UnitTests.TestDoubles;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging.Abstractions;

namespace ArquitecturaBase.Application.UnitTests.Modules.Helpdesk;

public sealed class HelpdeskSettingsServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Settings_nobody_saved_read_defaults_at_revision_zero()
    {
        var fixture = new Fixture();

        var settings = await fixture.Service.GetAsync(Ct);

        Assert.True(settings.IsSuccess);
        Assert.Equal(new HelpdeskSettingsResponse(100, 5, 90, 7, 0), settings.Value);
        Assert.Equal(0, fixture.UnitOfWork.Transactions);
    }

    [Fact]
    public async Task The_first_save_creates_the_settings_with_its_values_in_one_transaction_under_the_lock()
    {
        var fixture = new Fixture();

        var saved = await fixture.Service.UpdateAsync(new(0, 50, 3, 180, 14), Ct);

        Assert.True(saved.IsSuccess);
        Assert.Equal(new HelpdeskSettingsResponse(50, 3, 180, 14, 1), saved.Value);
        Assert.NotNull(fixture.Stored);
        Assert.Equal((1, 1, 1, CommitPolicy.OnSuccess),
            (fixture.Locks, fixture.UnitOfWork.Transactions, fixture.UnitOfWork.Commits, fixture.UnitOfWork.LastPolicy));
        Assert.Equal(new HelpdeskSettingsResponse(50, 3, 180, 14, 1), (await fixture.Service.GetAsync(Ct)).Value);
    }

    [Fact]
    public async Task A_later_save_updates_the_saved_row_and_advances_the_revision()
    {
        var fixture = new Fixture();
        Assert.True((await fixture.Service.UpdateAsync(new(0, 50, 3, 180, 14), Ct)).IsSuccess);

        var saved = await fixture.Service.UpdateAsync(new(1, 25, 8, 30, 3), Ct);

        Assert.True(saved.IsSuccess);
        Assert.Equal(new HelpdeskSettingsResponse(25, 8, 30, 3, 2), saved.Value);
        Assert.Equal(1, fixture.Added);
    }

    [Fact]
    public async Task Saving_the_same_values_adds_no_row_before_the_first_save_and_keeps_the_revision_after()
    {
        var fixture = new Fixture();

        var defaults = await fixture.Service.UpdateAsync(new(0, 100, 5, 90, 7), Ct);
        Assert.True(defaults.IsSuccess);
        Assert.Equal(new HelpdeskSettingsResponse(100, 5, 90, 7, 0), defaults.Value);
        Assert.Null(fixture.Stored);
        Assert.Equal(0, fixture.Added);

        Assert.True((await fixture.Service.UpdateAsync(new(0, 50, 3, 180, 14), Ct)).IsSuccess);
        var unchanged = await fixture.Service.UpdateAsync(new(1, 50, 3, 180, 14), Ct);
        Assert.True(unchanged.IsSuccess);
        Assert.Equal(new HelpdeskSettingsResponse(50, 3, 180, 14, 1), unchanged.Value);
        Assert.Equal(1, fixture.Added);
    }

    [Fact]
    public async Task A_save_with_a_stale_revision_conflicts_without_changing_the_settings()
    {
        var fixture = new Fixture();
        Assert.True((await fixture.Service.UpdateAsync(new(0, 50, 3, 180, 14), Ct)).IsSuccess);

        var stale = await fixture.Service.UpdateAsync(new(0, 80, 6, 365, 30), Ct);

        Assert.Equal(HelpdeskSettingsErrors.RevisionConflict, stale.Error);
        Assert.Equal((50, 3, 180, 14, 1L), (fixture.Stored!.MaxVideoMiB, fixture.Stored.MaxRecordingMinutes,
            fixture.Stored.ClosedRequestRetentionDays, fixture.Stored.ConfirmationDays, fixture.Stored.Revision));
    }

    [Theory]
    [InlineData(0, 5, 90, 7, "maxVideoMiB")]
    [InlineData(101, 5, 90, 7, "maxVideoMiB")]
    [InlineData(100, 0, 90, 7, "maxRecordingMinutes")]
    [InlineData(100, 11, 90, 7, "maxRecordingMinutes")]
    [InlineData(100, 5, 0, 7, "closedRequestRetentionDays")]
    [InlineData(100, 5, 3651, 7, "closedRequestRetentionDays")]
    [InlineData(100, 5, 90, 0, "confirmationDays")]
    [InlineData(100, 5, 90, 91, "confirmationDays")]
    public async Task A_value_out_of_its_range_is_refused_on_its_field_and_saves_nothing(int maxVideoMiB, int maxRecordingMinutes, int retentionDays,
        int confirmationDays, string field)
    {
        var fixture = new Fixture();

        var result = await fixture.Service.UpdateAsync(new(0, maxVideoMiB, maxRecordingMinutes, retentionDays, confirmationDays), Ct);

        Assert.Equal([field], Assert.IsType<ValidationError>(result.Error).Errors.Keys);
        Assert.Null(fixture.Stored);
        Assert.Equal(0, fixture.UnitOfWork.Transactions);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(90)]
    public async Task The_confirmation_window_accepts_from_1_to_90_days(int confirmationDays)
    {
        var fixture = new Fixture();

        var saved = await fixture.Service.UpdateAsync(new(0, 100, 5, 90, confirmationDays), Ct);

        Assert.True(saved.IsSuccess);
        Assert.Equal(confirmationDays, fixture.Stored!.ConfirmationDays);
    }

    [Theory]
    [InlineData("es", "Ingresá un número entre 1 y 90.")]
    [InlineData("en", "Enter a number between 1 and 90.")]
    public async Task The_confirmation_window_message_names_its_bounds(string culture, string expected)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);

            var result = await new Fixture().Service.UpdateAsync(new(0, 100, 5, 90, 91), Ct);

            Assert.Equal([expected], Assert.IsType<ValidationError>(result.Error).Errors["confirmationDays"]);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Theory]
    [InlineData("es", "Ingresá un número entre 1 y 3.650.")]
    [InlineData("en", "Enter a number between 1 and 3,650.")]
    public async Task The_range_message_comes_from_errors_with_the_bounds_in_the_request_language(string culture, string expected)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);

            var result = await new Fixture().Service.UpdateAsync(new(0, 100, 5, 3651, 7), Ct);

            Assert.Equal([expected], Assert.IsType<ValidationError>(result.Error).Errors["closedRequestRetentionDays"]);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public async Task Missing_values_or_a_negative_revision_are_refused_on_their_fields()
    {
        var missing = await new Fixture().Service.UpdateAsync(new(null, null, null, null, null), Ct);
        var negative = await new Fixture().Service.UpdateAsync(new(-1, 100, 5, 90, 7), Ct);

        Assert.Equal(["closedRequestRetentionDays", "confirmationDays", "expectedRevision", "maxRecordingMinutes", "maxVideoMiB"],
            Assert.IsType<ValidationError>(missing.Error).Errors.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(["expectedRevision"], Assert.IsType<ValidationError>(negative.Error).Errors.Keys);
    }

    private sealed class Fixture : IHelpdeskSettingsReader, IHelpdeskSettingsRepository, IHelpdeskSettingsCache
    {
        public FakeUnitOfWork UnitOfWork { get; } = new();
        public HelpdeskSettings? Stored { get; private set; }
        public int Locks { get; private set; }
        public int Added { get; private set; }
        public HelpdeskSettingsService Service { get; }

        public Fixture() => Service = new(this, this, UnitOfWork, RequestValidators.For(new UpdateHelpdeskSettingsRequestValidator()),
            this, NullLogger<HelpdeskSettingsService>.Instance);

        public Task InvalidateAsync() => Task.CompletedTask;

        public Task<HelpdeskSettingsResponse> FindAsync(CancellationToken cancellationToken) =>
            Task.FromResult(HelpdeskSettingsResponse.From(Stored ?? HelpdeskSettings.Create()));

        public Task LockAsync(CancellationToken cancellationToken)
        {
            Locks++;
            return Task.CompletedTask;
        }

        public Task<HelpdeskSettings?> GetAsync(CancellationToken cancellationToken) => Task.FromResult(Stored);

        public void Add(HelpdeskSettings settings)
        {
            Added++;
            Stored = settings;
        }
    }
}
