namespace ExpenseTracker.Domain.Common;

public sealed record OwnerKey
{
    private OwnerKey(string issuer, string subject)
    {
        Issuer = issuer;
        Subject = subject;
    }

    public string Issuer { get; }
    public string Subject { get; }

    public static OwnerKey Create(string issuer, string subject)
    {
        if (string.IsNullOrWhiteSpace(issuer) || string.IsNullOrWhiteSpace(subject))
            throw new DomainValidationException("identity", "An issuer and subject are required.");
        // Preserve the exact validated claims: normalization would change ownership.
        return new OwnerKey(issuer, subject);
    }
}
