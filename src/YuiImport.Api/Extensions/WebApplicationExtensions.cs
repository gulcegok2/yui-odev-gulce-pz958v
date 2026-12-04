using Microsoft.EntityFrameworkCore;
using YuiImport.Api.Middleware;
using YuiImport.Infrastructure.Persistence;

namespace YuiImport.Api.Extensions;

public static class WebApplicationExtensions
{
    public static WebApplication UseYuiImportPipeline(this WebApplication app)
    {
        app.UseMiddleware<ExceptionHandlingMiddleware>();
        app.UseSwagger();
        app.UseSwaggerUI();
        app.UseAuthorization();
        app.MapControllers();
        app.MapGet("/health/live", () => Results.Ok(new { status = "alive" }));
        app.MapGet("/health/ready", async (ImportDbContext dbContext, CancellationToken cancellationToken) =>
        {
            var canConnect = await dbContext.Database.CanConnectAsync(cancellationToken);
            return canConnect
                ? Results.Ok(new { status = "ready" })
                : Results.Problem("Database is not reachable.", statusCode: StatusCodes.Status503ServiceUnavailable);
        });
        return app;
    }
}
