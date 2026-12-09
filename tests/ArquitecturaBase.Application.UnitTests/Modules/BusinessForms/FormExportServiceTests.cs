using System.Globalization;
using System.Text.Json;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.BusinessForms.Resources;
using ArquitecturaBase.Application.Modules.BusinessForms.Services;
using ArquitecturaBase.Application.Modules.BusinessForms.Validation;
using ArquitecturaBase.Application.UnitTests.TestDoubles;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Auth;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Users;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.BusinessForms;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
namespace ArquitecturaBase.Application.UnitTests.Modules.BusinessForms;
public sealed class FormExportServiceTests
{
    [Theory]
    [InlineData(1250)]
    [InlineData(10000)]
    public async Task Export_reads_one_ordered_snapshot_and_hydrates_batches_of_one_thousand(int count)
    {
        var ports = Create(true);
        ports.Reader.ArrangeExport(count);
        var result = await ports.Service.ExportAsync(ports.Reader.Definition!.Id, new(new(), null), CancellationToken.None);
        Assert.True(result.IsSuccess);
        Assert.Equal(count, ports.Writer.Request!.Sheets[0].Rows.Count);
        Assert.Equal(1, ports.Reader.DefinitionReads);
        Assert.Equal(1, ports.Reader.ExportSnapshotReads);
        Assert.Equal(Enumerable.Range(0, (count + 999) / 1000).Select(index => Math.Min(1000, count - index * 1000)), ports.Reader.ExportBatchSizes);
        Assert.Equal("T-000001", ports.Writer.Request.Sheets[0].Rows[0][0].Value);
        Assert.Equal("T-" + count.ToString("D6", System.Globalization.CultureInfo.InvariantCulture), ports.Writer.Request.Sheets[0].Rows[^1][0].Value);
    }
    [Fact]
    public async Task Export_projects_rows_using_the_definition_schema_for_their_version()
    {
        var ports = Create(true);
        ports.Reader.ArrangeExport(2);
        ports.Reader.ExportRows = ports.Reader.ExportRows.Select(row => row with { Record = row.Record with { SchemaJson = "not-read" } }).ToArray();
        var result = await ports.Service.ExportAsync(ports.Reader.Definition!.Id, new(new(), null), CancellationToken.None);
        Assert.True(result.IsSuccess);
        Assert.Equal(2, ports.Writer.Request!.Sheets[0].Rows.Count);
    }
    [Fact]
    public async Task Export_excludes_a_new_version_captured_while_loading_the_definition()
    {
        var ports = Create(true);
        ports.Reader.ArrangeExport(1);
        ports.Reader.BeforeDefinitionReturn = () =>
        {
            var row = ports.Reader.ExportRows[0];
            ports.Reader.ExportRows = [row, row with { Record = row.Record with {
                RecordId = Guid.NewGuid(), SourceReceiptId = Guid.NewGuid(), Number = 2, VersionId = Guid.NewGuid(), VersionNumber = 2 } }];
        };
        var result = await ports.Service.ExportAsync(ports.Reader.Definition!.Id, new(new(), null), CancellationToken.None);
        Assert.True(result.IsSuccess);
        Assert.Single(ports.Writer.Request!.Sheets[0].Rows);
        Assert.Equal("T-000001", ports.Writer.Request.Sheets[0].Rows[0][0].Value);
    }
    [Fact]
    public async Task Export_requires_its_own_permission_before_reading_responses()
    {
        var ports = Create(false);
        Assert.True((await ports.Service.ExportAsync(Guid.NewGuid(), new(new(), null), CancellationToken.None)).IsFailure);
        Assert.Equal(0, ports.Reader.Reads);
        Assert.Null(ports.Writer.Request);
    }
    [Fact]
    public async Task More_than_ten_thousand_responses_do_not_reach_the_workbook_writer()
    {
        var ports = Create(true);
        var result = await ports.Service.ExportAsync(Guid.NewGuid(), new(new(), null), CancellationToken.None);
        Assert.True(result.IsFailure);
        Assert.Equal("Forms.Record.ExportTooLarge", result.Error.Code);
        Assert.Null(ports.Writer.Request);
    }
    [Fact]
    public async Task Revocation_before_the_download_disposes_the_export_stream()
    {
        var ports = Create(true);
        ports.Reader.ArrangeExport(0);
        ports.Writer.BeforeReturn = () => ports.Permissions.Permissions.Clear();
        var result = await ports.Service.ExportAsync(Guid.NewGuid(), new(new(), []), CancellationToken.None);
        Assert.True(result.IsFailure);
        Assert.Equal(FormDefinitionErrors.Forbidden, result.Error);
        Assert.False(ports.Writer.ReturnedStream!.CanRead);
    }
    [Theory]
    [InlineData("definition")]
    [InlineData("writer")]
    public async Task A_processing_deadline_discards_the_export_and_a_new_request_gets_a_fresh_budget(string phase)
    {
        var ports=Create(true);ports.Reader.ArrangeExport(1);
        if(phase=="definition")ports.Reader.BeforeDefinitionReturn=()=>ports.Clock.Advance(TimeSpan.FromSeconds(31));
        else ports.Writer.BeforeReturn=()=>ports.Clock.Advance(TimeSpan.FromSeconds(31));
        var expired=await ports.Service.ExportAsync(ports.Reader.Definition!.Id,new(new(),null),CancellationToken.None);
        Assert.True(expired.IsFailure);Assert.Equal(FormRecordErrors.ExportBudgetExceeded,expired.Error);
        if(phase=="definition")Assert.Null(ports.Writer.Request);
        ports.Reader.BeforeDefinitionReturn=null;ports.Writer.BeforeReturn=null;
        var fresh=await ports.Service.ExportAsync(ports.Reader.Definition.Id,new(new(),null),CancellationToken.None);
        Assert.True(fresh.IsSuccess);Assert.Single(ports.Writer.Request!.Sheets[0].Rows);
    }
    [Fact]
    public async Task Caller_cancellation_is_not_misreported_as_an_export_processing_deadline()
    {
        var ports=Create(true);ports.Reader.ArrangeExport(1);using var caller=new CancellationTokenSource();
        ports.Writer.BeforeReturn=caller.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>ports.Service.ExportAsync(ports.Reader.Definition!.Id,new(new(),null),caller.Token));
    }
    [Fact]
    public async Task Caller_cancellation_keeps_its_meaning_when_the_processing_deadline_also_expires()
    {
        var ports = Create(true);
        ports.Reader.ArrangeExport(1);
        using var caller = new CancellationTokenSource();
        ports.Writer.BeforeReturn = () =>
        {
            caller.Cancel();
            ports.Clock.Advance(TimeSpan.FromSeconds(31));
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ports.Service.ExportAsync(ports.Reader.Definition!.Id, new(new(), null), caller.Token));
    }
    [Theory]
    [InlineData("Integer", "123456789012345678", "es", 0)]
    [InlineData("Integer", "123456789012345678", "es", 1)]
    [InlineData("Decimal", "1500.123456789012345678901234", "es", 0)]
    [InlineData("Decimal", "1500.123456789012345678901234", "es", 1)]
    [InlineData("Date", "2026-10-08", "es", 0)]
    [InlineData("Date", "2026-10-08", "es", 1)]
    [InlineData("Integer", "0", "en", 0)]
    [InlineData("Integer", "0", "en", 1)]
    [InlineData("Decimal", "0", "en", 0)]
    [InlineData("Decimal", "0", "en", 1)]
    [InlineData("Date", "2026-10-08", "en", 0)]
    [InlineData("Date", "2026-10-08", "en", 1)]
    public async Task Typed_catalog_exports_add_a_typed_value_column_even_without_rows(string valueType, string value, string culture, int count)
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            var ports = Create(true);
            ports.Reader.ArrangeExport(count);
            var catalogId = Guid.NewGuid();
            var fieldId = Guid.NewGuid();
            var itemId = Guid.NewGuid();
            var field = new CanonicalFormField(fieldId, "zone", "choice",
                new Dictionary<string, string> { ["es"] = "Zona", ["en"] = "Zone" }, null, false, null, null, new(catalogId));
            var initial = ports.Reader.Definition!;
            var version = initial.Versions.Single() with
            {
                SchemaJson = JsonSerializer.Serialize(new FormVersionSchema(1, [field]), JsonSerializerOptions.Web)
            };
            ports.Reader.Definition = new(initial.Id, initial.Prefix, version.Id, [version],
                CatalogValueTypes: new Dictionary<Guid, string> { [catalogId] = valueType });
            ports.Reader.ExportRows = ports.Reader.ExportRows.Select(row => row with
            {
                Version = version,
                Record = row.Record with
                {
                    SchemaJson = version.SchemaJson,
                    ValuesJson = JsonSerializer.Serialize(new[] { new { fieldId, value = itemId } }),
                    References = [new(row.Record.RecordId, fieldId, catalogId, 1, itemId, "GBA", null, "Zonas",
                        Value: value, ValueType: valueType)]
                }
            }).ToArray();

            var result = await ports.Service.ExportAsync(initial.Id, new(new(), null), CancellationToken.None);

            Assert.True(result.IsSuccess);
            var request = ports.Writer.Request!.Sheets[0];
            Assert.Equal(culture == "es" ? new[] { "Zona", "Zona · valor" } : ["Zone", "Zone · value"], request.Headers.Skip(5));
            Assert.Equal(count, request.Rows.Count);
            Assert.Equal(1, ports.Reader.DefinitionReads);
            if (count == 0) Assert.Empty(ports.Reader.ExportBatchSizes);
            else
            {
                var row = Assert.Single(request.Rows);
                Assert.Equal("GBA", row[5].Value);
                var typed = row[6];
                switch (valueType)
                {
                    case "Integer": Assert.Equal("integer", typed.Kind); Assert.Equal(long.Parse(value, CultureInfo.InvariantCulture), Assert.IsType<long>(typed.Value)); break;
                    case "Decimal": Assert.Equal("decimal", typed.Kind); Assert.Equal(decimal.Parse(value, CultureInfo.InvariantCulture), Assert.IsType<decimal>(typed.Value)); break;
                    case "Date": Assert.Equal("date", typed.Kind); Assert.Equal(new DateTime(2026, 10, 8), Assert.IsType<DateTime>(typed.Value)); break;
                }
            }
        }
        finally { CultureInfo.CurrentUICulture = previous; }
    }

    [Fact]
    public async Task Typed_catalog_value_columns_keep_missing_empty_and_zero_distinct()
    {
        var ports = Create(true);
        ports.Reader.ArrangeExport(3);
        var initial = ports.Reader.Definition!;
        var previous = initial.Versions.Single();
        var catalogId = Guid.NewGuid();
        var fieldId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var field = new CanonicalFormField(fieldId, "zone", "choice", new Dictionary<string, string> { ["es"] = "Zona", ["en"] = "Zone" },
            null, false, null, null, new(catalogId));
        var current = previous with { Id = Guid.NewGuid(), Number = 2,
            SchemaJson = JsonSerializer.Serialize(new FormVersionSchema(1, [field]), JsonSerializerOptions.Web) };
        ports.Reader.Definition = new(initial.Id, initial.Prefix, current.Id, [previous, current],
            CatalogValueTypes: new Dictionary<Guid, string> { [catalogId] = "Decimal" });
        ports.Reader.ExportRows = ports.Reader.ExportRows.Select((row, index) => index == 0 ? row : row with
        {
            Version = current,
            Record = row.Record with
            {
                VersionId = current.Id, VersionNumber = current.Number, SchemaJson = current.SchemaJson,
                ValuesJson = index == 1 ? "[]" : JsonSerializer.Serialize(new[] { new { fieldId, value = itemId } }),
                References = index == 1 ? [] : [new(row.Record.RecordId, fieldId, catalogId, 1, itemId, "Cero", null, "Zonas", Value: "0", ValueType: "Decimal")]
            }
        }).ToArray();

        var result = await ports.Service.ExportAsync(initial.Id, new(new(), null), CancellationToken.None);

        Assert.True(result.IsSuccess);
        var rows = ports.Writer.Request!.Sheets[0].Rows;
        Assert.Equal(7, ports.Writer.Request.Sheets[0].Headers.Count);
        Assert.Equal("—", rows[0][5].Value);
        Assert.Equal("—", rows[0][6].Value);
        Assert.Null(rows[1][5].Value);
        Assert.Null(rows[1][6].Value);
        Assert.Equal("Cero", rows[2][5].Value);
        Assert.Equal(0m, rows[2][6].Value);
    }

    [Theory]
    [InlineData("es", "N°", "Recibida", "dd/mm/yyyy\", \"h:mm", "dd/mm/yyyy")]
    [InlineData("en", "No.", "Received", "mm/dd/yyyy\", \"h:mm AM/PM", "mm/dd/yyyy")]
    public async Task Received_takes_the_time_zone_of_the_account_and_the_words_and_dates_of_the_sheet(
        string culture, string number, string received, string dateTimeFormat, string dateFormat)
    {
        var accounts = new InMemoryUserAccounts();
        var account = accounts.AddUser("ana@example.com");
        var ports = Create(true, accounts, account.Id, new PhoneOrigins());
        ports.Reader.ArrangeExport(1);
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            var result = await ports.Service.ExportAsync(ports.Reader.Definition!.Id, new(new(), null), CancellationToken.None);

            Assert.True(result.IsSuccess);
            var sheet = Assert.Single(ports.Writer.Request!.Sheets);
            Assert.Equal([number, received], sheet.Headers.Take(2));
            var row = Assert.Single(sheet.Rows);
            // 12:00 UTC is 09:00 in Buenos Aires, the zone of the account that exports, as the sheet shows it.
            Assert.Equal(new DateTime(2026, 10, 16, 9, 0, 0), Assert.IsType<DateTime>(row[1].Value));
            Assert.Equal("WhatsApp", row[3].Value);
            Assert.Equal(dateTimeFormat, sheet.DateTimeFormat);
            Assert.Equal(dateFormat, sheet.DateFormat);
        }
        finally { CultureInfo.CurrentUICulture = previous; }
    }

    // XL2: «Estado» goes after «Canal» with the states of the app, as the sheet names them.
    [Theory]
    [InlineData("es", "Canal", "Estado", "Por aprobar")]
    [InlineData("en", "Channel", "State", "To approve")]
    public async Task Each_response_says_its_state_with_the_words_of_the_sheet_after_its_channel(string culture, string channel, string state, string pending)
    {
        var ports = Create(true);
        ports.Reader.ArrangeExport(1);
        ports.Reader.ExportRows = [ports.Reader.ExportRows[0] with { State = nameof(FormRecordState.PendingApproval) }];
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            var result = await ports.Service.ExportAsync(ports.Reader.Definition!.Id, new(new(), null), CancellationToken.None);

            Assert.True(result.IsSuccess);
            var sheet = Assert.Single(ports.Writer.Request!.Sheets);
            Assert.Equal([channel, state], sheet.Headers.Skip(3).Take(2));
            Assert.Equal(pending, Assert.Single(sheet.Rows)[4].Value);
        }
        finally { CultureInfo.CurrentUICulture = previous; }
    }

    // A state without its words would stop the whole export: every state has them in both languages.
    [Theory]
    [InlineData("es")]
    [InlineData("en")]
    public void Every_state_of_a_response_has_its_words_for_the_sheet(string culture) =>
        Assert.All(Enum.GetNames<FormRecordState>(), state => Assert.False(string.IsNullOrWhiteSpace(FormResponseTexts.Get("State." + state, culture))));

    /// <summary>Every response arrived through the phone channel.</summary>
    private sealed class PhoneOrigins : IStructuredRecordOriginSource
    {
        public Task<IReadOnlyList<StructuredRecordOrigin>> ListAsync(Guid actorUserId, IReadOnlyCollection<Guid> sourceReceiptIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<StructuredRecordOrigin>>(sourceReceiptIds
                .Select(id => new StructuredRecordOrigin(id, "phone", null, null, DateTime.UnixEpoch, null, null, "Employee")).ToArray());
    }

    private static (FormExportService Service, FakeFormWorkbookWriter Writer, FakePermissionService Permissions, FakeFormResponseReader Reader, FakeTimeProvider Clock) Create(
        bool canExport, InMemoryUserAccounts? accounts = null, Guid? userId = null, IStructuredRecordOriginSource? origin = null)
    {
        var user = new FakeCurrentUser { UserId = userId ?? Guid.NewGuid() };
        var permissions = new FakePermissionService(); permissions.Permissions[user.UserId.Value] = canExport
            ? [BusinessFormsPermissions.RecordsRead, BusinessFormsPermissions.RecordsExport] : [BusinessFormsPermissions.RecordsRead];
        var writer = new FakeFormWorkbookWriter();
        var reader = new FakeFormResponseReader();
        reader.ArrangeExport(10001);
        var clock = new FakeTimeProvider();
        var service = new FormExportService(reader, writer, new(user, permissions, reader),
            RequestValidators.For(new FormExportRequestValidator(), new ListFormRecordsRequestValidator()), clock, NullLogger<FormExportService>.Instance,
            new(new(origin is null ? [] : [origin]), accounts ?? new InMemoryUserAccounts()), new FormRecordResultReaderDouble());
        return (service, writer, permissions, reader, clock);
    }
}
