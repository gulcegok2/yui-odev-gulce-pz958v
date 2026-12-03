namespace YuiImport.Domain.Imports;

public sealed record PlannedRow(
    ImportCandidate Candidate,
    bool IsWinner,
    string? PrimaryErrorCode,
    string? PrimaryField,
    IReadOnlyList<DuplicateConflict> Conflicts)
{
    public int RecordNumber => Candidate.RecordNumber;

    public static PlannedRow Winner(ImportCandidate candidate) =>
        new(candidate, true, null, null, Array.Empty<DuplicateConflict>());

    public static PlannedRow UnresolvedDatabaseConflict(ImportCandidate candidate)
    {
        var conflict = new DuplicateConflict("Unknown", Enums.DuplicateOrigin.Database, null, null);
        return new(candidate, false, "DUPLICATE_IN_DATABASE", null, new[] { conflict });
    }
}
