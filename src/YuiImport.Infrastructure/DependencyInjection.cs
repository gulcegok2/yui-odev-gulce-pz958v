using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using YuiImport.Application.Common;
using YuiImport.Application.Interfaces;
using YuiImport.Infrastructure.BackgroundJobs;
using YuiImport.Infrastructure.Persistence;
using YuiImport.Infrastructure.Repositories;
using YuiImport.Infrastructure.Services;
using YuiImport.Infrastructure.Storage;

namespace YuiImport.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Postgres");
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException(
                "ConnectionStrings:Postgres is required. Set ConnectionStrings__Postgres. Do not commit a database password.");

        services.Configure<ImportOptions>(configuration.GetSection(ImportOptions.SectionName));
        services.AddDbContext<ImportDbContext>(options => options.UseNpgsql(connectionString));
        services.AddScoped<IImportJobRepository, EfImportJobRepository>();
        services.AddScoped<ICustomerRepository, EfCustomerRepository>();
        services.AddScoped<PostgresCustomerBulkWriter>();
        services.AddScoped<ICustomerBulkWriter>(provider =>
            provider.GetRequiredService<PostgresCustomerBulkWriter>());
        services.AddScoped<IDuplicateBatchStore>(provider =>
            provider.GetRequiredService<PostgresCustomerBulkWriter>());
        services.AddScoped<IImportErrorRepository, EfImportErrorRepository>();
        services.AddScoped<IImportReportReader, EfImportReportReader>();
        services.AddScoped<IImportFileStore, LocalImportFileStore>();
        services.AddSingleton<ICsvRecordStream, CsvRecordStream>();
        services.AddScoped<ImportJobProcessor>();
        services.AddScoped<ImportFileCleanupService>();
        services.AddHostedService<ImportProcessingWorker>();
        services.AddHostedService<ImportFileCleanupWorker>();
        return services;
    }
}

