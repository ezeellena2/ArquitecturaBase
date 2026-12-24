using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Documents;
using ArquitecturaBase.Application.Models.Reports;
using ArquitecturaBase.Application.Services.Reports;
using ArquitecturaBase.Application.UnitTests.TestDoubles;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Auth;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Users;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Files;
using ArquitecturaBase.Application.Validation.Reports;
using ArquitecturaBase.Tests.Shared.Reports;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Application.UnitTests.Services.Reports;

/// <summary>The two services of the reports with the test one installed and an account that can see it and export it.</summary>
internal sealed class ReportFixture
{
    private readonly FakePermissionService permissions = new();
    private readonly FakeCurrentUser user = new() { UserId = Guid.NewGuid() };

    public ReportFixture(IReadOnlyList<Sale>? sales = null, bool fromOtherSystem = false, IReportSource? source = null, IReadOnlyList<IReportSource>? others = null)
    {
        Grant(SalesReport.View, SalesReport.Export);
        var access = new ReportAccessGuard([source ?? new SalesReport(sales, fromOtherSystem), .. others ?? []], user, permissions);
        var queries = new ReportQueryPolicy(Accounts, Settings);
        var validator = RequestValidators.For(new SearchReportRequestValidator(), new OpenReportRecordRequestValidator(), new ExportReportRequestValidator());
        Reports = new(access, queries, validator, NullLogger<ReportService>.Instance);
        Exports = new(access, queries, new ReportPdfPolicy(Settings, Files), Workbooks, Renderer, validator, Clock, NullLogger<ReportExportService>.Instance);
    }

    public ReportService Reports { get; }
    public ReportExportService Exports { get; }
    public InMemoryUserAccounts Accounts { get; } = new();
    public FakeSystemSettingsReader Settings { get; } = new();
    public MemoryPrivateFileStore Files { get; } = new();
    public FakeWorkbookWriter Workbooks { get; } = new();
    public FakeReportPdfRenderer Renderer { get; } = new();
    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 12, 23, 15, 0, 0, TimeSpan.Zero));

    public void Grant(params string[] codes) => permissions.Permissions[user.UserId!.Value] = codes;

    public void SignInAs(Guid id)
    {
        user.UserId = id;
        Grant(SalesReport.View, SalesReport.Export);
    }
}

/// <summary>Keeps the report it was asked to draw.</summary>
internal sealed class FakeReportPdfRenderer : IReportPdfRenderer
{
    public ReportPdf? Report { get; private set; }
    public int? Page { get; private set; }

    public byte[] Render(ReportPdf report, CancellationToken cancellationToken)
    {
        Report = report;
        return [1, 2, 3];
    }

    public ReportPdfPage RenderPage(ReportPdf report, int page, CancellationToken cancellationToken)
    {
        (Report, Page) = (report, page);
        return new([4, 5], page, 3);
    }
}
