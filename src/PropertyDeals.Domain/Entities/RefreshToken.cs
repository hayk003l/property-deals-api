using PropertyDeals.Domain.Exceptions;

namespace PropertyDeals.Domain.Entities;

public class RefreshToken
{
    public const int TokenHashLength = 64;

    public int Id { get; private set; }
    public int UserId { get; private set; }
    public string TokenHash { get; private set; } = null!;
    public Guid FamilyId { get; private set; }
    public DateTime CreatedOnUtc { get; private set; }
    public DateTime ExpiresOnUtc { get; private set; }
    public DateTime? RevokedOnUtc { get; private set; }
    public string? ReplacedByTokenHash { get; private set; }

    private RefreshToken() { }

    public static RefreshToken Create(int userId, string tokenHash, Guid familyId, DateTime utcNow, TimeSpan lifetime)
    {
        Guard.EnsureUtc(utcNow);

        if (userId <= 0)
        {
            throw new DomainValidationException("User id must be positive.");
        }

        if (string.IsNullOrWhiteSpace(tokenHash) || tokenHash.Length != TokenHashLength)
        {
            throw new DomainValidationException($"Token hash must be {TokenHashLength} characters.");
        }

        if (familyId == Guid.Empty)
        {
            throw new DomainValidationException("Family id cannot be empty.");
        }


        if (lifetime <= TimeSpan.Zero)
        {
            throw new DomainValidationException("Lifetime must be positive.");
        }

        return new RefreshToken
        {
            UserId = userId,
            TokenHash = tokenHash,
            FamilyId = familyId,
            CreatedOnUtc = utcNow,
            ExpiresOnUtc = utcNow.Add(lifetime)
        };
    }

    public bool IsActive(DateTime utcNow) => RevokedOnUtc is null && utcNow < ExpiresOnUtc;

    public void Revoke(DateTime utcNow, string? replacedByTokenHash = null)
    {
        Guard.EnsureUtc(utcNow);

        if (RevokedOnUtc is not null)
        {
            return;
        }

        if (replacedByTokenHash is not null && replacedByTokenHash.Length != TokenHashLength)
        {
            throw new DomainValidationException($"Token hash must be {TokenHashLength} characters.");
        }

        RevokedOnUtc = utcNow;
        ReplacedByTokenHash = replacedByTokenHash;
    }
}
