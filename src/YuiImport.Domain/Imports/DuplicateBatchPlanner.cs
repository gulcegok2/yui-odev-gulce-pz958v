using YuiImport.Domain.Enums;

namespace YuiImport.Domain.Imports;

public static class DuplicateBatchPlanner
{
    public const string DuplicateInFile = "DUPLICATE_IN_FILE";
    public const string DuplicateInDatabase = "DUPLICATE_IN_DATABASE";

    public static IReadOnlyList<PlannedRow> Plan(
        IReadOnlyList<ImportCandidate> rows,
        IReadOnlyDictionary<string, KeyOccupant> occupiedNationalIds,
        IReadOnlyDictionary<string, KeyOccupant> occupiedCustomerIds,
        Guid currentJobId)
    {
        var nationalIds = new Dictionary<string, KeyOccupant>(occupiedNationalIds, StringComparer.Ordinal);
        var customerIds = new Dictionary<string, KeyOccupant>(occupiedCustomerIds, StringComparer.Ordinal);
        var planned = new List<PlannedRow>(rows.Count);

        foreach (var row in rows.OrderBy(row => row.RecordNumber))
        {
            var conflicts = new List<DuplicateConflict>(2);
            if (nationalIds.TryGetValue(row.NationalId, out var nationalOccupant))
                conflicts.Add(ToConflict("NationalId", nationalOccupant, currentJobId));
            if (customerIds.TryGetValue(row.CustomerId, out var customerOccupant))
                conflicts.Add(ToConflict("CustomerId", customerOccupant, currentJobId));

            if (conflicts.Count == 0)
            {
                var occupant = new KeyOccupant(currentJobId, row.RecordNumber);
                nationalIds[row.NationalId] = occupant;
                customerIds[row.CustomerId] = occupant;
                planned.Add(PlannedRow.Winner(row));
                continue;
            }

            var primary = conflicts
                .OrderBy(conflict => conflict.Origin == DuplicateOrigin.InFile ? 0 : 1)
                .ThenBy(conflict => conflict.ConflictingRecordNumber ?? int.MaxValue)
                .ThenBy(conflict => conflict.FieldName == "NationalId" ? 0 : 1)
                .First();
            var code = conflicts.Any(conflict => conflict.Origin == DuplicateOrigin.InFile)
                ? DuplicateInFile
                : DuplicateInDatabase;
            planned.Add(new PlannedRow(row, false, code, primary.FieldName, conflicts));
        }

        return planned;
    }

    private static DuplicateConflict ToConflict(string fieldName, KeyOccupant occupant, Guid currentJobId)
    {
        var inThisFile = occupant.ImportJobId == currentJobId;
        return new DuplicateConflict(
            fieldName,
            inThisFile ? DuplicateOrigin.InFile : DuplicateOrigin.Database,
            inThisFile ? occupant.SourceRecordNumber : null,
            inThisFile ? null : occupant.ImportJobId);
    }
}
