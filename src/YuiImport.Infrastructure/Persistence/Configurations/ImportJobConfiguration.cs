using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using YuiImport.Domain.Entities;

namespace YuiImport.Infrastructure.Persistence.Configurations;

public sealed class ImportJobConfiguration : IEntityTypeConfiguration<ImportJob>
{
    public void Configure(EntityTypeBuilder<ImportJob> builder)
    {
        builder.ToTable("import_jobs");
        builder.HasKey(job => job.Id);
        builder.Property(job => job.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(job => job.OriginalFileName).HasColumnName("original_file_name").IsRequired();
        builder.Property(job => job.StoredFileName).HasColumnName("stored_file_name").IsRequired();
        builder.Property(job => job.IdempotencyKey).HasColumnName("idempotency_key").HasMaxLength(128);
        builder.Property(job => job.ContentSha256).HasColumnName("content_sha256").HasMaxLength(64).IsRequired();
        builder.Property(job => job.OwnerId).HasColumnName("owner_id").HasMaxLength(128);
        builder.Property(job => job.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(job => job.ProcessedRecords).HasColumnName("processed_records");
        builder.Property(job => job.SuccessCount).HasColumnName("success_count");
        builder.Property(job => job.ErrorCount).HasColumnName("error_count");
        builder.Property(job => job.DuplicateCount).HasColumnName("duplicate_count").HasDefaultValue(0L);
        builder.Property(job => job.LastProcessedRecord).HasColumnName("last_processed_record");
        builder.Property(job => job.TotalRecords).HasColumnName("total_records");
        builder.Property(job => job.BatchSize).HasColumnName("batch_size");
        builder.Property(job => job.CreatedAt).HasColumnName("created_at");
        builder.Property(job => job.StartedAt).HasColumnName("started_at");
        builder.Property(job => job.CompletedAt).HasColumnName("completed_at");
        builder.Property(job => job.LockedBy).HasColumnName("locked_by");
        builder.Property(job => job.FencingToken).HasColumnName("fencing_token");
        builder.Property(job => job.LeaseUntil).HasColumnName("lease_until");
        builder.Property(job => job.AttemptCount).HasColumnName("attempt_count");
        builder.Property(job => job.CancelRequested).HasColumnName("cancel_requested");
        builder.Property(job => job.FailureCode).HasColumnName("failure_code").HasMaxLength(64);
        builder.Property(job => job.FailureReason).HasColumnName("failure_reason");
        builder.Property(job => job.Retryable).HasColumnName("retryable");
        builder.Property(job => job.NextRetryAt).HasColumnName("next_retry_at");
        builder.Property(job => job.FileDeletedAt).HasColumnName("file_deleted_at");

        builder.HasIndex(job => job.IdempotencyKey)
            .IsUnique()
            .HasFilter("idempotency_key IS NOT NULL");
        builder.HasIndex(job => job.CreatedAt)
            .HasFilter("status IN ('Pending', 'Processing')")
            .HasDatabaseName("ix_import_jobs_claim");
        builder.HasIndex(job => job.CreatedAt).HasDatabaseName("ix_import_jobs_created_at");
        builder.HasIndex(job => new { job.OwnerId, job.CreatedAt }).HasDatabaseName("ix_import_jobs_owner_created_at");
        builder.HasIndex(job => job.NextRetryAt)
            .HasFilter("status = 'Failed' AND retryable = true")
            .HasDatabaseName("ix_import_jobs_retry");
    }
}
