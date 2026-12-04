using Microsoft.AspNetCore.Mvc;
using YuiImport.Application.Common;
using YuiImport.Application.DTOs;
using YuiImport.Application.Imports;
using YuiImport.Domain.Enums;
using YuiImport.Domain.Exceptions;

namespace YuiImport.Api.Controllers;

[ApiController]
[Route("api/imports")]
public sealed class ImportsController : ControllerBase
{
    private readonly ImportUploadService _uploads;
    private readonly ImportQueryService _queries;
    private readonly ImportJobCommandService _commands;

    public ImportsController(ImportUploadService uploads, ImportQueryService queries, ImportJobCommandService commands)
    {
        _uploads = uploads;
        _queries = queries;
        _commands = commands;
    }

    [HttpPost]
    [RequestSizeLimit(268_435_456)]
    [Consumes("multipart/form-data")]
    public async Task<ActionResult<UploadAcceptedDto>> Upload(IFormFile? file, CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "A CSV file is required.");

        await using var stream = file.OpenReadStream();
        var idempotencyKey = Request.Headers["Idempotency-Key"].FirstOrDefault();
        try
        {
            var accepted = await _uploads.UploadAsync(file.FileName, idempotencyKey, stream, cancellationToken);
            return Accepted(accepted);
        }
        catch (IdempotencyConflictException exception)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, title: exception.Message);
        }
        catch (DomainException exception)
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: exception.Message);
        }
    }

    [HttpGet]
    public async Task<ActionResult<PageDto<ImportJobDto>>> List(
        [FromQuery] ImportJobStatus? status,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken cancellationToken = default)
    {
        var request = new PageRequest { Page = page, PageSize = pageSize };
        var result = await _queries.ListAsync(status, request, cancellationToken);
        return Ok(new PageDto<ImportJobDto>(result.Items, result.Total, request.NormalizedPage, request.NormalizedPageSize));
    }

    [HttpGet("{jobId:guid}")]
    public async Task<ActionResult<ImportJobDto>> Get(Guid jobId, CancellationToken cancellationToken)
    {
        var job = await _queries.FindAsync(jobId, cancellationToken);
        return job is null ? NotFound() : Ok(job);
    }

    [HttpGet("{jobId:guid}/progress")]
    public async Task<ActionResult<ImportProgressDto>> Progress(Guid jobId, CancellationToken cancellationToken)
    {
        var progress = await _queries.ProgressAsync(jobId, cancellationToken);
        return progress is null ? NotFound() : Ok(progress);
    }

    [HttpPost("{jobId:guid}/retry")]
    public async Task<IActionResult> Retry(Guid jobId, CancellationToken cancellationToken)
    {
        var result = await _commands.RetryAsync(jobId, cancellationToken);
        return result switch
        {
            RetryCommandResult.Queued => Accepted(new { jobId, status = ImportJobStatus.Pending.ToString() }),
            RetryCommandResult.AlreadyQueued => Ok(new { jobId, status = ImportJobStatus.Pending.ToString() }),
            RetryCommandResult.NotFound => NotFound(),
            _ => Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Retry is only allowed for retryable system failures that still have attempts remaining.")
        };
    }

    [HttpPost("{jobId:guid}/cancel")]
    public async Task<ActionResult<ImportJobDto>> Cancel(Guid jobId, CancellationToken cancellationToken)
    {
        try
        {
            var job = await _commands.CancelAsync(jobId, cancellationToken);
            return job is null ? NotFound() : Ok(job);
        }
        catch (DomainException exception)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, title: exception.Message);
        }
    }

    [HttpGet("{jobId:guid}/errors")]
    public async Task<ActionResult<PageDto<ImportErrorDto>>> Errors(
        Guid jobId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        [FromQuery] string? errorCode = null,
        [FromQuery] string? fieldName = null,
        CancellationToken cancellationToken = default)
    {
        var request = new PageRequest { Page = page, PageSize = pageSize };
        var result = await _queries.ErrorsAsync(jobId, request, cancellationToken, errorCode, fieldName);
        return Ok(new PageDto<ImportErrorDto>(result.Items, result.Total, request.NormalizedPage, request.NormalizedPageSize));
    }

    [HttpGet("{jobId:guid}/errors/export")]
    public async Task<IActionResult> ExportErrors(
        Guid jobId,
        [FromQuery] string? errorCode = null,
        [FromQuery] string? fieldName = null,
        CancellationToken cancellationToken = default)
    {
        var job = await _queries.FindAsync(jobId, cancellationToken);

        if (job is null)
            return NotFound();

        Response.StatusCode = StatusCodes.Status200OK;
        Response.ContentType = "text/csv; charset=utf-8";
        Response.Headers.ContentDisposition =
            $"attachment; filename=\"import-errors-{jobId:N}.csv\"";

        await using var writer = new StreamWriter(
            Response.Body,
            new System.Text.UTF8Encoding(
                encoderShouldEmitUTF8Identifier: true),
            bufferSize: 64 * 1024,
            leaveOpen: true);

        await writer.WriteLineAsync(
            "RecordNumber,LineNumber,ErrorCode,FieldName,ErrorMessage,CustomerId,NationalId");

        await foreach (var error in _queries.StreamErrorsAsync(
            jobId,
            cancellationToken,
            errorCode,
            fieldName))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var row = string.Join(",",
                Csv(error.RecordNumber?.ToString(
                    System.Globalization.CultureInfo.InvariantCulture)),
                Csv(error.LineNumber?.ToString(
                    System.Globalization.CultureInfo.InvariantCulture)),
                Csv(error.ErrorCode),
                Csv(error.FieldName),
                Csv(error.ErrorMessage),
                Csv(error.CustomerId),
                Csv(error.NationalId));

            await writer.WriteLineAsync(row);
        }

        await writer.FlushAsync(cancellationToken);

        return new EmptyResult();
    }

    private static string Csv(string? value)
    {
        if (value is null)
            return string.Empty;

        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
