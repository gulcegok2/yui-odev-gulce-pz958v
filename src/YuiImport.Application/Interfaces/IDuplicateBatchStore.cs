using YuiImport.Domain.Imports;

namespace YuiImport.Application.Interfaces;

public interface IDuplicateBatchStore
{
    Task<Occupancy> ReadOccupiedAsync(
        IReadOnlyCollection<string> nationalIds,
        IReadOnlyCollection<string> customerIds,
        CancellationToken cancellationToken);

    Task<IReadOnlyCollection<int>> InsertWinnersAsync(
        Guid importJobId,
        IReadOnlyList<ImportCandidate> winners,
        DateTimeOffset importedAt,
        CancellationToken cancellationToken);
}
