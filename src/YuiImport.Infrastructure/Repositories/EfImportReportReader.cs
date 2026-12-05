using Microsoft.EntityFrameworkCore;
using YuiImport.Application.DTOs;
using YuiImport.Application.Interfaces;
using YuiImport.Domain.Enums;
using YuiImport.Infrastructure.Persistence;

namespace YuiImport.Infrastructure.Repositories;

public sealed class EfImportReportReader : IImportReportReader
{
    private readonly ImportDbContext _db;

    public EfImportReportReader(ImportDbContext db)
    {
        _db = db;
    }

    public async Task<ImportReportDto> SummarizeAsync(
        DateTimeOffset? from,
        DateTimeOffset? to,
        CancellationToken cancellationToken)
    {
        var query = _db.ImportJobs.AsNoTracking();
        if (from is not null)
            query = query.Where(job => job.CreatedAt >= from);
        if (to is not null)
            query = query.Where(job => job.CreatedAt < to);

        var groups = await query
            .GroupBy(job => job.Status)
            .Select(group => new
            {
                Status = group.Key,
                Count = group.Count(),
                Success = group.Sum(job => job.SuccessCount),
                Error = group.Sum(job => job.ErrorCount),
                Duplicate = group.Sum(job => job.DuplicateCount)
            })
            .ToListAsync(cancellationToken);

        int Count(ImportJobStatus status) => groups.FirstOrDefault(group => group.Status == status)?.Count ?? 0;
        return new ImportReportDto(
            groups.Sum(group => group.Count),
            Count(ImportJobStatus.Pending),
            Count(ImportJobStatus.Processing),
            Count(ImportJobStatus.Completed),
            Count(ImportJobStatus.Failed),
            Count(ImportJobStatus.PartiallyCompleted),
            groups.Sum(group => group.Success),
            groups.Sum(group => group.Error),
            groups.Sum(group => group.Duplicate));
    }
}
