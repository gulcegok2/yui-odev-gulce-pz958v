using YuiImport.Domain.Entities;
using YuiImport.Domain.Enums;
using YuiImport.Domain.Exceptions;
using YuiImport.Domain.Imports;

namespace YuiImport.UnitTests;

public sealed class ImportJobRetryTests
{
    [Fact]
    public void PermanentFailureCannotBeRetried()
    {
        var job = CreateJob();
        job.MarkPermanentFailure("INVALID_HEADER", "Header does not match.", DateTimeOffset.UtcNow);

        var error = Assert.Throws<ImportRetryNotAllowedException>(() => job.QueueForRetry(3));

        Assert.Equal(RetryEligibility.NotRetryable, error.Eligibility);
        Assert.Equal(0, job.AttemptCount);
    }

    [Fact]
    public void ManualRetryKeepsAttemptCountAndProgress()
    {
        var job = CreateJob();
        job.MarkTransientFailure(ImportJob.TransientDatabase, "timeout", 3, TimeSpan.FromSeconds(60), DateTimeOffset.UtcNow);

        job.QueueForRetry(3);

        Assert.Equal(ImportJobStatus.Pending, job.Status);
        Assert.Equal(1, job.AttemptCount);
        Assert.Null(job.NextRetryAt);
    }

    [Fact]
    public void ThirdTransientFailureClosesRetry()
    {
        var job = CreateJob();
        var now = DateTimeOffset.UtcNow;
        job.MarkTransientFailure(ImportJob.TransientIo, "locked", 3, TimeSpan.FromSeconds(60), now);
        job.QueueForRetry(3);
        job.MarkTransientFailure(ImportJob.TransientIo, "locked", 3, TimeSpan.FromSeconds(60), now);
        job.QueueForRetry(3);
        job.MarkTransientFailure(ImportJob.TransientIo, "locked", 3, TimeSpan.FromSeconds(60), now);

        Assert.False(job.Retryable);
        Assert.Equal(RetryEligibility.AttemptsExhausted, job.EvaluateRetry(3));
    }

    [Fact]
    public void SameIdempotencyKeyWithDifferentHashConflicts()
    {
        var hashA = new string('a', 64);
        var hashB = new string('b', 64);

        Assert.Equal(IdempotencyDecision.StartNew, IdempotencyRules.Evaluate(null, hashA));
        Assert.Equal(IdempotencyDecision.ReturnExisting, IdempotencyRules.Evaluate(hashA, hashA.ToUpperInvariant()));
        Assert.Equal(IdempotencyDecision.Conflict, IdempotencyRules.Evaluate(hashA, hashB));
    }

    private static ImportJob CreateJob() =>
        ImportJob.CreatePending(Guid.NewGuid(), "customers.csv", new string('a', 64), null, 5000, DateTimeOffset.UtcNow);
}
