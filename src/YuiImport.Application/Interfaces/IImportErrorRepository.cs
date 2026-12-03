using YuiImport.Domain.Entities;

namespace YuiImport.Application.Interfaces;

public interface IImportErrorRepository
{
    Task<(IReadOnlyList<ImportError> Items, int Total)> ListAsync(
        Guid importJobId,
        int skip,
        int take,
        CancellationToken cancellationToken);
}
