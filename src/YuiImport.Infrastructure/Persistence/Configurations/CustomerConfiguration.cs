using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using YuiImport.Domain.Entities;

namespace YuiImport.Infrastructure.Persistence.Configurations;

public sealed class CustomerConfiguration : IEntityTypeConfiguration<Customer>
{
    public void Configure(EntityTypeBuilder<Customer> builder)
    {
        builder.ToTable("customers");
        builder.HasKey(customer => customer.Id);
        builder.Property(customer => customer.Id).HasColumnName("id").UseIdentityAlwaysColumn();
        builder.Property(customer => customer.CustomerId).HasColumnName("customer_id").HasMaxLength(64).IsRequired();
        builder.Property(customer => customer.FirstName).HasColumnName("first_name").HasMaxLength(100).IsRequired();
        builder.Property(customer => customer.LastName).HasColumnName("last_name").HasMaxLength(100).IsRequired();
        builder.Property(customer => customer.NationalId).HasColumnName("national_id").HasMaxLength(11).IsRequired();
        builder.Property(customer => customer.Email).HasColumnName("email").HasMaxLength(254).IsRequired();
        builder.Property(customer => customer.Phone).HasColumnName("phone").HasMaxLength(20).IsRequired();
        builder.Property(customer => customer.BirthDate).HasColumnName("birth_date").IsRequired();
        builder.Property(customer => customer.CreatedDate).HasColumnName("created_date").IsRequired();
        builder.Property(customer => customer.ImportJobId).HasColumnName("import_job_id").IsRequired();
        builder.Property(customer => customer.SourceRecordNumber).HasColumnName("source_record_number").IsRequired();
        builder.Property(customer => customer.ImportedAt).HasColumnName("imported_at").IsRequired();
        builder.HasIndex(customer => customer.CustomerId).IsUnique();
        builder.HasIndex(customer => customer.NationalId).IsUnique();
        builder.HasIndex(customer => customer.ImportJobId);
        builder.HasOne<ImportJob>().WithMany().HasForeignKey(customer => customer.ImportJobId);
    }
}
