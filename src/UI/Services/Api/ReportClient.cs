using System.Globalization;
using Contracts.Reports;

namespace UI.Services.Api;

public interface IReportClient
{
    /// <summary>Needs ViewReports. No TerminalId = every counter. 400 when from &gt; to or the range is over 366 days.</summary>
    Task<ApiResult<SalesReportDto>> GetSalesAsync(ReportQuery query, CancellationToken ct = default);

    /// <summary>One row per sale line.</summary>
    Task<ApiResult<FileDownload>> DownloadSalesLinesAsync(ReportQuery query, CancellationToken ct = default);

    /// <summary>One row per day.</summary>
    Task<ApiResult<FileDownload>> DownloadDailyAsync(ReportQuery query, CancellationToken ct = default);
}

public sealed class ReportClient(HttpClient http, ApiHealth health) : ApiClientBase(http, health), IReportClient
{
    public Task<ApiResult<SalesReportDto>> GetSalesAsync(ReportQuery query, CancellationToken ct = default) =>
        GetAsync<SalesReportDto>(Url("api/reports/sales", query), ct);

    public Task<ApiResult<FileDownload>> DownloadSalesLinesAsync(ReportQuery query, CancellationToken ct = default) =>
        GetFileAsync(Url("api/reports/sales-lines.csv", query), "sales-lines-" + Day(query.To) + ".csv", ct);

    public Task<ApiResult<FileDownload>> DownloadDailyAsync(ReportQuery query, CancellationToken ct = default) =>
        GetFileAsync(Url("api/reports/daily.csv", query), "daily-" + Day(query.To) + ".csv", ct);

    private static string Url(string path, ReportQuery query) =>
        new Query().Add("from", query.From).Add("to", query.To).Add("terminalId", query.TerminalId).ToString(path);

    private static string Day(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
