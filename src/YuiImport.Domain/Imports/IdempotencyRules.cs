namespace YuiImport.Domain.Imports;

public enum IdempotencyDecision
{
    StartNew = 0,
    ReturnExisting = 1,
    Conflict = 2
}

public static class IdempotencyRules
{
    public static IdempotencyDecision Evaluate(string? existingHash, string incomingHash)
    {
        if (string.IsNullOrWhiteSpace(incomingHash) || incomingHash.Length != 64)
            throw new ArgumentException("Incoming hash must be a SHA-256 hex string.", nameof(incomingHash));
        if (existingHash is null)
            return IdempotencyDecision.StartNew;
        return string.Equals(existingHash, incomingHash, StringComparison.OrdinalIgnoreCase)
            ? IdempotencyDecision.ReturnExisting
            : IdempotencyDecision.Conflict;
    }
}
