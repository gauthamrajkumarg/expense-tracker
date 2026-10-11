using ExpenseTracker.Application.Identity;
using ExpenseTracker.Domain.Common;
using MongoDB.Bson.Serialization.Attributes;

namespace ExpenseTracker.Infrastructure.Persistence.Ledger;

public sealed class LedgerOwnerDocument
{
    [BsonElement("issuer")]
    public required string Issuer { get; init; }
    [BsonElement("subject")]
    public required string Subject { get; init; }

    public static LedgerOwnerDocument FromDomain(OwnerKey owner) => new() { Issuer = owner.Issuer, Subject = owner.Subject };
    public static LedgerOwnerDocument FromIdentity(UserIdentity owner) => FromDomain(OwnerKey.Create(owner.Issuer, owner.Subject));
    public OwnerKey ToDomain() => OwnerKey.Create(Issuer, Subject);
}
