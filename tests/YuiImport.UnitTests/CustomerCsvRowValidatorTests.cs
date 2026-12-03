using YuiImport.Application.DTOs;
using YuiImport.Application.Imports;

namespace YuiImport.UnitTests;

public sealed class CustomerCsvRowValidatorTests
{
    [Fact]
    public void ValidRowWithLeadingZeroCustomerIdAndPhoneIsAccepted()
    {
        var result = new CustomerCsvRowValidator().Validate(ValidRow());
        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData("123")]
    [InlineData("01234567890")]
    [InlineData("10000000145")]
    public void InvalidNationalIdIsRejected(string nationalId)
    {
        var result = new CustomerCsvRowValidator().Validate(ValidRow() with { NationalId = nationalId });
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(CsvCustomerRow.NationalId));
    }

    [Fact]
    public void MultipleInvalidFieldsAreReportedTogether()
    {
        var row = ValidRow() with
        {
            FirstName = "",
            Email = "not-an-email",
            BirthDate = "2035-01-01"
        };

        var result = new CustomerCsvRowValidator().Validate(row);

        Assert.Contains(result.Errors, error => error.PropertyName == nameof(CsvCustomerRow.FirstName));
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(CsvCustomerRow.Email));
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(CsvCustomerRow.BirthDate));
    }

    [Fact]
    public void InvalidCreatedDateFormatIsRejected()
    {
        var result = new CustomerCsvRowValidator().Validate(ValidRow() with { CreatedDate = "01/01/2024" });
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(CsvCustomerRow.CreatedDate));
    }

    private static CsvCustomerRow ValidRow() => new()
    {
        CustomerId = "00015",
        FirstName = "Ada",
        LastName = "Lovelace",
        NationalId = "10000000146",
        Email = "ada@example.com",
        Phone = "05321234567",
        BirthDate = "1990-01-02",
        CreatedDate = "2024-01-01T00:00:00Z"
    };
}
