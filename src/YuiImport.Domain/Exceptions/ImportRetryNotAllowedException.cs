using YuiImport.Domain.Enums;

namespace YuiImport.Domain.Exceptions;

public sealed class ImportRetryNotAllowedException : DomainException
{
    public ImportRetryNotAllowedException(RetryEligibility eligibility)
        : base($"Import retry is not allowed: {eligibility}.")
    {
        Eligibility = eligibility;
    }

    public RetryEligibility Eligibility { get; }
}
