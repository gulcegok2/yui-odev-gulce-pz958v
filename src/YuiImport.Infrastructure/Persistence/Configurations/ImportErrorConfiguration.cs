using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using YuiImport.Domain.Entities;

namespace YuiImport.Infrastructure.Persistence.Configurations;

public sealed class ImportErrorConfiguration : IEntityTypeConfiguration<ImportError>
{
    public void Configure(EntityTypeBuilder<ImportError> builder)
    {
        builder.ToTable("import_errors");
        builder.HasKey(error => error.Id);
        builder.Property(error => error.Id).HasColumnName("id").UseIdentityAlwaysColumn();
        builder.Property(error => error.ImportJobId).HasColumnName("import_job_id").IsRequired();
        builder.Property(error => error.RecordNumber).HasColumnName("record_number");
        builder.Property(error => error.LineNumber).HasColumnName("line_number");
        builder.Property(error => error.ErrorCode).HasColumnName("error_code").HasMaxLength(64).IsRequired();
        builder.Property(error => error.FieldName).HasColumnName("field_name").HasMaxLength(64);
        builder.Property(error => error.ErrorMessage).HasColumnName("error_message").IsRequired();
        builder.Property(error => error.CustomerId).HasColumnName("customer_id").HasMaxLength(64);
        builder.Property(error => error.NationalId).HasColumnName("national_id").HasMaxLength(32);
        builder.Property(error => error.DetailsJson).HasColumnName("details").HasColumnType("jsonb");
        builder.HasIndex(error => new { error.ImportJobId, error.RecordNumber });
        builder.HasOne<ImportJob>()
            .WithMany()
            .HasForeignKey(error => error.ImportJobId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
