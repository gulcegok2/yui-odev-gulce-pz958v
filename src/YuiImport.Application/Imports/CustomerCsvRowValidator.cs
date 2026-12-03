using FluentValidation;
using YuiImport.Application.DTOs;

namespace YuiImport.Application.Imports;

public sealed class CustomerCsvRowValidator : AbstractValidator<CsvCustomerRow>
{
    public CustomerCsvRowValidator()
    {
        RuleFor(row => row.CustomerId).NotEmpty().MaximumLength(64);
        RuleFor(row => row.FirstName).NotEmpty().MaximumLength(100);
        RuleFor(row => row.LastName).NotEmpty().MaximumLength(100);
        RuleFor(row => row.NationalId)
            .NotEmpty()
            .Matches("^[0-9]{11}$")
            .WithMessage("NationalId must be an 11 digit string.");
        RuleFor(row => row.Email).NotEmpty().MaximumLength(254).EmailAddress();
        RuleFor(row => row.Phone)
            .NotEmpty()
            .MaximumLength(20)
            .Matches("^\\+?[0-9]{10,15}$")
            .WithMessage("Phone must keep leading zeros and contain 10 to 15 digits.");
        RuleFor(row => row.BirthDate).NotEmpty();
        RuleFor(row => row.CreatedDate).NotEmpty();
    }
}
