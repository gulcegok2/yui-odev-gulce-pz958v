using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using System.Security.Claims;
using YuiImport.Api.Security;
using YuiImport.Application.Common;
using YuiImport.Application.DTOs;
using YuiImport.Application.Imports;
using YuiImport.Domain.Enums;
using YuiImport.Domain.Exceptions;

namespace YuiImport.Api.Controllers;

[ApiController]
[Authorize(Roles = "Admin,Importer")]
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
    [EnableRateLimiting("upload")]
    [DisableFormValueModelBinding]
    public async Task<ActionResult<UploadAcceptedDto>> Upload(CancellationToken cancellationToken)
    {
        if (!Microsoft.Net.Http.Headers.MediaTypeHeaderValue.TryParse(Request.ContentType, out var mediaType) ||
            !string.Equals(mediaType.MediaType.Value, "multipart/form-data", StringComparison.OrdinalIgnoreCase))
            return Problem(statusCode: StatusCodes.Status415UnsupportedMediaType, title: "A multipart CSV upload is required.");

        var boundary = Microsoft.Net.Http.Headers.HeaderUtilities.RemoveQuotes(mediaType.Boundary).Value;
        if (string.IsNullOrWhiteSpace(boundary) || boundary.Length > 128)
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "The multipart boundary is invalid.");

        var reader = new Microsoft.AspNetCore.WebUtilities.MultipartReader(boundary, Request.Body)
        {
            HeadersCountLimit = 16,
            HeadersLengthLimit = 16 * 1024,
            BodyLengthLimit = 268_435_456
        };

        Microsoft.AspNetCore.WebUtilities.MultipartSection? section;
        try
        {
            while ((section = await reader.ReadNextSectionAsync(cancellationToken)) is not null)
            {
                if (!Microsoft.Net.Http.Headers.ContentDispositionHeaderValue.TryParse(
                        section.ContentDisposition, out var disposition) ||
                    !string.Equals(disposition.DispositionType.Value, "form-data", StringComparison.OrdinalIgnoreCase))
                    continue;

                var fileName = Microsoft.Net.Http.Headers.HeaderUtilities.RemoveQuotes(
                    disposition.FileNameStar.HasValue ? disposition.FileNameStar : disposition.FileName).Value;
                if (string.IsNullOrWhiteSpace(fileName))
                    continue;

                var rawIdempotencyKey = Request.Headers["Idempotency-Key"].FirstOrDefault();
                var idempotencyKey = string.IsNullOrWhiteSpace(rawIdempotencyKey)
                    ? null
                    : Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                        System.Text.Encoding.UTF8.GetBytes(CurrentOwner + "\n" + rawIdempotencyKey))).ToLowerInvariant();
                var accepted = await _uploads.UploadAsync(fileName, idempotencyKey, section.Body, cancellationToken, CurrentOwner);
                return Accepted(accepted);
            }
        }
        catch (IdempotencyConflictException exception)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, title: exception.Message);
        }
        catch (DomainException exception)
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: exception.Message);
        }
        catch (InvalidDataException)
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "The multipart upload is malformed or exceeds the upload limit.");
        }
        catch (IOException)
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "The multipart upload is malformed or was interrupted.");
        }

        return Problem(statusCode: StatusCodes.Status400BadRequest, title: "A CSV file field is required.");
    }

    [HttpGet]
    public async Task<ActionResult<PageDto<ImportJobDto>>> List(
        [FromQuery] ImportJobStatus? status,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken cancellationToken = default)
    {
        var request = new PageRequest { Page = page, PageSize = pageSize };
        var result = await _queries.ListAsync(status, request, cancellationToken, IsAdmin ? null : CurrentOwner);
        return Ok(new PageDto<ImportJobDto>(result.Items, result.Total, request.NormalizedPage, request.NormalizedPageSize));
    }

    [HttpGet("{jobId:guid}")]
    public async Task<ActionResult<ImportJobDto>> Get(Guid jobId, CancellationToken cancellationToken)
    {
        if (!await CanAccessJobAsync(jobId, cancellationToken)) return NotFound();
        var job = await _queries.FindAsync(jobId, cancellationToken);
        return job is null ? NotFound() : Ok(job);
    }

    [HttpGet("{jobId:guid}/progress")]
    public async Task<ActionResult<ImportProgressDto>> Progress(Guid jobId, CancellationToken cancellationToken)
    {
        if (!await CanAccessJobAsync(jobId, cancellationToken)) return NotFound();
        var progress = await _queries.ProgressAsync(jobId, cancellationToken);
        return progress is null ? NotFound() : Ok(progress);
    }

    [HttpPost("{jobId:guid}/retry")]
    public async Task<IActionResult> Retry(Guid jobId, CancellationToken cancellationToken)
    {
        if (!await CanAccessJobAsync(jobId, cancellationToken)) return NotFound();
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
        if (!await CanAccessJobAsync(jobId, cancellationToken)) return NotFound();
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
        if (!await CanAccessJobAsync(jobId, cancellationToken)) return NotFound();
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
        if (!await CanAccessJobAsync(jobId, cancellationToken)) return NotFound();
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

    private string CurrentOwner => User.FindFirstValue(ClaimTypes.NameIdentifier)
        ?? throw new InvalidOperationException("Authenticated user identifier is missing.");

    private bool IsAdmin => User.IsInRole("Admin");

    private Task<bool> CanAccessJobAsync(Guid jobId, CancellationToken cancellationToken) =>
        IsAdmin ? Task.FromResult(true) : _queries.IsOwnedByAsync(jobId, CurrentOwner, cancellationToken);

    private static string Csv(string? value) => CsvExportCellEncoder.Encode(value);
}
