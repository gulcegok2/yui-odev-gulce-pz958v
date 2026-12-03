using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using YuiImport.Application.DTOs;
using YuiImport.Application.Imports;

namespace YuiImport.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<ImportUploadService>();
        services.AddScoped<ImportJobCommandService>();
        services.AddScoped<ImportQueryService>();
        services.AddScoped<Customers.CustomerQueryService>();
        services.AddScoped<Reports.ImportReportQuery>();
        services.AddScoped<IValidator<CsvCustomerRow>, CustomerCsvRowValidator>();
        return services;
    }
}
