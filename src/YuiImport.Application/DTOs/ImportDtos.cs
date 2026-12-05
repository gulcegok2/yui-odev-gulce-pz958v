using YuiImport.Domain.Enums;

namespace YuiImport.Application.DTOs;

public sealed record ImportJobDto(
    Guid JobId,
    string OriginalFileName,
    string ContentSha256,
    ImportJobStatus Status,
    long ProcessedRecords,
    long SuccessCount,
    long ErrorCount,
    long DuplicateCount,
    long LastProcessedRecord,
    long? TotalRecords,
    bool Retryable,
    int AttemptCount,
    string? FailureCode,
    string? FailureReason,
    bool CancelRequested,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt,
    DateTimeOffset? FileDeletedAt);

public sealed record ImportProgressDto(
    Guid JobId,
    ImportJobStatus Status,
    long ProcessedRecords,
    long SuccessCount,
    long ErrorCount,
    long DuplicateCount,
    long? TotalRecords);

public sealed record ImportErrorDto(
    long Id,
    int? RecordNumber,
    int? LineNumber,
    string ErrorCode,
    string? FieldName,
    string ErrorMessage,
    string? CustomerId,
    string? NationalId);

public sealed record CustomerDto(
    long Id,
    string CustomerId,
    string FirstName,
    string LastName,
    string NationalId,
    string Email,
    string Phone,
    DateOnly BirthDate,
    DateTimeOffset CreatedDate,
    Guid ImportJobId,
    int SourceRecordNumber,
    DateTimeOffset ImportedAt);

public sealed record ImportReportDto(
    int JobCount,
    int Pending,
    int Processing,
    int Completed,
    int Failed,
    int PartiallyCompleted,
    long SuccessCount,
    long ErrorCount,
    long DuplicateCount);

public sealed record UploadAcceptedDto(Guid JobId, ImportJobStatus Status, bool Existing);

public sealed record PageDto<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);

public sealed record CsvCustomerRow
{
    public string? CustomerId { get; init; }
    public string? FirstName { get; init; }
    public string? LastName { get; init; }
    public string? NationalId { get; init; }
    public string? Email { get; init; }
    public string? Phone { get; init; }
    public string? BirthDate { get; init; }
    public string? CreatedDate { get; init; }
}

public sealed record CsvCustomerRecord(
    int RecordNumber,
    int PhysicalLineNumber,
    string RawRecord,
    CsvCustomerRow Data);
