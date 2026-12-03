using YuiImport.Application.DTOs;
using YuiImport.Application.Interfaces;

namespace YuiImport.Infrastructure.Services;

public sealed class NotImplementedCsvRecordStream : ICsvRecordStream
{
    public IAsyncEnumerable<CsvCustomerRow> ReadAsync(Stream csv, CancellationToken cancellationToken) =>
        throw new NotImplementedException(
            "Streaming CSV parsing is not implemented. The worker phase will read records with CsvHelper without loading the file into memory.");
}
