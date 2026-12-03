using Microsoft.EntityFrameworkCore;
using YuiImport.Application.Interfaces;
using YuiImport.Domain.Entities;
using YuiImport.Infrastructure.Persistence;

namespace YuiImport.Infrastructure.Repositories;

public sealed class EfImportErrorRepository : IImportErrorRepository
{
    private readonly ImportDbContext _db;

    public EfImportErrorRepository(ImportDbContext db)
    {
        _db = db;
    }

    public async Task<(IReadOnlyList<ImportError> Items, int Total)> ListAsync(
        Guid importJobId,
        int skip,
        int take,
        CancellationToken cancellationToken)
    {
        var query = _db.ImportErrors.AsNoTracking().Where(error => error.ImportJobId == importJobId);
        var total = await query.CountAsync(cancellationToken);
        var items = await query.OrderBy(error => error.RecordNumber).Skip(skip).Take(take).ToListAsync(cancellationToken);
        return (items, total);
    }
}
