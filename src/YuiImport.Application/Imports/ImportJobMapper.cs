using YuiImport.Application.DTOs;
using YuiImport.Domain.Entities;

namespace YuiImport.Application.Imports;

public static class ImportJobMapper
{
    public static ImportJobDto ToDto(ImportJob job) => new(
        job.Id,
        job.OriginalFileName,
        job.ContentSha256,
        job.Status,
        job.ProcessedRecords,
        job.SuccessCount,
        job.ErrorCount,
        job.DuplicateCount,
        job.LastProcessedRecord,
        job.TotalRecords,
        job.Retryable,
        job.AttemptCount,
        job.FailureCode,
        job.FailureReason,
        job.CancelRequested,
        job.CreatedAt,
        job.StartedAt,
        job.CompletedAt,
        job.FileDeletedAt);

    public static ImportProgressDto ToProgress(ImportJob job) => new(
        job.Id,
        job.Status,
        job.ProcessedRecords,
        job.SuccessCount,
        job.ErrorCount,
        job.DuplicateCount,
        job.TotalRecords);

    public static CustomerDto ToDto(Customer customer) => new(
        customer.Id,
        customer.CustomerId,
        customer.FirstName,
        customer.LastName,
        customer.NationalId,
        customer.Email,
        customer.Phone,
        customer.BirthDate,
        customer.CreatedDate,
        customer.ImportJobId,
        customer.SourceRecordNumber,
        customer.ImportedAt);

    public static ImportErrorDto ToDto(ImportError error) => new(
        error.Id,
        error.RecordNumber,
        error.LineNumber,
        error.ErrorCode,
        error.FieldName,
        error.ErrorMessage,
        error.CustomerId,
        error.NationalId);
}
