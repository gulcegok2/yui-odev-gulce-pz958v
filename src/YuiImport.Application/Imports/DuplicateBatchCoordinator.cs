using YuiImport.Application.Interfaces;
using YuiImport.Domain.Enums;
using YuiImport.Domain.Imports;

namespace YuiImport.Application.Imports;

public sealed record BatchDuplicateResult(
    IReadOnlyList<ImportCandidate> ConfirmedWinners,
    IReadOnlyList<PlannedRow> Rejected);

public static class DuplicateBatchCoordinator
{
    public static async Task<BatchDuplicateResult> ExecuteAsync(
        Guid currentJobId,
        IReadOnlyList<ImportCandidate> rows,
        IDuplicateBatchStore store,
        DateTimeOffset importedAt,
        CancellationToken cancellationToken)
    {
        var pending = rows.OrderBy(row => row.RecordNumber).ToList();
        var confirmed = new List<ImportCandidate>();
        var rejected = new List<PlannedRow>();
        var stalled = false;
        var guard = 0;

        while (pending.Count > 0)
        {
            if (++guard > rows.Count + 2)
                throw new InvalidOperationException("Duplicate reconciliation did not converge.");

            var occupancy = await store.ReadOccupiedAsync(
                pending.Select(row => row.NationalId).Distinct(StringComparer.Ordinal).ToArray(),
                pending.Select(row => row.CustomerId).Distinct(StringComparer.Ordinal).ToArray(),
                cancellationToken);

            var plan = DuplicateBatchPlanner.Plan(
                pending,
                occupancy.NationalIds,
                occupancy.CustomerIds,
                currentJobId);

Console.WriteLine($"PENDING: {string.Join(", ", pending.Select(x => x.RecordNumber))}");

foreach (var row in plan)
{
    Console.WriteLine(
        $"PLAN: Record={row.RecordNumber}, Winner={row.IsWinner}, " +
        $"Code={row.PrimaryErrorCode}, " +
        $"Conflicts={string.Join(", ", row.Conflicts.Select(c => $"{c.FieldName}:{c.Origin}"))}");
}
            // Database conflicts are definitive: an existing database key
            // cannot become available because another row in this batch succeeds.
            var databaseRejected = plan
                .Where(row =>
                    !row.IsWinner &&
                    row.Conflicts.Any(conflict => conflict.Origin == DuplicateOrigin.Database))
                .ToList();

            var databaseRejectedNumbers = databaseRejected
                .Select(row => row.RecordNumber)
                .ToHashSet();

            rejected.AddRange(databaseRejected);
            Console.WriteLine(
    $"DATABASE REJECTED: {string.Join(", ", databaseRejected.Select(x => x.RecordNumber))}");

            // Keep file-only conflicts pending because their provisional
            // winner may fail to insert due to a concurrent database write.
            pending.RemoveAll(row => databaseRejectedNumbers.Contains(row.RecordNumber));

            var winners = plan
                .Where(row => row.IsWinner)
                .Select(row => row.Candidate)
                .ToList();

            if (winners.Count == 0)
            {
                rejected.AddRange(
                    plan.Where(row => !databaseRejectedNumbers.Contains(row.RecordNumber)));

                break;
            }

            var inserted = await store.InsertWinnersAsync(
                currentJobId,
                winners,
                importedAt,
                cancellationToken);

            var insertedSet = inserted as ISet<int> ?? inserted.ToHashSet();

            Console.WriteLine($"INSERTED: {string.Join(", ", insertedSet)}");

            if (insertedSet.Count == 0)
            {
                if (stalled)
                {
                    var blocked = winners
                        .Select(row => row.RecordNumber)
                        .ToHashSet();

                    rejected.AddRange(
                        winners.Select(PlannedRow.UnresolvedDatabaseConflict));

                    pending.RemoveAll(row => blocked.Contains(row.RecordNumber));
                    stalled = false;
                    continue;
                }

                stalled = true;
                continue;
            }

            stalled = false;

            confirmed.AddRange(
                winners.Where(row => insertedSet.Contains(row.RecordNumber)));

            pending.RemoveAll(row => insertedSet.Contains(row.RecordNumber));
        }

        return new BatchDuplicateResult(confirmed, rejected);
    }
}
