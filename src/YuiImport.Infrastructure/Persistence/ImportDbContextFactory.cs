using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace YuiImport.Infrastructure.Persistence;

public sealed class ImportDbContextFactory : IDesignTimeDbContextFactory<ImportDbContext>
{
    public ImportDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Postgres");
        if (string.IsNullOrWhiteSpace(connectionString))
            connectionString = "Host=localhost;Port=5432;Database=yui_import;Username=yui;Password=unused";

        var options = new DbContextOptionsBuilder<ImportDbContext>()
            .UseNpgsql(connectionString)
            .Options;
        return new ImportDbContext(options);
    }
}
