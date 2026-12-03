using YuiImport.Application.DTOs;

namespace YuiImport.Application.Interfaces;

/// <summary>Reads customer CSV records incrementally. The implementation must not buffer the full file.</summary>
public interface ICsvRecordStream
{
    IAsyncEnumerable<CsvCustomerRecord> ReadAsync(Stream csv, CancellationToken cancellationToken);
}
