namespace YuiImport.Domain.Entities;

public sealed class ImportError
{
    private ImportError()
    {
        ErrorCode = "";
        ErrorMessage = "";
    }

    public long Id { get; private set; }
    public Guid ImportJobId { get; private set; }
    public int? RecordNumber { get; private set; }
    public int? LineNumber { get; private set; }
    public string ErrorCode { get; private set; }
    public string? FieldName { get; private set; }
    public string ErrorMessage { get; private set; }
    public string? CustomerId { get; private set; }
    public string? NationalId { get; private set; }
    public string? DetailsJson { get; private set; }

    public static ImportError Create(
        Guid importJobId,
        int? recordNumber,
        int? lineNumber,
        string errorCode,
        string? fieldName,
        string errorMessage,
        string? customerId,
        string? nationalId,
        string? detailsJson)
    {
        if (string.IsNullOrWhiteSpace(errorCode))
            throw new ArgumentException("Error code is required.", nameof(errorCode));
        if (string.IsNullOrWhiteSpace(errorMessage))
            throw new ArgumentException("Error message is required.", nameof(errorMessage));

        return new ImportError
        {
            ImportJobId = importJobId,
            RecordNumber = recordNumber,
            LineNumber = lineNumber,
            ErrorCode = errorCode,
            FieldName = fieldName,
            ErrorMessage = errorMessage.Length <= 2000 ? errorMessage : errorMessage[..2000],
            CustomerId = customerId,
            NationalId = nationalId,
            DetailsJson = detailsJson
        };
    }
}
