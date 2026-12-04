using System.Globalization;
using System.Text.Json;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using YuiImport.Application.Common;
using YuiImport.Application.DTOs;
using YuiImport.Application.Interfaces;
using YuiImport.Domain.Entities;
using YuiImport.Infrastructure.Persistence;

namespace YuiImport.Infrastructure.BackgroundJobs;

public sealed class ImportJobProcessor
{
    private readonly ImportDbContext _db;
    private readonly IImportJobRepository _jobs;
    private readonly ICustomerBulkWriter _customerBulkWriter;
    private readonly ICsvRecordStream _csv;
    private readonly IValidator<CsvCustomerRow> _validator;
    private readonly ImportOptions _options;

    public ImportJobProcessor(
        ImportDbContext db,
        IImportJobRepository jobs,
        ICustomerBulkWriter customerBulkWriter,
        ICsvRecordStream csv,
        IValidator<CsvCustomerRow> validator,
        IOptions<ImportOptions> options)
    {
        _db = db;
        _jobs = jobs;
        _customerBulkWriter = customerBulkWriter;
        _csv = csv;
        _validator = validator;
        _options = options.Value;
    }

    public async Task ProcessAsync(ImportJob job, string workerId, CancellationToken cancellationToken)
    {
        var filePath = Path.Combine(_options.StoragePath, job.StoredFileName);
        if (!File.Exists(filePath))
            throw new FileNotFoundException("The uploaded CSV file could not be found.", filePath);

        long processed = job.ProcessedRecords;
        long succeeded = job.SuccessCount;
        long errors = job.ErrorCount;
        long lastRecord = job.LastProcessedRecord;
        var batchLimit = Math.Max(1, job.BatchSize);
        var batchCustomers = new List<Customer>(batchLimit);
        var batchErrors = new List<ImportError>(batchLimit);

        await using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read,
            64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);

        await foreach (var record in _csv.ReadAsync(stream, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (record.RecordNumber <= job.LastProcessedRecord)
                continue;

            if (await _jobs.IsCancellationRequestedAsync(job.Id, workerId, job.FencingToken, cancellationToken))
            {
                await FlushAsync();
                await _jobs.FailAsync(job.Id, workerId, job.FencingToken, "CANCELLED",
                    "The import was cancelled by request.", DateTimeOffset.UtcNow, cancellationToken);
                return;
            }

            var validation = await _validator.ValidateAsync(record.Data, cancellationToken);
            processed++;
            lastRecord = record.RecordNumber;

            if (!validation.IsValid)
            {
                errors++;
                foreach (var failure in validation.Errors)
                {
                    batchErrors.Add(ImportError.Create(
                        job.Id, record.RecordNumber, record.PhysicalLineNumber,
                        "VALIDATION_ERROR", failure.PropertyName, failure.ErrorMessage,
                        record.Data.CustomerId, record.Data.NationalId,
                        JsonSerializer.Serialize(new { record.RawRecord })));
                }
            }
            else
            {
                var row = record.Data;
                batchCustomers.Add(Customer.Accept(
                    row.CustomerId!, row.FirstName!, row.LastName!, row.NationalId!,
                    row.Email!, row.Phone!,
                    DateOnly.ParseExact(row.BirthDate!, "yyyy-MM-dd", CultureInfo.InvariantCulture),
                    DateTimeOffset.Parse(row.CreatedDate!, CultureInfo.InvariantCulture),
                    job.Id, record.RecordNumber, DateTimeOffset.UtcNow));
                succeeded++;
            }

            if (batchCustomers.Count + batchErrors.Count >= batchLimit)
                await FlushAsync();
        }

        await FlushAsync();
        await _jobs.CompleteAsync(job.Id, workerId, job.FencingToken, DateTimeOffset.UtcNow, cancellationToken);

        async Task FlushAsync()
        {
            await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
            if (batchCustomers.Count > 0)
            {
                var skippedRecords = await _customerBulkWriter.InsertAsync(batchCustomers, cancellationToken);
                if (skippedRecords.Count > 0)
                {
                    var skippedSet = skippedRecords.ToHashSet();
                    foreach (var customer in batchCustomers.Where(item => skippedSet.Contains(item.SourceRecordNumber)))
                    {
                        batchErrors.Add(ImportError.Create(
                            job.Id,
                            customer.SourceRecordNumber,
                            null,
                            "DUPLICATE_CUSTOMER",
                            null,
                            "CustomerId or NationalId already exists.",
                            customer.CustomerId,
                            customer.NationalId,
                            null));
                    }

                    succeeded -= skippedRecords.Count;
                    errors += skippedRecords.Count;
                }
            }

            if (batchErrors.Count > 0)
                await _db.ImportErrors.AddRangeAsync(batchErrors, cancellationToken);

            if (batchErrors.Count > 0)
                await _db.SaveChangesAsync(cancellationToken);

            var effectiveLeaseSeconds = Math.Max(
                Math.Max(1, _options.LeaseSeconds),
                Math.Max(1, _options.HeartbeatSeconds) + 1);
            var renewed = await _jobs.RenewLeaseAsync(job.Id, workerId, job.FencingToken,
                DateTimeOffset.UtcNow.AddSeconds(effectiveLeaseSeconds), cancellationToken);
            if (!renewed)
                throw new InvalidOperationException("The import lease was lost; this worker no longer owns the job.");

            var updated = await _jobs.UpdateProgressAsync(job.Id, workerId, job.FencingToken,
                processed, succeeded, errors, lastRecord, cancellationToken);
            if (!updated)
                throw new InvalidOperationException("The import progress could not be saved because the job lease was lost.");

            await transaction.CommitAsync(cancellationToken);
            batchCustomers.Clear();
            batchErrors.Clear();
        }
    }
}
