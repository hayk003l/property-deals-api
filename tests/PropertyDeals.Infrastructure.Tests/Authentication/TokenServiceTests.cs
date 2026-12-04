using System.ComponentModel.DataAnnotations;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using PropertyDeals.Domain.Enums;
using PropertyDeals.Infrastructure.Authentication;

namespace PropertyDeals.Infrastructure.Tests.Authentication;

public class TokenServiceTests
{
    private const int UserId = 42;
    private const string Issuer = "property-deals-api";
    private const string Audience = "property-deals-clients";

    private static readonly string SigningKey = new('k', 88);
    private static readonly DateTime Now = new(2026, 1, 15, 10, 0, 0, DateTimeKind.Utc);

    private static JwtOptions Options(string? signingKey = null, int accessTokenMinutes = 15) => new()
    {
        Issuer = Issuer,
        Audience = Audience,
        SigningKey = signingKey ?? SigningKey,
        AccessTokenMinutes = accessTokenMinutes,
        RefreshTokenDays = 7
    };

    private static TokenService CreateService(JwtOptions? options = null) =>
        new(Microsoft.Extensions.Options.Options.Create(options ?? Options()), new FixedTimeProvider(Now));

    private static TokenValidationParameters ValidationParameters(string? signingKey = null, string issuer = Issuer) => new()
    {
        ValidIssuer = issuer,
        ValidAudience = Audience,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey ?? SigningKey)),
        ValidateLifetime = false
    };

    [Fact]
    public void CreateAccessToken_ContainsSubjectRoleAndTokenId()
    {
        var token = new JsonWebToken(CreateService().CreateAccessToken(UserId, RolesEnum.Agent).Token);

        Assert.Equal(UserId.ToString(), token.Subject);
        Assert.Equal(nameof(RolesEnum.Agent), token.GetClaim("role").Value);
        Assert.True(Guid.TryParse(token.Id, out _), "jti should be a GUID");
    }

    [Fact]
    public void CreateAccessToken_HasIssuerAudienceAndHmacSha256()
    {
        var token = new JsonWebToken(CreateService().CreateAccessToken(UserId, RolesEnum.Client).Token);

        Assert.Equal(Issuer, token.Issuer);
        Assert.Equal([Audience], token.Audiences);
        Assert.Equal(SecurityAlgorithms.HmacSha256, token.Alg);
    }

    [Fact]
    public void CreateAccessToken_EveryTokenHasItsOwnId()
    {
        var service = CreateService();

        var first = new JsonWebToken(service.CreateAccessToken(UserId, RolesEnum.Agent).Token);
        var second = new JsonWebToken(service.CreateAccessToken(UserId, RolesEnum.Agent).Token);

        Assert.NotEqual(first.Id, second.Id);
    }

    [Fact]
    public void CreateAccessToken_ExpiresAfterConfiguredMinutes()
    {
        var accessToken = CreateService().CreateAccessToken(UserId, RolesEnum.Agent);
        var token = new JsonWebToken(accessToken.Token);

        Assert.Equal(Now, token.IssuedAt);
        Assert.Equal(Now, token.ValidFrom);
        Assert.Equal(Now.AddMinutes(15), token.ValidTo);
        Assert.Equal(Now.AddMinutes(15), accessToken.ExpiresOnUtc);
    }

    [Fact]
    public void CreateAccessToken_UsesConfiguredLifetime()
    {
        var accessToken = CreateService(Options(accessTokenMinutes: 5)).CreateAccessToken(UserId, RolesEnum.Agent);

        Assert.Equal(Now.AddMinutes(5), new JsonWebToken(accessToken.Token).ValidTo);
        Assert.Equal(Now.AddMinutes(5), accessToken.ExpiresOnUtc);
    }

    [Fact]
    public void CreateAccessToken_ExpiresOnUtcIsUtc()
    {
        var accessToken = CreateService().CreateAccessToken(UserId, RolesEnum.Agent);

        Assert.Equal(DateTimeKind.Utc, accessToken.ExpiresOnUtc.Kind);
    }

    [Fact]
    public async Task CreateAccessToken_ValidatesWithTheSameKey()
    {
        var token = CreateService().CreateAccessToken(UserId, RolesEnum.Agent).Token;

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token, ValidationParameters());

        Assert.True(result.IsValid, result.Exception?.Message);
    }

    [Fact]
    public async Task CreateAccessToken_FailsValidationWithAnotherKey()
    {
        var token = CreateService().CreateAccessToken(UserId, RolesEnum.Agent).Token;

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token, ValidationParameters(signingKey: new string('x', 88)));

        Assert.False(result.IsValid);
        Assert.IsType<SecurityTokenSignatureKeyNotFoundException>(result.Exception, exactMatch: false);
    }

    [Fact]
    public async Task CreateAccessToken_FailsValidationForAnotherIssuer()
    {
        var token = CreateService().CreateAccessToken(UserId, RolesEnum.Agent).Token;

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token, ValidationParameters(issuer: "someone-else"));

        Assert.False(result.IsValid);
        Assert.IsType<SecurityTokenInvalidIssuerException>(result.Exception, exactMatch: false);
    }

    [Fact]
    public async Task CreateAccessToken_TamperedPayloadFailsValidation()
    {
        var token = CreateService().CreateAccessToken(UserId, RolesEnum.Client).Token;
        var parts = token.Split('.');
        var forgedPayload = Base64UrlEncoder.Encode(
            Base64UrlEncoder.Decode(parts[1]).Replace("\"Client\"", "\"Admin\""));
        var forged = $"{parts[0]}.{forgedPayload}.{parts[2]}";

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(forged, ValidationParameters());

        Assert.False(result.IsValid);
    }

    [Fact]
    public void GenerateRefreshToken_IsBase64UrlOf64Bytes()
    {
        var refreshToken = CreateService().GenerateRefreshToken();

        Assert.Equal(86, refreshToken.Length);
        Assert.Matches("^[A-Za-z0-9_-]+$", refreshToken);
    }

    [Fact]
    public void GenerateRefreshToken_IsDifferentEveryTime()
    {
        var service = CreateService();

        var tokens = Enumerable.Range(0, 100).Select(_ => service.GenerateRefreshToken()).ToHashSet();

        Assert.Equal(100, tokens.Count);
    }

    [Fact]
    public void HashRefreshToken_Is64LowercaseHexCharacters()
    {
        var service = CreateService();

        var hash = service.HashRefreshToken(service.GenerateRefreshToken());

        Assert.Equal(Domain.Entities.RefreshToken.TokenHashLength, hash.Length);
        Assert.Matches("^[0-9a-f]{64}$", hash);
    }

    [Fact]
    public void HashRefreshToken_SameInputGivesSameHash()
    {
        var service = CreateService();
        var refreshToken = service.GenerateRefreshToken();

        Assert.Equal(service.HashRefreshToken(refreshToken), service.HashRefreshToken(refreshToken));
    }

    [Fact]
    public void HashRefreshToken_DifferentInputsGiveDifferentHashes()
    {
        var service = CreateService();

        Assert.NotEqual(
            service.HashRefreshToken(service.GenerateRefreshToken()),
            service.HashRefreshToken(service.GenerateRefreshToken()));
    }

    [Fact]
    public void HashRefreshToken_KnownValue()
    {
        Assert.Equal(
            "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
            CreateService().HashRefreshToken("abc"));
    }

    [Fact]
    public void Options_Valid_PassValidation()
    {
        Assert.Empty(Validate(Options()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(63)]
    public void Options_SigningKeyTooShort_FailsValidation(int length)
    {
        var errors = Validate(Options(signingKey: new string('k', length)));

        Assert.Contains(errors, e => e.MemberNames.Contains(nameof(JwtOptions.SigningKey)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(61)]
    public void Options_AccessTokenMinutesOutOfRange_FailsValidation(int minutes)
    {
        var errors = Validate(Options(accessTokenMinutes: minutes));

        Assert.Contains(errors, e => e.MemberNames.Contains(nameof(JwtOptions.AccessTokenMinutes)));
    }

    [Fact]
    public void Options_MissingIssuer_FailsValidation()
    {
        var options = new JwtOptions { Issuer = null!, Audience = Audience, SigningKey = SigningKey };

        Assert.Contains(Validate(options), e => e.MemberNames.Contains(nameof(JwtOptions.Issuer)));
    }

    private static List<ValidationResult> Validate(JwtOptions options)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(options, new ValidationContext(options), results, validateAllProperties: true);
        return results;
    }

    private sealed class FixedTimeProvider(DateTime utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(utcNow, TimeSpan.Zero);
    }
}
