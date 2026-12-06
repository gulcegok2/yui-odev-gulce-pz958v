using YuiImport.Domain.Enums;
using YuiImport.Domain.Exceptions;

namespace YuiImport.Domain.Entities;

public sealed class ImportJob
{
    public const string TransientDatabase = "TRANSIENT_DATABASE";
    public const string TransientIo = "TRANSIENT_IO";

    private ImportJob()
    {
        OriginalFileName = "";
        StoredFileName = "";
        ContentSha256 = "";
    }

    public Guid Id { get; private set; }
    public string OriginalFileName { get; private set; }
    public string StoredFileName { get; private set; }
    public string? IdempotencyKey { get; private set; }
    public string ContentSha256 { get; private set; }
    public string? OwnerId { get; private set; }
    public ImportJobStatus Status { get; private set; }
    public long ProcessedRecords { get; private set; }
    public long SuccessCount { get; private set; }
    public long ErrorCount { get; private set; }
    public long DuplicateCount { get; private set; }
    public long LastProcessedRecord { get; private set; }
    public long? TotalRecords { get; private set; }
    public int BatchSize { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? StartedAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }
    public string? LockedBy { get; private set; }
    public long FencingToken { get; private set; }
    public DateTimeOffset? LeaseUntil { get; private set; }
    public int AttemptCount { get; private set; }
    public bool CancelRequested { get; private set; }
    public string? FailureCode { get; private set; }
    public string? FailureReason { get; private set; }
    public bool Retryable { get; private set; }
    public DateTimeOffset? NextRetryAt { get; private set; }
    public DateTimeOffset? FileDeletedAt { get; private set; }

    public static ImportJob CreatePending(
        Guid id,
        string originalFileName,
        string contentSha256,
        string? idempotencyKey,
        int batchSize,
        DateTimeOffset createdAt,
        string? ownerId = null)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("Job id is required.", nameof(id));
        if (contentSha256.Length != 64)
            throw new ArgumentException("Content hash must be a 64 character SHA-256 hex string.", nameof(contentSha256));
        if (batchSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(batchSize));

        return new ImportJob
        {
            Id = id,
            OriginalFileName = string.IsNullOrWhiteSpace(originalFileName) ? "upload.csv" : originalFileName,
            StoredFileName = $"{id:N}.csv",
            ContentSha256 = contentSha256.ToLowerInvariant(),
            OwnerId = string.IsNullOrWhiteSpace(ownerId) ? null : ownerId.Trim(),
            IdempotencyKey = string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey.Trim(),
            Status = ImportJobStatus.Pending,
            BatchSize = batchSize,
            CreatedAt = createdAt
        };
    }

    public RetryEligibility EvaluateRetry(int maxAttempts)
    {
        if (maxAttempts <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxAttempts));
        if (Status == ImportJobStatus.Pending)
            return RetryEligibility.AlreadyQueued;
        if (Status != ImportJobStatus.Failed)
            return RetryEligibility.NotFailed;
        if (AttemptCount >= maxAttempts)
            return RetryEligibility.AttemptsExhausted;
        if (!Retryable)
            return RetryEligibility.NotRetryable;
        return RetryEligibility.Allowed;
    }

    public void QueueForRetry(int maxAttempts)
    {
        var eligibility = EvaluateRetry(maxAttempts);
        if (eligibility == RetryEligibility.AlreadyQueued)
            return;
        if (eligibility != RetryEligibility.Allowed)
            throw new ImportRetryNotAllowedException(eligibility);

        Status = ImportJobStatus.Pending;
        NextRetryAt = null;
        LockedBy = null;
        LeaseUntil = null;
    }

    public void RequestCancel()
    {
        if (Status is ImportJobStatus.Completed or ImportJobStatus.Failed or ImportJobStatus.PartiallyCompleted)
            throw new DomainException("A finished import cannot be cancelled.");
        CancelRequested = true;
    }

    public void MarkTransientFailure(
        string failureCode,
        string reason,
        int maxAttempts,
        TimeSpan cooldown,
        DateTimeOffset now)
    {
        if (failureCode is not (TransientDatabase or TransientIo))
            throw new DomainException("Only transient database or IO failures can be retried.");

        AttemptCount++;
        FailureCode = failureCode;
        FailureReason = reason;
        Status = ImportJobStatus.Failed;
        CompletedAt = now;
        LockedBy = null;
        LeaseUntil = null;
        if (AttemptCount >= maxAttempts)
        {
            Retryable = false;
            NextRetryAt = null;
        }
        else
        {
            Retryable = true;
            NextRetryAt = now.Add(cooldown);
        }
    }

    public void MarkPermanentFailure(string failureCode, string reason, DateTimeOffset now)
    {
        if (failureCode is TransientDatabase or TransientIo)
            throw new DomainException("Transient failures must use MarkTransientFailure.");

        Status = ImportJobStatus.Failed;
        FailureCode = failureCode;
        FailureReason = reason;
        Retryable = false;
        NextRetryAt = null;
        CompletedAt = now;
        LockedBy = null;
        LeaseUntil = null;
    }
}
