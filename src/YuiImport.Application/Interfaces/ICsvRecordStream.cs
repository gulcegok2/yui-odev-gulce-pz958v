using YuiImport.Application.DTOs;

namespace YuiImport.Application.Interfaces;

public interface ICsvRecordStream
{
    IAsyncEnumerable<CsvCustomerRow> ReadAsync(Stream csv, CancellationToken cancellationToken);
}
