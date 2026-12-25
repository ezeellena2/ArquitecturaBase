using ArquitecturaBase.Application.Interfaces.Integrations.Caching;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Settings;
using ArquitecturaBase.Application.Services.Settings;
using ArquitecturaBase.Application.Services.Users;
using ArquitecturaBase.Application.UnitTests.TestDoubles;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Auth;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Users;
using ArquitecturaBase.Application.Validation.Settings;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.Settings;
using ArquitecturaBase.Domain.Users;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace ArquitecturaBase.Application.UnitTests.Services.Settings;

public sealed class SystemSettingsServiceTests
{
    [Fact]
    public async Task Installed_capabilities_are_composed_without_mutating_cached_presentation()
    {
        var fixture = new Fixture([new Capability("assistant")]);
        var result = await fixture.Service.GetPresentationAsync(Ct);
        Assert.Equal(["assistant"], result.Value.InstalledFeatures);
        Assert.Empty(SystemPresentationResponse.Defaults.InstalledFeatures);
        Assert.Equal(0, fixture.UnitOfWork.Transactions);
    }

    [Fact]
    public async Task Duplicate_installed_capabilities_fail_independently_of_DI_order()
    {
        var fixture = new Fixture([new Capability("assistant"), new Capability("assistant")]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Service.GetPresentationAsync(Ct));
    }

    private sealed class Capability(string id) : IClientCapabilitySource
    {
        public IReadOnlyCollection<string> InstalledFeatures { get; } = [id];
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Updating_one_section_preserves_other_values_and_increments_revision()
    {
        var fixture = new Fixture { Settings = SystemSettings.Create(RegistrationMode.Open) };
        var result = await fixture.Service.UpdateSectionAsync(new(1, DefaultPageSize: 50), Ct);
        Assert.True(result.IsSuccess);
        Assert.Equal(50, fixture.Settings.DefaultPageSize);
        Assert.Equal("es", fixture.Settings.DefaultCulture);
        Assert.Equal(RegistrationMode.Open, fixture.Settings.RegistrationMode);
        Assert.Equal(2, fixture.Settings.Revision);
        Assert.Equal(["commit", "invalidate"], fixture.Events);
    }

    [Fact]
    public async Task Changing_the_registration_mode_records_who_did_it_from_what_to_what_in_the_same_transaction()
    {
        var fixture = new Fixture { Settings = SystemSettings.Create(RegistrationMode.InviteOnly) };

        var result = await fixture.Service.UpdateSectionAsync(new(1, RegistrationMode: RegistrationMode.Open), Ct);

        Assert.True(result.IsSuccess);
        var change = Assert.Single(fixture.Changes.Changes);
        Assert.Equal(AdministrativeChangeKind.RegistrationModeChanged, change.Kind);
        Assert.Equal(fixture.CurrentUser.UserId, change.ActorUserId);
        Assert.Equal(fixture.Settings.Id, change.TargetId);
        Assert.Equal("InviteOnly", change.Before);
        Assert.Equal("Open", change.After);
        Assert.Equal(fixture.Clock.GetUtcNow().UtcDateTime, change.OccurredAtUtc);
    }

    [Fact]
    public async Task A_rejected_or_unchanged_registration_mode_leaves_no_history()
    {
        var stale = new Fixture { Settings = SystemSettings.Create(RegistrationMode.InviteOnly) };
        Assert.True(stale.Settings.Update(null, null, null, RegistrationMode.Open).IsSuccess);
        var other = new Fixture { Settings = SystemSettings.Create(RegistrationMode.Open) };

        Assert.Equal(
            SettingsErrors.RevisionConflict,
            (await stale.Service.UpdateSectionAsync(new(1, RegistrationMode: RegistrationMode.InviteOnly), Ct)).Error);
        Assert.True((await other.Service.UpdateSectionAsync(
            new(1, DefaultPageSize: 50, RegistrationMode: RegistrationMode.Open), Ct)).IsSuccess);

        Assert.Empty(stale.Changes.Changes);
        Assert.Empty(other.Changes.Changes);
    }

    [Fact]
    public async Task Stale_revision_does_not_write_or_invalidate()
    {
        var fixture = new Fixture { Settings = SystemSettings.Create(RegistrationMode.Open) };
        Assert.True(fixture.Settings.Update(null, null, null, RegistrationMode.InviteOnly).IsSuccess);
        var result = await fixture.Service.UpdateSectionAsync(new(1, DefaultCulture: "en"), Ct);
        Assert.Equal(SettingsErrors.RevisionConflict, result.Error);
        Assert.Equal("es", fixture.Settings.DefaultCulture);
        Assert.Empty(fixture.Events);
        Assert.Equal(1, fixture.UnitOfWork.Rollbacks);
    }

    [Fact]
    public async Task Multiple_settings_share_one_commit_revision_and_cache_invalidation()
    {
        var fixture = new Fixture { Settings = SystemSettings.Create(RegistrationMode.InviteOnly) };
        var result = await fixture.Service.UpdateSectionAsync(new(1, "en", "UTC", 50, RegistrationMode.Open), Ct);
        Assert.True(result.IsSuccess);
        Assert.Equal("en", fixture.Settings.DefaultCulture);
        Assert.Equal("UTC", fixture.Settings.DefaultTimeZoneId);
        Assert.Equal(50, fixture.Settings.DefaultPageSize);
        Assert.Equal(RegistrationMode.Open, fixture.Settings.RegistrationMode);
        Assert.Equal(2, fixture.Settings.Revision);
        Assert.Equal(1, fixture.UnitOfWork.Transactions);
        Assert.Equal(["commit", "invalidate"], fixture.Events);
    }

    [Fact]
    public async Task An_invalid_field_rejects_the_entire_group_before_the_transaction()
    {
        var fixture = new Fixture { Settings = SystemSettings.Create(RegistrationMode.Open) };
        var result = await fixture.Service.UpdateSectionAsync(new(1, DefaultCulture: "en", DefaultPageSize: 25), Ct);
        Assert.IsType<ValidationError>(result.Error);
        Assert.Equal("es", fixture.Settings.DefaultCulture);
        Assert.Equal(20, fixture.Settings.DefaultPageSize);
        Assert.Equal(1, fixture.Settings.Revision);
        Assert.Equal(0, fixture.UnitOfWork.Transactions);
        Assert.Empty(fixture.Events);
    }

    [Fact]
    public async Task An_empty_group_is_rejected_before_the_transaction()
    {
        var fixture = new Fixture { Settings = SystemSettings.Create(RegistrationMode.Open) };
        Assert.IsType<ValidationError>((await fixture.Service.UpdateSectionAsync(new(1), Ct)).Error);
        Assert.Equal(0, fixture.UnitOfWork.Transactions);
    }

    [Theory]
    [InlineData("Invalid/TimeZone")]
    [InlineData("Pacific Standard Time")]
    public async Task Time_zone_requires_an_IANA_identifier(string zone)
    {
        var fixture = new Fixture { Settings = SystemSettings.Create(RegistrationMode.Open) };
        var result = await fixture.Service.UpdateSectionAsync(new(1, DefaultTimeZoneId: zone), Ct);
        Assert.IsType<ValidationError>(result.Error);
        Assert.Equal(0, fixture.UnitOfWork.Transactions);
    }

    [Fact]
    public async Task Get_returns_not_found_when_the_single_row_is_missing()
    {
        var fixture = new Fixture();

        var result = await fixture.Service.GetAsync(Ct);

        Assert.True(result.IsFailure);
        Assert.Equal(SettingsErrors.NotFound, result.Error);
        Assert.Equal(1, fixture.RepositoryGetCalls);
        Assert.Empty(fixture.Events);
        Assert.Equal(
            ["Handling GetSystemSettings", "GetSystemSettings failed with Settings.System.NotFound"],
            fixture.Logger.Collector.GetSnapshot().Select(record => record.Message));
        Assert.Equal(LogLevel.Warning, fixture.Logger.Collector.GetSnapshot()[1].Level);
    }

    [Theory]
    [InlineData(RegistrationMode.InviteOnly)]
    [InlineData(RegistrationMode.Open)]
    public async Task Get_returns_the_stored_registration_mode(RegistrationMode mode)
    {
        var fixture = new Fixture { Settings = SystemSettings.Create(mode) };

        var result = await fixture.Service.GetAsync(Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(mode, result.Value.RegistrationMode);
        Assert.Equal(1, fixture.RepositoryGetCalls);
        Assert.Empty(fixture.Events);
        Assert.Equal(
            ["Handling GetSystemSettings", "Handled GetSystemSettings"],
            fixture.Logger.Collector.GetSnapshot().Select(record => record.Message));
    }

    [Fact]
    public async Task Section_update_returns_not_found_without_saving_when_the_single_row_is_missing()
    {
        var fixture = new Fixture();

        var result = await fixture.Service.UpdateSectionAsync(new UpdateSystemSettingsSectionRequest(1, RegistrationMode: RegistrationMode.Open), Ct);

        Assert.True(result.IsFailure);
        Assert.Equal(SettingsErrors.NotFound, result.Error);
        Assert.Equal(1, fixture.RepositoryGetCalls);
        Assert.Empty(fixture.Events);
        Assert.Equal(1, fixture.UnitOfWork.Rollbacks);
        Assert.Equal(
            ["Handling UpdateSystemSettingsSection", "UpdateSystemSettingsSection failed with " + SettingsErrors.NotFoundCode],
            fixture.Logger.Collector.GetSnapshot().Select(record => record.Message));
    }

    [Theory]
    [InlineData("es", "El modo de registro no es válido.")]
    [InlineData("en", "The registration mode is not valid.")]
    public async Task Section_update_validates_before_reading_or_saving(string culture, string message)
    {
        using var cultureScope = new CultureScope(culture);
        var fixture = new Fixture { Settings = SystemSettings.Create(RegistrationMode.InviteOnly) };

        var result = await fixture.Service.UpdateSectionAsync(new UpdateSystemSettingsSectionRequest(1, RegistrationMode: (RegistrationMode)7), Ct);

        var error = Assert.IsType<ValidationError>(result.Error);
        Assert.Equal(ValidationError.ErrorCode, error.Code);
        Assert.Equal([message], error.Errors["registrationMode"]);
        Assert.Equal(0, fixture.RepositoryGetCalls);
        Assert.Equal(RegistrationMode.InviteOnly, fixture.Settings.RegistrationMode);
        Assert.Empty(fixture.Events);
        Assert.Equal(0, fixture.UnitOfWork.Transactions);
        Assert.Equal(
            ["Handling UpdateSystemSettingsSection", "UpdateSystemSettingsSection failed with Validation.Failed"],
            fixture.Logger.Collector.GetSnapshot().Select(record => record.Message));
        Assert.Equal(LogLevel.Warning, fixture.Logger.Collector.GetSnapshot()[1].Level);
    }

    [Fact]
    public async Task Section_update_saves_the_changed_mode_once_before_invalidating_the_cache()
    {
        var fixture = new Fixture { Settings = SystemSettings.Create(RegistrationMode.InviteOnly) };

        var result = await fixture.Service.UpdateSectionAsync(new UpdateSystemSettingsSectionRequest(1, RegistrationMode: RegistrationMode.Open), Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(RegistrationMode.Open, fixture.Settings.RegistrationMode);
        Assert.Equal(1, fixture.RepositoryGetCalls);
        Assert.Equal(["commit", "invalidate"], fixture.Events);
        Assert.Equal(CommitPolicy.OnSuccess, fixture.UnitOfWork.LastPolicy);
        Assert.Equal(
            ["Handling UpdateSystemSettingsSection", "Handled UpdateSystemSettingsSection"],
            fixture.Logger.Collector.GetSnapshot().Select(record => record.Message));
    }

    /// <summary>Un commit fallido no invalida el caché ni deja un Handled: solo queda el Handling.</summary>
    [Fact]
    public async Task Section_update_does_not_invalidate_the_cache_or_log_success_when_the_commit_fails()
    {
        var fixture = new Fixture
        {
            Settings = SystemSettings.Create(RegistrationMode.InviteOnly),
            SaveException = new InvalidOperationException("Commit failed."),
        };

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.Service.UpdateSectionAsync(new UpdateSystemSettingsSectionRequest(1, RegistrationMode: RegistrationMode.Open), Ct));

        Assert.Equal("Commit failed.", error.Message);
        Assert.Equal(["commit"], fixture.Events);
        Assert.Equal(1, fixture.UnitOfWork.Rollbacks);
        Assert.Equal(
            ["Handling UpdateSystemSettingsSection"],
            fixture.Logger.Collector.GetSnapshot().Select(record => record.Message));
    }

    // RC6-B and RC1-A: the panel reads the name, the sender, the logo and the sign-in periods with the rest of the row; ME2:
    // the logo as the version of its file, never its key; ME3-B: the accent derived from the menu until one is saved.
    [Fact]
    public async Task Get_returns_the_branding_and_the_sign_in_retention_periods()
    {
        var fixture = new Fixture { Settings = SystemSettings.Create(RegistrationMode.InviteOnly) };
        fixture.Settings.Update(null, null, null, null, branding: new SystemBranding("Demo", "Demo Avisos"),
            retention: new IdentityRetentionPeriods(6, 2, 10));
        fixture.Settings.SetBrandImage(BrandImageKind.Logo, "branding/logo/0193a4c27d1e7c3a9f001a2b3c4d5e6f.png");

        var result = await fixture.Service.GetAsync(Ct);

        Assert.Equal(new SystemBrandingResponse("Demo", "Demo Avisos", "0193a4c27d1e7c3a9f001a2b3c4d5e6f", null), result.Value.Branding);
        Assert.Equal(new IdentityRetentionResponse(6, 2, 10), result.Value.Retention);
        Assert.Equal(("#D3D7D5", "public-sans"), (result.Value.Appearance.MenuAccentColor, result.Value.Appearance.Font));
    }

    [Fact]
    public async Task The_accent_and_the_font_are_saved_with_the_colors()
    {
        var fixture = new Fixture { Settings = SystemSettings.Create(RegistrationMode.InviteOnly) };

        var result = await fixture.Service.UpdateSectionAsync(new(1,
            Appearance: new("#2b4150", "#223340", "#f6f2e9", "#fbf7ee", "#ffc10e", "hanken-grotesk")), Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(("#223340", "#FFC10E", "hanken-grotesk"), (fixture.Settings.MenuColor, fixture.Settings.MenuAccentColor, fixture.Settings.Font));
        Assert.Equal(["commit", "invalidate"], fixture.Events);
    }

    [Fact]
    public async Task Own_piece_colors_are_saved_with_the_palette()
    {
        var fixture = new Fixture { Settings = SystemSettings.Create(RegistrationMode.InviteOnly) };

        var result = await fixture.Service.UpdateSectionAsync(new(1, Appearance: new("#2b4150", "#223340", "#f6f2e9", "#fbf7ee",
            "#ffc10e", "hanken-grotesk", new Dictionary<string, string>(StringComparer.Ordinal) { ["panelSurface"] = "#fbf9f4" })), Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal("#FBF9F4", Assert.Single(fixture.Settings.AppearanceOverrides).Value);
    }

    [Fact]
    public async Task Get_returns_the_own_piece_colors()
    {
        var fixture = new Fixture { Settings = SystemSettings.Create(RegistrationMode.InviteOnly) };
        fixture.Settings.Update(null, null, null, null, new AppearancePalette("#2B4150", "#223340", "#F6F2E9", "#FBF7EE", "#FFC10E",
            new Dictionary<string, string>(StringComparer.Ordinal) { ["panelSelected"] = "#ECE8E0" }));

        var result = await fixture.Service.GetAsync(Ct);

        Assert.Equal(new Dictionary<string, string>(StringComparer.Ordinal) { ["panelSelected"] = "#ECE8E0" }, result.Value.Appearance.Overrides);
    }

    [Theory]
    [InlineData("es", "Elegí una pieza de la lista.", "Elegí un color en formato #RRGGBB.", "Elegí un color con más contraste: así no se lee.")]
    [InlineData("en", "Choose a piece from the list.", "Choose a color in #RRGGBB format.", "Choose a color with more contrast: this one does not read.")]
    public async Task Each_wrong_piece_reports_its_own_problem(string culture, string unknown, string format, string contrast)
    {
        using var cultureScope = new CultureScope(culture);
        var fixture = new Fixture { Settings = SystemSettings.Create(RegistrationMode.InviteOnly) };

        var result = await fixture.Service.UpdateSectionAsync(new(1, Appearance: new("#2B4150", "#223340", "#F6F2E9", "#FBF7EE",
            "#FFC10E", "inter", new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["unknownPiece"] = "#FFFFFF", ["panelSurface"] = "FBF9F4", ["primaryText"] = "#2B4150",
            })), Ct);

        var error = Assert.IsType<ValidationError>(result.Error);
        Assert.Equal([unknown], error.Errors["appearance.overrides.unknownPiece"]);
        Assert.Equal([format], error.Errors["appearance.overrides.panelSurface"]);
        Assert.Equal([contrast], error.Errors["appearance.overrides.primaryText"]);
        Assert.Equal(0, fixture.UnitOfWork.Transactions);
    }

    [Theory]
    [InlineData("es", "Elegí un acento que se lea sobre el color del menú.", "Elegí una letra de la lista.")]
    [InlineData("en", "Choose an accent that reads on the menu color.", "Choose a font from the list.")]
    public async Task An_unreadable_accent_and_an_unknown_font_report_their_own_problem(string culture, string accent, string font)
    {
        using var cultureScope = new CultureScope(culture);
        var fixture = new Fixture { Settings = SystemSettings.Create(RegistrationMode.InviteOnly) };

        var result = await fixture.Service.UpdateSectionAsync(new(1,
            Appearance: new("#2B4150", "#223340", "#F6F2E9", "#FBF7EE", "#3A4C59", "comic-sans")), Ct);

        var error = Assert.IsType<ValidationError>(result.Error);
        Assert.Equal([accent], error.Errors["appearance.menuAccentColor"]);
        Assert.Equal([font], error.Errors["appearance.font"]);
        Assert.Equal(0, fixture.UnitOfWork.Transactions);
    }

    [Fact]
    public async Task Branding_and_retention_are_saved_with_one_revision_before_invalidating_the_cache()
    {
        var fixture = new Fixture { Settings = SystemSettings.Create(RegistrationMode.InviteOnly) };

        var result = await fixture.Service.UpdateSectionAsync(new(1, Branding: new(" Demo ", "Demo"),
            Retention: new(24, 7, 14)), Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(("Demo", "Demo"), (fixture.Settings.AppName, fixture.Settings.EmailSenderName));
        Assert.Equal((24, 7, 14), (fixture.Settings.LoginAuditRetentionMonths, fixture.Settings.LoginCodeRetentionDays, fixture.Settings.InvitationRetentionDays));
        Assert.Equal(2, fixture.Settings.Revision);
        Assert.Equal(["commit", "invalidate"], fixture.Events);
        Assert.Empty(fixture.Changes.Changes);
    }

    [Theory]
    [InlineData("es", "Este campo es obligatorio.", "Escribilo en una sola línea, sin caracteres de control.")]
    [InlineData("en", "This field is required.", "Write it on a single line, without control characters.")]
    public async Task Each_branding_field_reports_its_own_problem_before_the_transaction(string culture, string required, string singleLine)
    {
        using var cultureScope = new CultureScope(culture);
        var fixture = new Fixture { Settings = SystemSettings.Create(RegistrationMode.InviteOnly) };

        var result = await fixture.Service.UpdateSectionAsync(new(1, Branding: new("  ", "Dos\nlíneas")), Ct);

        var error = Assert.IsType<ValidationError>(result.Error);
        Assert.Equal([required], error.Errors["branding.appName"]);
        Assert.Equal([singleLine], error.Errors["branding.emailSenderName"]);
        Assert.Equal(0, fixture.UnitOfWork.Transactions);
    }

    [Theory]
    [InlineData("es", "Elegí un número entre 1 y 120.", "Elegí un número entre 1 y 3.650.", "Elegí un número entre 7 y 3.650.")]
    [InlineData("en", "Choose a number between 1 and 120.", "Choose a number between 1 and 3,650.", "Choose a number between 7 and 3,650.")]
    public async Task A_period_out_of_range_names_its_range_in_the_request_language(string culture, string months, string codes, string invitations)
    {
        using var cultureScope = new CultureScope(culture);
        var fixture = new Fixture { Settings = SystemSettings.Create(RegistrationMode.InviteOnly) };

        var result = await fixture.Service.UpdateSectionAsync(new(1, Retention: new(121, 0, 6)), Ct);

        var error = Assert.IsType<ValidationError>(result.Error);
        Assert.Equal([months], error.Errors["retention.loginAuditMonths"]);
        Assert.Equal([codes], error.Errors["retention.loginCodeDays"]);
        Assert.Equal([invitations], error.Errors["retention.invitationDays"]);
        Assert.Equal(0, fixture.UnitOfWork.Transactions);
    }

    private sealed class Fixture
    {
        private readonly FakeRepository _repository;
        private readonly FakeCache _cache;

        public Fixture(IReadOnlyList<IClientCapabilitySource>? capabilities = null)
        {
            _repository = new FakeRepository(this);
            _cache = new FakeCache(this);
            UnitOfWork = new FakeUnitOfWork(Events);
            Changes.InTransaction = () => UnitOfWork.InTransaction;
            Service = new SystemSettingsService(
                _repository,
                _cache,
                UnitOfWork,
                RequestValidators.For(new UpdateSystemSettingsSectionRequestValidator()),
                Logger, new FakeReader(), new AdministrativeChangeRecorder(Changes, CurrentUser, Clock), capabilities);
        }

        public InMemoryAdministrativeChangeRepository Changes { get; } = new();

        public FakeCurrentUser CurrentUser { get; } = new() { UserId = Guid.CreateVersion7() };

        public Microsoft.Extensions.Time.Testing.FakeTimeProvider Clock { get; } =
            new(new DateTimeOffset(2026, 11, 16, 12, 0, 0, TimeSpan.Zero));

        public FakeUnitOfWork UnitOfWork { get; }

        public SystemSettingsService Service { get; }

        public SystemSettings? Settings { get; set; }

        /// <summary>Hace fallar el commit, después de registrarlo en <see cref="Events"/>.</summary>
        public Exception? SaveException
        {
            get => UnitOfWork.CommitFailure;
            set => UnitOfWork.CommitFailure = value;
        }

        public FakeLogger<SystemSettingsService> Logger { get; } = new();

        public List<string> Events { get; } = [];

        public int RepositoryGetCalls => _repository.GetCalls;

        private sealed class FakeRepository(Fixture fixture) : ISystemSettingsRepository
        {
            public Task LockAsync(CancellationToken cancellationToken) => Task.CompletedTask;
            public int GetCalls { get; private set; }

            public Task<SystemSettings?> GetAsync(CancellationToken cancellationToken)
            {
                GetCalls++;
                return Task.FromResult(fixture.Settings);
            }

            public void Add(SystemSettings settings) => throw new NotSupportedException();
        }

        private sealed class FakeReader : ISystemSettingsReader
        {
            public Task<RegistrationMode> FindRegistrationModeAsync(CancellationToken cancellationToken) => Task.FromResult(RegistrationMode.InviteOnly);
            public Task<SystemPresentationResponse> FindPresentationAsync(CancellationToken cancellationToken) => Task.FromResult(SystemPresentationResponse.Defaults);
            public Task<SystemBrandingResponse> FindBrandingAsync(CancellationToken cancellationToken) => Task.FromResult(SystemBrandingResponse.Defaults);
            public Task<BrandImageMetadataRow?> FindBrandImageAsync(BrandImageKind kind, CancellationToken cancellationToken) =>
                Task.FromResult<BrandImageMetadataRow?>(null);
            public Task<IdentityRetentionResponse> FindIdentityRetentionAsync(CancellationToken cancellationToken) =>
                Task.FromResult(IdentityRetentionResponse.Defaults);
        }

        private sealed class FakeCache(Fixture fixture) : ISystemSettingsCache
        {
            public Task InvalidateAsync(CancellationToken cancellationToken)
            {
                fixture.Events.Add("invalidate");
                return Task.CompletedTask;
            }
        }
    }
}
