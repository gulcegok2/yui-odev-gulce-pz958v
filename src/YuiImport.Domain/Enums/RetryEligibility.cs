namespace YuiImport.Domain.Enums;

public enum RetryEligibility
{
    Allowed = 0,
    AlreadyQueued = 1,
    NotFailed = 2,
    NotRetryable = 3,
    AttemptsExhausted = 4
}
