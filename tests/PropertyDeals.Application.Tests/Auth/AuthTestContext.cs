using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using PropertyDeals.Domain.Entities;
using PropertyDeals.Domain.Enums;
using PropertyDeals.Domain.ValueObjects;
using PropertyDeals.Infrastructure.Authentication;
using PropertyDeals.Infrastructure.Persistence;

namespace PropertyDeals.Application.Tests.Auth;

internal sealed class AuthTestContext : IDisposable
{
    public const string Password = "Password123!";

    public static readonly DateTime Start = new(2026, 1, 15, 10, 0, 0, DateTimeKind.Utc);

    private readonly string _databaseName = Guid.NewGuid().ToString();

    public AuthTestContext()
    {
        Db = NewDbContext();
        Clock = new MutableTimeProvider(Start);
        PasswordHasher = new PasswordHasher();
        TokenService = new TokenService(Options.Create(new JwtOptions
        {
            Issuer = "property-deals-api",
            Audience = "property-deals-clients",
            SigningKey = new string('k', 88),
            AccessTokenMinutes = 15,
            RefreshTokenDays = 7
        }), Clock);
    }

    public AppDbContext Db { get; }
    public MutableTimeProvider Clock { get; }
    public PasswordHasher PasswordHasher { get; }
    public TokenService TokenService { get; }

    public AppDbContext NewDbContext() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(_databaseName)
        .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
        .Options);

    public async Task<User> AddUserAsync(string email, RolesEnum role = RolesEnum.Agent, string? passwordHash = null)
    {
        var user = User.Create(Email.Create(email), passwordHash ?? PasswordHasher.Hash(Password), role, Start);
        user.ClearDomainEvents();
        Db.Users.Add(user);
        await Db.SaveChangesAsync();
        return user;
    }

    public static string LegacyHash(string password) =>
        new PasswordHasher<object>(Options.Create(new PasswordHasherOptions
        {
            CompatibilityMode = PasswordHasherCompatibilityMode.IdentityV2
        })).HashPassword(null!, password);

    public static JsonWebToken Read(string accessToken) => new(accessToken);

    public void Dispose() => Db.Dispose();
}

internal sealed class MutableTimeProvider(DateTime utcNow) : TimeProvider
{
    private DateTime _utcNow = utcNow;

    public void Advance(TimeSpan by) => _utcNow += by;

    public override DateTimeOffset GetUtcNow() => new(_utcNow, TimeSpan.Zero);
}
