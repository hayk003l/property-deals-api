using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using PropertyDeals.Application.Abstractions;
using PropertyDeals.Infrastructure.Authentication;

namespace PropertyDeals.Infrastructure.Tests.Authentication;

public class PasswordHasherTests
{
    private const string Password = "correct horse battery staple";

    private readonly PasswordHasher _hasher = new();

    [Fact]
    public void Hash_DoesNotContainThePassword()
    {
        var hash = _hasher.Hash(Password);

        Assert.False(string.IsNullOrWhiteSpace(hash));
        Assert.NotEqual(Password, hash);
        Assert.DoesNotContain(Password, hash);
    }

    [Fact]
    public void Hash_SamePasswordTwice_GivesDifferentHashes()
    {
        var first = _hasher.Hash(Password);
        var second = _hasher.Hash(Password);

        Assert.NotEqual(first, second);
    }

    [Fact]
    public void Verify_WithCorrectPassword_ReturnsSuccess()
    {
        var hash = _hasher.Hash(Password);

        Assert.Equal(PasswordVerification.Success, _hasher.Verify(hash, Password));
    }

    [Fact]
    public void Verify_BothHashesOfTheSamePassword_Succeed()
    {
        var first = _hasher.Hash(Password);
        var second = _hasher.Hash(Password);

        Assert.Equal(PasswordVerification.Success, _hasher.Verify(first, Password));
        Assert.Equal(PasswordVerification.Success, _hasher.Verify(second, Password));
    }

    [Theory]
    [InlineData("wrong password")]
    [InlineData("correct horse battery stapl")]
    [InlineData("Correct horse battery staple")]
    [InlineData("")]
    public void Verify_WithWrongPassword_ReturnsFailed(string password)
    {
        var hash = _hasher.Hash(Password);

        Assert.Equal(PasswordVerification.Failed, _hasher.Verify(hash, password));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-hash")]
    [InlineData("AQAAAAIAAYagAAAAE")]
    [InlineData("seed-placeholder-hash")]
    public void Verify_WithCorruptedHash_ReturnsFailedInsteadOfThrowing(string corruptedHash)
    {
        Assert.Equal(PasswordVerification.Failed, _hasher.Verify(corruptedHash, Password));
    }

    [Fact]
    public void Verify_WithHashInOlderFormat_ReturnsSuccessRehashNeeded()
    {
        var legacyHasher = new PasswordHasher<object>(Options.Create(new PasswordHasherOptions
        {
            CompatibilityMode = PasswordHasherCompatibilityMode.IdentityV2
        }));
        var legacyHash = legacyHasher.HashPassword(null!, Password);

        Assert.Equal(PasswordVerification.SuccessRehashNeeded, _hasher.Verify(legacyHash, Password));
    }

    [Fact]
    public void Verify_WithWrongPasswordAgainstOlderFormat_ReturnsFailed()
    {
        var legacyHasher = new PasswordHasher<object>(Options.Create(new PasswordHasherOptions
        {
            CompatibilityMode = PasswordHasherCompatibilityMode.IdentityV2
        }));
        var legacyHash = legacyHasher.HashPassword(null!, Password);

        Assert.Equal(PasswordVerification.Failed, _hasher.Verify(legacyHash, "wrong password"));
    }
}
