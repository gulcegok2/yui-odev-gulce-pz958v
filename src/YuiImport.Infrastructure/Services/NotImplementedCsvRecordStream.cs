using YuiImport.Application.DTOs;
using YuiImport.Application.Interfaces;

namespace YuiImport.Infrastructure.Services;

public sealed class NotImplementedCsvRecordStream : ICsvRecordStream
{
    public IAsyncEnumerable<CsvCustomerRecord> ReadAsync(
        Stream csv,
        CancellationToken cancellationToken) =>
        throw new NotImplementedException(
            "CSV streaming will be implemented in the CSV parsing stage.");
}