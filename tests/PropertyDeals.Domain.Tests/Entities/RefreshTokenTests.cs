using PropertyDeals.Domain.Entities;
using PropertyDeals.Domain.Exceptions;
using static PropertyDeals.Domain.Tests.TestData;

namespace PropertyDeals.Domain.Tests.Entities;

public class RefreshTokenTests
{
    private const int UserId = ListingAgentId;

    private static readonly string Hash = new('a', 64);
    private static readonly string OtherHash = new('b', 64);
    private static readonly Guid FamilyId = Guid.Parse("8f0c6a8e-3a3b-4c0f-9f0e-2b7d6c1e5a10");
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    private static RefreshToken NewToken() => RefreshToken.Create(UserId, Hash, FamilyId, Now, Lifetime);

    [Fact]
    public void Create_WithValidInput_SetsAllProperties()
    {
        var token = NewToken();

        Assert.Equal(UserId, token.UserId);
        Assert.Equal(Hash, token.TokenHash);
        Assert.Equal(FamilyId, token.FamilyId);
        Assert.Equal(Now, token.CreatedOnUtc);
        Assert.Equal(Now + Lifetime, token.ExpiresOnUtc);
        Assert.Null(token.RevokedOnUtc);
        Assert.Null(token.ReplacedByTokenHash);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Create_WithNonPositiveUserId_ThrowsDomainValidationException(int userId)
    {
        Assert.Throws<DomainValidationException>(
            () => RefreshToken.Create(userId, Hash, FamilyId, Now, Lifetime));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_WithMissingHash_ThrowsDomainValidationException(string? tokenHash)
    {
        Assert.Throws<DomainValidationException>(
            () => RefreshToken.Create(UserId, tokenHash!, FamilyId, Now, Lifetime));
    }

    [Theory]
    [InlineData(63)]
    [InlineData(65)]
    public void Create_WithHashOfWrongLength_ThrowsDomainValidationException(int length)
    {
        Assert.Throws<DomainValidationException>(
            () => RefreshToken.Create(UserId, new string('a', length), FamilyId, Now, Lifetime));
    }

    [Fact]
    public void Create_WithEmptyFamilyId_ThrowsDomainValidationException()
    {
        Assert.Throws<DomainValidationException>(
            () => RefreshToken.Create(UserId, Hash, Guid.Empty, Now, Lifetime));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Create_WithNonPositiveLifetime_ThrowsDomainValidationException(int seconds)
    {
        Assert.Throws<DomainValidationException>(
            () => RefreshToken.Create(UserId, Hash, FamilyId, Now, TimeSpan.FromSeconds(seconds)));
    }

    [Theory]
    [InlineData(DateTimeKind.Local)]
    [InlineData(DateTimeKind.Unspecified)]
    public void Create_WithNonUtcTime_ThrowsArgumentException(DateTimeKind kind)
    {
        Assert.Throws<ArgumentException>(
            () => RefreshToken.Create(UserId, Hash, FamilyId, NowAs(kind), Lifetime));
    }

    [Fact]
    public void IsActive_BeforeExpiry_ReturnsTrue()
    {
        var token = NewToken();

        Assert.True(token.IsActive(Now));
        Assert.True(token.IsActive(Now + Lifetime - TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void IsActive_AtExpiry_ReturnsFalse()
    {
        var token = NewToken();

        Assert.False(token.IsActive(Now + Lifetime));
    }

    [Fact]
    public void IsActive_AfterExpiry_ReturnsFalse()
    {
        var token = NewToken();

        Assert.False(token.IsActive(Now + Lifetime + TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void IsActive_WhenRevoked_ReturnsFalse()
    {
        var token = NewToken();

        token.Revoke(Now);

        Assert.False(token.IsActive(Now));
    }

    [Fact]
    public void Revoke_SetsRevokedOnUtc()
    {
        var token = NewToken();
        var revokedAt = Now.AddHours(1);

        token.Revoke(revokedAt);

        Assert.Equal(revokedAt, token.RevokedOnUtc);
        Assert.Null(token.ReplacedByTokenHash);
    }

    [Fact]
    public void Revoke_WithReplacement_StoresReplacementHash()
    {
        var token = NewToken();

        token.Revoke(Now, OtherHash);

        Assert.Equal(OtherHash, token.ReplacedByTokenHash);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    public void Revoke_WithReplacementHashOfWrongLength_ThrowsDomainValidationException(string replacedBy)
    {
        var token = NewToken();

        Assert.Throws<DomainValidationException>(() => token.Revoke(Now, replacedBy));
        Assert.Null(token.RevokedOnUtc);
    }

    [Fact]
    public void Revoke_Twice_KeepsFirstRevocation()
    {
        var token = NewToken();
        var firstRevocation = Now.AddHours(1);

        token.Revoke(firstRevocation, OtherHash);
        token.Revoke(Now.AddHours(2), new string('c', 64));

        Assert.Equal(firstRevocation, token.RevokedOnUtc);
        Assert.Equal(OtherHash, token.ReplacedByTokenHash);
    }

    [Theory]
    [InlineData(DateTimeKind.Local)]
    [InlineData(DateTimeKind.Unspecified)]
    public void Revoke_WithNonUtcTime_ThrowsArgumentException(DateTimeKind kind)
    {
        var token = NewToken();

        Assert.Throws<ArgumentException>(() => token.Revoke(NowAs(kind)));
    }

    [Theory]
    [InlineData(DateTimeKind.Local)]
    [InlineData(DateTimeKind.Unspecified)]
    public void Revoke_AlreadyRevokedWithNonUtcTime_StillThrowsArgumentException(DateTimeKind kind)
    {
        var token = NewToken();
        token.Revoke(Now);

        Assert.Throws<ArgumentException>(() => token.Revoke(NowAs(kind)));
    }
}
