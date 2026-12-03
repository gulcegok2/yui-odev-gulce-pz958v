using YuiImport.Application.DTOs;
using YuiImport.Application.Interfaces;

namespace YuiImport.Application.Reports;

public sealed class ImportReportQuery
{
    private readonly IImportReportReader _reports;

    public ImportReportQuery(IImportReportReader reports)
    {
        _reports = reports;
    }

    public Task<ImportReportDto> SummarizeAsync(DateTimeOffset? from, DateTimeOffset? to, CancellationToken cancellationToken) =>
        _reports.SummarizeAsync(from, to, cancellationToken);
}
