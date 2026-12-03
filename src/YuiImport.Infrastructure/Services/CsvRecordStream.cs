using System.Runtime.CompilerServices;
using System.Text;
using CsvHelper;
using CsvHelper.Configuration;
using YuiImport.Application.DTOs;
using YuiImport.Application.Interfaces;

namespace YuiImport.Infrastructure.Services;

/// <summary>Streams CSV records using CsvHelper. Only the current record is materialized.</summary>
public sealed class CsvRecordStream : ICsvRecordStream
{
    private static readonly HashSet<string> RequiredHeaders = new(StringComparer.Ordinal)
    {
        "customerid", "firstname", "lastname", "nationalid",
        "email", "phone", "birthdate", "createddate"
    };

    public async IAsyncEnumerable<CsvCustomerRecord> ReadAsync(
        Stream csv,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(csv);
        if (!csv.CanRead)
            throw new ArgumentException("The CSV stream must be readable.", nameof(csv));

        using var reader = new StreamReader(
            csv, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 64 * 1024, leaveOpen: true);
        var configuration = new CsvConfiguration(System.Globalization.CultureInfo.InvariantCulture)
        {
            HasHeaderRecord = true,
            PrepareHeaderForMatch = args => NormalizeHeader(args.Header),
            TrimOptions = TrimOptions.Trim,
            DetectColumnCountChanges = true,
            IgnoreBlankLines = true,
            BadDataFound = args => throw new InvalidDataException(
                $"Malformed CSV data near physical line {args.Context.Parser?.Row ?? 0}.")
        };

        using var csvReader = new CsvReader(reader, configuration);
        cancellationToken.ThrowIfCancellationRequested();

        if (!await csvReader.ReadAsync())
            throw new InvalidDataException("The CSV file is empty and does not contain a header.");

        csvReader.ReadHeader();
        ValidateHeaders(csvReader.HeaderRecord);

        // Record numbering follows CSV logical records; header is record 1.
        var recordNumber = 1;
        await foreach (var row in csvReader.GetRecordsAsync<CsvCustomerRow>(cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            recordNumber++;
            yield return new CsvCustomerRecord(
                recordNumber,
                csvReader.Parser.Row,
                csvReader.Parser.RawRecord ?? string.Empty,
                row);
        }
    }

    private static void ValidateHeaders(string[]? headers)
    {
        if (headers is null || headers.Length == 0)
            throw new InvalidDataException("The CSV header row is missing.");

        var normalized = headers.Select(NormalizeHeader).ToArray();
        var duplicates = normalized
            .GroupBy(header => header, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToArray();

        if (duplicates.Length > 0)
            throw new InvalidDataException($"The CSV contains duplicate headers: {string.Join(", ", duplicates)}.");

        var missing = RequiredHeaders.Except(normalized, StringComparer.Ordinal).ToArray();
        if (missing.Length > 0)
            throw new InvalidDataException($"The CSV is missing required headers: {string.Join(", ", missing)}.");
    }

    private static string NormalizeHeader(string header) =>
        new(header.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
}
