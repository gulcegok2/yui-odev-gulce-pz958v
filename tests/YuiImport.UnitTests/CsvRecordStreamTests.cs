using System.Text;
using YuiImport.Infrastructure.Services;

namespace YuiImport.UnitTests;

public sealed class CsvRecordStreamTests
{
    private readonly CsvRecordStream _stream = new();

    [Fact]
    public async Task ReadsRecordsIncrementallyAndMapsSpacedHeaders()
    {
        const string csv = "Customer ID,First Name,Last Name,National ID,Email,Phone,Birth Date,Created Date\n" +
                           "0001,Ada,Lovelace,10000000146,ada@example.com,05321234567,1990-01-02,2024-01-01T00:00:00Z\n" +
                           "0002,Alan,Turing,10000000153,alan@example.com,05321234568,1912-06-23,2024-01-02T00:00:00Z\n";
        await using var input = new MemoryStream(Encoding.UTF8.GetBytes(csv));

        var records = new List<YuiImport.Application.DTOs.CsvCustomerRecord>();
        await foreach (var record in _stream.ReadAsync(input, CancellationToken.None))
            records.Add(record);

        Assert.Equal(2, records.Count);
        Assert.Equal(2, records[0].RecordNumber);
        Assert.Equal(2, records[0].PhysicalLineNumber);
        Assert.Equal("0001", records[0].Data.CustomerId);
        Assert.Equal(3, records[1].RecordNumber);
        Assert.Equal("Alan", records[1].Data.FirstName);
    }

    [Fact]
    public async Task RejectsMissingRequiredHeader()
    {
        const string csv = "Customer ID,First Name,Last Name,National ID,Email,Phone,Birth Date\n";
        await using var input = new MemoryStream(Encoding.UTF8.GetBytes(csv));

        var exception = await Assert.ThrowsAsync<InvalidDataException>(async () =>
        {
            await foreach (var _ in _stream.ReadAsync(input, CancellationToken.None)) { }
        });

        Assert.Contains("createddate", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RejectsEmptyFile()
    {
        await using var input = new MemoryStream();

        await Assert.ThrowsAsync<InvalidDataException>(async () =>
        {
            await foreach (var _ in _stream.ReadAsync(input, CancellationToken.None)) { }
        });
    }
}
