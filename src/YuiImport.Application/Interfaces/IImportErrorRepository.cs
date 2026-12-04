using YuiImport.Domain.Entities;

namespace YuiImport.Application.Interfaces;

public interface IImportErrorRepository
{
    Task<(IReadOnlyList<ImportError> Items, int Total)> ListAsync(
        Guid importJobId,
        int skip,
        int take,
        CancellationToken cancellationToken,
        string? errorCode = null,
        string? fieldName = null);

    IAsyncEnumerable<ImportError> StreamAsync(
    Guid importJobId,
    CancellationToken cancellationToken,
    string? errorCode = null,
    string? fieldName = null);
}
