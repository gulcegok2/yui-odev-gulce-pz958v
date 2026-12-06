using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using YuiImport.Application.DTOs;
using YuiImport.Application.Reports;

namespace YuiImport.Api.Controllers;

[ApiController]
[Authorize(Roles = "Admin,Reader")]
[Route("api/reports")]
public sealed class ReportsController : ControllerBase
{
    private readonly ImportReportQuery _reports;

    public ReportsController(ImportReportQuery reports)
    {
        _reports = reports;
    }

    [HttpGet("summary")]
    public Task<ActionResult<ImportReportDto>> Summary(
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        CancellationToken cancellationToken) =>
        ReportAsync(from, to, cancellationToken);

    [HttpGet("imports")]
    public Task<ActionResult<ImportReportDto>> Imports(
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        CancellationToken cancellationToken) =>
        ReportAsync(from, to, cancellationToken);

    private async Task<ActionResult<ImportReportDto>> ReportAsync(
        DateTimeOffset? from,
        DateTimeOffset? to,
        CancellationToken cancellationToken)
    {
        var report = await _reports.SummarizeAsync(from, to, cancellationToken);
        return Ok(report);
    }
}
