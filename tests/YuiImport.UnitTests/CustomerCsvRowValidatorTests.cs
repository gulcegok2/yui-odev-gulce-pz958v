using YuiImport.Application.DTOs;
using YuiImport.Application.Imports;

namespace YuiImport.UnitTests;

public sealed class CustomerCsvRowValidatorTests
{
    [Fact]
    public void LeadingZerosStayValidStringValues()
    {
        var result = new CustomerCsvRowValidator().Validate(new CsvCustomerRow
        {
            CustomerId = "00015",
            FirstName = "Ada",
            LastName = "Lovelace",
            NationalId = "01234567890",
            Email = "ada@example.com",
            Phone = "05321234567",
            BirthDate = "1990-01-02",
            CreatedDate = "2024-01-01T00:00:00Z"
        });

        Assert.True(result.IsValid);
    }

    [Fact]
    public void ShortNationalIdIsRejected()
    {
        var result = new CustomerCsvRowValidator().Validate(new CsvCustomerRow
        {
            CustomerId = "15",
            FirstName = "Ada",
            LastName = "Lovelace",
            NationalId = "123",
            Email = "ada@example.com",
            Phone = "05321234567",
            BirthDate = "1990-01-02",
            CreatedDate = "2024-01-01T00:00:00Z"
        });

        Assert.Contains(result.Errors, error => error.PropertyName == nameof(CsvCustomerRow.NationalId));
    }
}
