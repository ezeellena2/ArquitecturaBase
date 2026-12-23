using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Models.Reports;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Tests.Shared.Reports;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using UglyToad.PdfPig;

namespace ArquitecturaBase.Api.IntegrationTests.Reports;

/// <summary>
/// The report of the tests through its routes: a module that only writes its sheet has a screen, an Excel and a PDF with the same
/// numbers. Its bodies are the examples of the front (REPORTS_HTTP_OUTPUT).
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class ReportsEndpointsTests(ApiFactory factory)
{
    private const string Route = "/api/reports/" + SalesReport.ReportKey;
    private const string Capture = "REPORTS_HTTP_OUTPUT";
    private static readonly string Person = Guid.CreateVersion7().ToString();
    private static readonly object NoFilters = new { };
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_route_asks_for_a_session_and_for_the_permission_of_its_report()
    {
        await using var api = Host(new SalesReport(), SalesReport.View);
        using var client = api.CreateClient();
        (HttpMethod Method, string Path, object? Body, bool Export)[] routes = [(HttpMethod.Get, "", null, false), (HttpMethod.Post, "/search", NoFilters, false),
            (HttpMethod.Post, "/preview", new { File = "Pdf" }, true), (HttpMethod.Post, "/export", new { File = "Excel" }, true)];

        foreach (var (method, path, body, export) in routes)
        {
            using var anonymous = await Send(client, method, Route + path, body, userId: null);
            using var allowed = await Send(client, method, Route + path, body);
            using var unknown = await Send(client, method, "/api/reports/another" + path, body);

            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            // It can see it and not export it: the two routes of its files stay closed.
            Assert.Equal(export ? HttpStatusCode.Forbidden : HttpStatusCode.OK, allowed.StatusCode);
            if (export) Assert.Equal("Reports.Report.Forbidden", (await allowed.ReadJsonAsync()).GetProperty("code").GetString());
            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        }
    }

    [Fact]
    public async Task An_installation_without_reports_answers_that_they_do_not_exist()
    {
        using var client = factory.CreateClient();
        var admin = await RequestSessions.SignInSeedAdminAsync(factory);

        using var response = await Send(client, HttpMethod.Get, Route, null, admin.ToString());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("Reports.Report.NotFound", (await response.ReadJsonAsync()).GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("es")]
    [InlineData("en")]
    public async Task The_screen_the_pdf_and_the_excel_have_the_same_totals(string culture)
    {
        await using var api = Host(new SalesReport(), SalesReport.View, SalesReport.Export);
        using var client = api.CreateClient();
        var filters = new { seller = new[] { "Carla Paz", "Bruno Díaz", "Diego Luna" }, branch = new[] { "norte", "sur", "centro" } };

        using var sheet = await Send(client, HttpMethod.Get, Route, null, language: culture);
        using var search = await Send(client, HttpMethod.Post, Route + "/search", new { Filters = filters, Page = 1, PageSize = 20 }, language: culture);
        using var pdf = await Send(client, HttpMethod.Post, Route + "/export", new { File = "Pdf", Filters = filters }, language: culture);
        using var excel = await Send(client, HttpMethod.Post, Route + "/export", new { File = "Excel", Filters = filters }, language: culture);

        await ResponseContractCapture.WriteAsync(sheet, "report-" + culture, Ct, environment: Capture);
        await ResponseContractCapture.WriteAsync(search, "report-search-" + culture, Ct, environment: Capture);
        var screen = await search.ReadJsonAsync();
        var records = screen.GetProperty("page").GetProperty("totalCount").GetInt32();
        var totals = screen.GetProperty("totals").EnumerateArray().Select(total => total.GetProperty("value").GetString()!).ToArray();
        Assert.Equal(4, totals.Length);

        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
        Assert.Equal(culture == "en" ? "Sales " : "Ventas ", pdf.Content.Headers.ContentDisposition?.FileNameStar?[..(culture == "en" ? 6 : 7)]);
        Assert.True(pdf.Headers.CacheControl?.NoStore);
        using var document = PdfDocument.Open(await pdf.Content.ReadAsByteArrayAsync(Ct));
        var words = string.Join(' ', document.GetPages().SelectMany(page => page.GetWords()).Select(word => word.Text));
        Assert.All(totals, total => Assert.Contains(total, words, StringComparison.Ordinal));
        Assert.Equal(records, document.GetPages().SelectMany(page => page.GetWords()).Count(word => word.Text.StartsWith("V-1", StringComparison.Ordinal)));

        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", excel.Content.Headers.ContentType?.MediaType);
        using var workbook = new XLWorkbook(await excel.Content.ReadAsStreamAsync(Ct));
        var worksheet = Assert.Single(workbook.Worksheets);
        Assert.Equal((records + 1, 9), (worksheet.LastRowUsed()!.RowNumber(), worksheet.LastColumnUsed()!.ColumnNumber()));
        var sum = worksheet.Range(2, 6, records + 1, 6).Cells().Sum(cell => cell.GetValue<decimal>());
        Assert.Equal(totals[0], "$ " + sum.ToString("#,0", CultureInfo.GetCultureInfo(culture == "en" ? "en-US" : "es-AR")));
        Assert.Equal(XLAlignmentHorizontalValues.Left, worksheet.Cell(2, 2).Style.Alignment.Horizontal);
    }

    [Theory]
    [InlineData("es")]
    [InlineData("en")]
    public async Task The_preview_shows_the_sheet_of_the_pdf_or_the_first_rows_of_the_excel(string culture)
    {
        await using var api = Host(new SalesReport(), SalesReport.View, SalesReport.Export);
        using var client = api.CreateClient();

        using var pdf = await Send(client, HttpMethod.Post, Route + "/preview", new { File = "Pdf", Filters = new { branch = new[] { "norte", "sur" } }, Sheet = 2 }, language: culture);
        using var excel = await Send(client, HttpMethod.Post, Route + "/preview", new { File = "Excel", Detail = true }, language: culture);

        if (culture == "es")
        {
            // The image is the weight of the example: one of a few sales is enough for the front.
            using var example = await Send(client, HttpMethod.Post, Route + "/preview", new { File = "Pdf", Filters = new { customer = new[] { "Óptica Demo" } } }, language: culture);
            await ResponseContractCapture.WriteAsync(example, "report-preview-pdf-es", Ct, environment: Capture);
        }

        await ResponseContractCapture.WriteAsync(excel, "report-preview-excel-" + culture, Ct, environment: Capture);
        var sheet = await pdf.ReadJsonAsync();
        Assert.Equal((60, 2, 2), (sheet.GetProperty("records").GetInt32(), sheet.GetProperty("sheet").GetProperty("number").GetInt32(), sheet.GetProperty("sheet").GetProperty("count").GetInt32()));
        Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], sheet.GetProperty("sheet").GetProperty("image").GetBytesFromBase64()[..4]);
        Assert.Equal(JsonValueKind.Null, sheet.GetProperty("rows").ValueKind);
        var rows = await excel.ReadJsonAsync();
        Assert.Equal((120, 240, 20), (rows.GetProperty("records").GetInt32(), rows.GetProperty("detailRows").GetInt32(), rows.GetProperty("rows").GetProperty("items").GetArrayLength()));
        Assert.EndsWith(".xlsx", rows.GetProperty("fileName").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task What_cannot_be_read_and_what_is_not_of_the_report_are_told_apart()
    {
        await using var api = Host(new SalesReport(), SalesReport.View, SalesReport.Export);
        using var client = api.CreateClient();

        using var withoutFile = await Send(client, HttpMethod.Post, Route + "/export", NoFilters);
        using var emptyOption = await Send(client, HttpMethod.Post, Route + "/search", new { Filters = new { branch = new string?[] { null } } });
        using var unknown = await Send(client, HttpMethod.Post, Route + "/search", new { Filters = new { color = new[] { "rojo" } } });
        using var empty = await Send(client, HttpMethod.Post, Route + "/export", new { File = "Pdf", Search = "nadie se llama así" });

        Assert.All(new[] { withoutFile, emptyOption, unknown, empty }, response => Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode));
        Assert.True((await emptyOption.ReadJsonAsync()).GetProperty("errors").TryGetProperty("filters", out _));
        Assert.Equal("Reports.Report.RequestInvalid", (await unknown.ReadJsonAsync()).GetProperty("code").GetString());
        Assert.Equal("Reports.Report.Empty", (await empty.ReadJsonAsync()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Of_the_files_a_person_asks_for_at_once_one_is_made_the_last_one_waits_and_the_one_between_goes()
    {
        using var source = new HeldReport();
        await using var api = Host(source, SalesReport.View, SalesReport.Export);
        using var client = api.CreateClient();
        Task<HttpResponseMessage> Preview() => Send(client, HttpMethod.Post, Route + "/preview", new { File = "Excel" });

        var first = Preview();
        await source.WaitForReadsAsync(1, Ct);
        var second = Preview();
        // The queue has no signal of its own: the second one is in it once a third one takes its place.
        await Task.Delay(TimeSpan.FromMilliseconds(300), Ct);
        var third = Preview();

        using var rejected = await second;
        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        Assert.NotNull(rejected.Headers.RetryAfter);
        Assert.Equal(1, source.Reads);
        // Another person does not wait for them.
        var other = Send(client, HttpMethod.Post, Route + "/preview", new { File = "Excel" }, Guid.CreateVersion7().ToString());
        await source.WaitForReadsAsync(2, Ct);
        source.Release();
        using var made = await first;
        using var last = await third;
        using var others = await other;
        Assert.All(new[] { made, last, others }, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        Assert.Equal(3, source.Reads);
    }

    private WebApplicationFactory<Program> Host(IReportSource source, params string[] granted) => factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
    {
        services.AddSingleton(source);
        services.RemoveAll<IPermissionService>();
        services.AddSingleton<IPermissionService>(new PermissionAuthorizationFixture(granted));
    }));

    private static Task<HttpResponseMessage> Send(HttpClient client, HttpMethod method, string url, object? body, string? userId = "", string? language = null) =>
        client.SendAsync(method, url, body is null ? null : JsonContent.Create(body), language, userId is "" ? Person : userId);

    /// <summary>The report of the tests, which does not answer until it is released.</summary>
    private sealed class HeldReport : IReportSource, IDisposable
    {
        private readonly SalesReport report = new();
        private readonly TaskCompletionSource released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly SemaphoreSlim arrived = new(0);
        private int reads;

        public int Reads => Volatile.Read(ref reads);
        public string Key => report.Key;
        public string ViewPermission => report.ViewPermission;
        public string ExportPermission => report.ExportPermission;
        public ReportDescription Describe(string culture) => report.Describe(culture);

        public async Task<Result<ReportReading>> ReadAsync(ReportQuery query, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref reads);
            arrived.Release();
            await released.Task.WaitAsync(cancellationToken);
            return await report.ReadAsync(query, cancellationToken);
        }

        public async Task WaitForReadsAsync(int count, CancellationToken cancellationToken)
        {
            while (Reads < count) await arrived.WaitAsync(cancellationToken);
        }

        public void Release() => released.TrySetResult();
        public void Dispose() => arrived.Dispose();
    }
}
