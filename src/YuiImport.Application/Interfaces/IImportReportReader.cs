using YuiImport.Application.DTOs;

namespace YuiImport.Application.Interfaces;

public interface IImportReportReader
{
    Task<ImportReportDto> SummarizeAsync(DateTimeOffset? from, DateTimeOffset? to, CancellationToken cancellationToken);
}
