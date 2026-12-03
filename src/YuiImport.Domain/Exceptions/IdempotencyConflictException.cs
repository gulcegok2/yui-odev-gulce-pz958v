namespace YuiImport.Domain.Exceptions;

public sealed class IdempotencyConflictException : DomainException
{
    public IdempotencyConflictException()
        : base("The idempotency key was already used with different file content.")
    {
    }
}
