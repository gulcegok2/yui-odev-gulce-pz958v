using YuiImport.Api.Middleware;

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
        return app;
    }
}
