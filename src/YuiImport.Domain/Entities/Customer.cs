namespace YuiImport.Domain.Entities;

public sealed class Customer
{
    private Customer()
    {
        CustomerId = "";
        FirstName = "";
        LastName = "";
        NationalId = "";
        Email = "";
        Phone = "";
    }

    public long Id { get; private set; }
    public string CustomerId { get; private set; }
    public string FirstName { get; private set; }
    public string LastName { get; private set; }
    public string NationalId { get; private set; }
    public string Email { get; private set; }
    public string Phone { get; private set; }
    public DateOnly BirthDate { get; private set; }
    public DateTimeOffset CreatedDate { get; private set; }
    public Guid ImportJobId { get; private set; }
    public int SourceRecordNumber { get; private set; }
    public DateTimeOffset ImportedAt { get; private set; }

    public static Customer Accept(
        string customerId,
        string firstName,
        string lastName,
        string nationalId,
        string email,
        string phone,
        DateOnly birthDate,
        DateTimeOffset createdDate,
        Guid importJobId,
        int sourceRecordNumber,
        DateTimeOffset importedAt)
    {
        if (string.IsNullOrWhiteSpace(customerId))
            throw new ArgumentException("CustomerId is required.", nameof(customerId));
        if (string.IsNullOrWhiteSpace(nationalId))
            throw new ArgumentException("NationalId is required.", nameof(nationalId));
        if (sourceRecordNumber < 2)
            throw new ArgumentOutOfRangeException(nameof(sourceRecordNumber), "Data records start at record 2.");

        return new Customer
        {
            CustomerId = customerId,
            FirstName = firstName,
            LastName = lastName,
            NationalId = nationalId,
            Email = email,
            Phone = phone,
            BirthDate = birthDate,
            CreatedDate = createdDate,
            ImportJobId = importJobId,
            SourceRecordNumber = sourceRecordNumber,
            ImportedAt = importedAt
        };
    }
}
