using YuiImport.Domain.Imports;

namespace YuiImport.UnitTests;

public sealed class DuplicateBatchPlannerTests
{
    private static readonly Guid JobId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");

    [Fact]
    public void SameTextInDifferentFieldsDoesNotConflict()
    {
        var rows = new[]
        {
            Candidate(10, nationalId: "X", customerId: "1"),
            Candidate(20, nationalId: "1", customerId: "X")
        };

        var plan = DuplicateBatchPlanner.Plan(rows, Empty(), Empty(), JobId);

        Assert.Equal(2, plan.Count(row => row.IsWinner));
    }

    [Fact]
    public void LosingRowDoesNotReserveTheOtherKey()
    {
        var rows = new[]
        {
            Candidate(10, "A", "X"),
            Candidate(20, "A", "Y"),
            Candidate(30, "B", "Y")
        };

        var plan = DuplicateBatchPlanner.Plan(rows, Empty(), Empty(), JobId);

        Assert.True(plan.Single(row => row.RecordNumber == 10).IsWinner);
        Assert.False(plan.Single(row => row.RecordNumber == 20).IsWinner);
        Assert.True(plan.Single(row => row.RecordNumber == 30).IsWinner);
    }

    private static ImportCandidate Candidate(int recordNumber, string nationalId, string customerId) =>
        new(recordNumber, customerId, "Ada", "Lovelace", nationalId, "ada@example.com", "05321234567",
            new DateOnly(1990, 1, 2), DateTimeOffset.Parse("2024-01-01T00:00:00Z"));

    private static Dictionary<string, KeyOccupant> Empty() => new(StringComparer.Ordinal);
}
