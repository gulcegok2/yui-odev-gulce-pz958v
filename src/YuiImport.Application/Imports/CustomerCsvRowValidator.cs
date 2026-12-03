using System.Globalization;
using FluentValidation;
using YuiImport.Application.DTOs;

namespace YuiImport.Application.Imports;

public sealed class CustomerCsvRowValidator : AbstractValidator<CsvCustomerRow>
{
    private static readonly string[] CreatedDateFormats =
    [
        "yyyy-MM-dd'T'HH:mm:ssK",
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK"
    ];

    public CustomerCsvRowValidator()
    {
        RuleFor(row => row.CustomerId)
            .NotEmpty().WithMessage("Customer ID is required.")
            .MaximumLength(64);
        RuleFor(row => row.FirstName).NotEmpty().MaximumLength(100);
        RuleFor(row => row.LastName).NotEmpty().MaximumLength(100);
        RuleFor(row => row.NationalId)
            .NotEmpty()
            .Must(IsValidNationalId)
            .WithMessage("National ID must be a valid 11-digit Turkish identity number.");
        RuleFor(row => row.Email)
            .NotEmpty()
            .MaximumLength(254)
            .EmailAddress();
        RuleFor(row => row.Phone)
            .NotEmpty()
            .MaximumLength(20)
            .Matches("^\\+?[0-9]{10,15}$")
            .WithMessage("Phone must contain 10 to 15 digits and may start with '+'.");
        RuleFor(row => row.BirthDate)
            .NotEmpty()
            .Must(BeValidBirthDate)
            .WithMessage("Birth Date must use yyyy-MM-dd and cannot be in the future.");
        RuleFor(row => row.CreatedDate)
            .NotEmpty()
            .Must(BeValidCreatedDate)
            .WithMessage("Created Date must be an ISO-8601 timestamp with timezone, e.g. 2024-01-01T10:30:00Z.");
    }

    private static bool IsValidNationalId(string? value)
    {
        if (value is null || value.Length != 11 || value[0] == '0' || value.Any(ch => ch is < '0' or > '9'))
            return false;

        var digits = value.Select(ch => ch - '0').ToArray();
        var oddSum = digits[0] + digits[2] + digits[4] + digits[6] + digits[8];
        var evenSum = digits[1] + digits[3] + digits[5] + digits[7];
        var tenthDigit = ((oddSum * 7) - evenSum) % 10;
        if (tenthDigit < 0)
            tenthDigit += 10;

        var eleventhDigit = digits.Take(10).Sum() % 10;
        return digits[9] == tenthDigit && digits[10] == eleventhDigit;
    }

    private static bool BeValidBirthDate(string? value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
        && date <= DateOnly.FromDateTime(DateTime.UtcNow);

    private static bool BeValidCreatedDate(string? value) =>
        DateTimeOffset.TryParseExact(
            value,
            CreatedDateFormats,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal,
            out _);
}
