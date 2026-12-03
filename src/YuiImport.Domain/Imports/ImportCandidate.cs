namespace YuiImport.Domain.Imports;

public sealed record ImportCandidate(
    int RecordNumber,
    string CustomerId,
    string FirstName,
    string LastName,
    string NationalId,
    string Email,
    string Phone,
    DateOnly BirthDate,
    DateTimeOffset CreatedDate);
