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
        CancellationToken cancellationToken = default)
    {
        var request = new PageRequest { Page = page, PageSize = pageSize };
        var result = await _queries.ErrorsAsync(jobId, request, cancellationToken);
        return Ok(new PageDto<ImportErrorDto>(result.Items, result.Total, request.NormalizedPage, request.NormalizedPageSize));
    }

    [HttpGet("{jobId:guid}/errors/export")]
    public IActionResult ExportErrors(Guid jobId) =>
        Problem(
            statusCode: StatusCodes.Status501NotImplemented,
            title: "CSV error export is not implemented.",
            detail: "Paging is available at GET /api/imports/{jobId}/errors. Streaming export is planned with the worker phase.");
}
