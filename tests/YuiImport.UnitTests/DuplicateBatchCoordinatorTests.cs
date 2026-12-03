using YuiImport.Application.Imports;
using YuiImport.Application.Interfaces;
using YuiImport.Domain.Imports;

namespace YuiImport.UnitTests;

public sealed class DuplicateBatchCoordinatorTests
{
    [Fact]
    public async Task RejectedWinnerDoesNotEliminateAnotherRowThatSharedOnlyItsProvisionalKey()
    {
        var currentJob = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var otherJob = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var rows = new[]
        {
            Candidate(10, "A", "X"),
            Candidate(20, "B", "X")
        };
        var store = new StaleThenCommittedStore(otherJob);

        var result = await DuplicateBatchCoordinator.ExecuteAsync(
            currentJob,
            rows,
            store,
            DateTimeOffset.Parse("2024-01-01T00:00:00Z"),
            CancellationToken.None);

        Assert.Equal(new[] { 10 }, store.InsertAttempts[0].Select(row => row.RecordNumber).ToArray());
        Assert.Equal(new[] { 20 }, store.InsertAttempts[1].Select(row => row.RecordNumber).ToArray());
        Assert.Equal(20, Assert.Single(result.ConfirmedWinners).RecordNumber);
        var rejected = Assert.Single(result.Rejected);
        Assert.Equal(10, rejected.RecordNumber);
        Assert.Equal(DuplicateBatchPlanner.DuplicateInDatabase, rejected.PrimaryErrorCode);
        Assert.Equal("NationalId", rejected.PrimaryField);
    }

    private static ImportCandidate Candidate(int recordNumber, string nationalId, string customerId) =>
        new(recordNumber, customerId, "Ada", "Lovelace", nationalId, "ada@example.com", "05321234567",
            new DateOnly(1990, 1, 2), DateTimeOffset.Parse("2024-01-01T00:00:00Z"));

    private sealed class StaleThenCommittedStore : IDuplicateBatchStore
    {
        private readonly Guid _otherJob;
        private int _reads;
        private int _inserts;

        public StaleThenCommittedStore(Guid otherJob)
        {
            _otherJob = otherJob;
        }

        public List<IReadOnlyList<ImportCandidate>> InsertAttempts { get; } = new();

        public Task<Occupancy> ReadOccupiedAsync(
            IReadOnlyCollection<string> nationalIds,
            IReadOnlyCollection<string> customerIds,
            CancellationToken cancellationToken)
        {
            _reads++;
            if (_reads == 1)
                return Task.FromResult(Occupancy.Empty);

            var national = new Dictionary<string, KeyOccupant>(StringComparer.Ordinal)
            {
                ["A"] = new KeyOccupant(_otherJob, 4)
            };
            return Task.FromResult(new Occupancy(national, new Dictionary<string, KeyOccupant>(StringComparer.Ordinal)));
        }

        public Task<IReadOnlyCollection<int>> InsertWinnersAsync(
            Guid importJobId,
            IReadOnlyList<ImportCandidate> winners,
            DateTimeOffset importedAt,
            CancellationToken cancellationToken)
        {
            InsertAttempts.Add(winners);
            _inserts++;
            IReadOnlyCollection<int> inserted = _inserts == 1
                ? Array.Empty<int>()
                : winners.Select(row => row.RecordNumber).ToArray();
            return Task.FromResult(inserted);
        }
    }
}
