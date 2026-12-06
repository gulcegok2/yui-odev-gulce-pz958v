using System.Diagnostics;
using YuiImport.Domain.Exceptions;

namespace YuiImport.Api.Middleware;

public sealed class ExceptionHandlingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ExceptionHandlingMiddleware> _logger;

    public ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (IdempotencyConflictException exception)
        {
            await WriteAsync(context, StatusCodes.Status409Conflict, exception.Message, context.TraceIdentifier);
        }
        catch (ImportRetryNotAllowedException exception)
        {
            await WriteAsync(context, StatusCodes.Status409Conflict, exception.Message, context.TraceIdentifier);
        }
        catch (DomainException exception)
        {
            await WriteAsync(context, StatusCodes.Status400BadRequest, exception.Message, context.TraceIdentifier);
        }
        catch (NotImplementedException exception)
        {
            _logger.LogWarning(exception, "A requested operation is not implemented. TraceId {TraceId}", context.TraceIdentifier);
            await WriteAsync(context, StatusCodes.Status501NotImplemented, "The requested operation is not available.", context.TraceIdentifier);
        }
        catch (Exception exception)
        {
            var traceId = Activity.Current?.Id ?? context.TraceIdentifier;
            _logger.LogError(exception, "Unhandled exception. TraceId {TraceId}", traceId);
            await WriteAsync(context, StatusCodes.Status500InternalServerError, "Unexpected error.", traceId);
        }
    }

    private static Task WriteAsync(HttpContext context, int statusCode, string title, string traceId)
    {
        if (context.Response.HasStarted)
            return Task.CompletedTask;
        return Results.Problem(title: title, statusCode: statusCode, extensions: new Dictionary<string, object?>
        {
            ["traceId"] = traceId
        }).ExecuteAsync(context);
    }
}
