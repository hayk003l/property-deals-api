using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PropertyDeals.Application.Abstractions;
using PropertyDeals.Application.Auth;
using PropertyDeals.Application.Auth.Commands.Login;
using PropertyDeals.Application.Auth.Commands.Logout;
using PropertyDeals.Application.Auth.Commands.Refresh;
using PropertyDeals.Application.Auth.Commands.Register;
using PropertyDeals.Application.Common.Exceptions;
using PropertyDeals.Domain.Enums;
using PropertyDeals.Domain.ValueObjects;

namespace PropertyDeals.Application.Tests.Auth;

public sealed class AuthHandlerTests : IDisposable
{
    private const string AgentEmail = "agent@example.com";

    private readonly AuthTestContext _ctx = new();

    public void Dispose() => _ctx.Dispose();

    private Task<AuthResponse> LoginAsync(string email = AgentEmail, string password = AuthTestContext.Password) =>
        new LoginHandler(_ctx.NewDbContext(), _ctx.TokenService, _ctx.PasswordHasher, _ctx.Clock)
            .Handle(new LoginCommand(email, password), CancellationToken.None);

    private Task<AuthResponse> RegisterAsync(string email, string password = "ClientPass123") =>
        new RegisterHandler(_ctx.NewDbContext(), _ctx.TokenService, _ctx.PasswordHasher, _ctx.Clock)
            .Handle(new RegisterCommand(email, password), CancellationToken.None);

    private Task<AuthResponse> RefreshAsync(string refreshToken) =>
        new RefreshTokenHandler(_ctx.NewDbContext(), _ctx.TokenService, _ctx.Clock, NullLogger<RefreshTokenHandler>.Instance)
            .Handle(new RefreshTokenCommand(refreshToken), CancellationToken.None);

    private Task LogoutAsync(string refreshToken) =>
        new LogoutHandler(_ctx.NewDbContext(), _ctx.TokenService, _ctx.Clock)
            .Handle(new LogoutCommand(refreshToken), CancellationToken.None);

    private async Task<Domain.Entities.RefreshToken> StoredAsync(string refreshToken)
    {
        var hash = _ctx.TokenService.HashRefreshToken(refreshToken);
        return await _ctx.NewDbContext().RefreshTokens.AsNoTracking().SingleAsync(t => t.TokenHash == hash);
    }

    [Fact]
    public async Task Login_WithCorrectPassword_ReturnsTokensForThatUser()
    {
        var user = await _ctx.AddUserAsync(AgentEmail);

        var response = await LoginAsync();

        var token = AuthTestContext.Read(response.AccessToken);
        Assert.Equal(user.Id.ToString(), token.Subject);
        Assert.Equal(nameof(RolesEnum.Agent), token.GetClaim("role").Value);
        Assert.Equal(AuthTestContext.Start.AddMinutes(15), response.AccessTokenExpiresOnUtc);
        Assert.Equal(AuthTestContext.Start.AddDays(7), response.RefreshTokenExpiresOnUtc);
    }

    [Fact]
    public async Task Login_StoresOnlyTheHashOfTheRefreshToken()
    {
        await _ctx.AddUserAsync(AgentEmail);

        var response = await LoginAsync();

        var rows = await _ctx.NewDbContext().RefreshTokens.AsNoTracking().ToListAsync();
        var row = Assert.Single(rows);
        Assert.Equal(_ctx.TokenService.HashRefreshToken(response.RefreshToken), row.TokenHash);
        Assert.NotEqual(response.RefreshToken, row.TokenHash);
    }

    [Fact]
    public async Task Login_EmailIsCaseInsensitive()
    {
        await _ctx.AddUserAsync(AgentEmail);

        var response = await LoginAsync(email: "  AGENT@Example.com ");

        Assert.False(string.IsNullOrEmpty(response.AccessToken));
    }

    [Fact]
    public async Task Login_WrongPassword_ThrowsInvalidCredentials()
    {
        await _ctx.AddUserAsync(AgentEmail);

        var ex = await Assert.ThrowsAsync<UnauthorizedException>(() => LoginAsync(password: "WrongPassword1"));

        Assert.Equal("auth.invalid_credentials", ex.Code);
    }

    [Fact]
    public async Task Login_UnknownEmailAndWrongPassword_FailIdentically()
    {
        await _ctx.AddUserAsync(AgentEmail);

        var wrongPassword = await Assert.ThrowsAsync<UnauthorizedException>(() => LoginAsync(password: "WrongPassword1"));
        var unknownEmail = await Assert.ThrowsAsync<UnauthorizedException>(() => LoginAsync(email: "nobody@example.com"));

        Assert.Equal(wrongPassword.Code, unknownEmail.Code);
        Assert.Equal(wrongPassword.Message, unknownEmail.Message);
    }

    [Fact]
    public async Task Login_FailedAttempt_IssuesNoRefreshToken()
    {
        await _ctx.AddUserAsync(AgentEmail);

        await Assert.ThrowsAsync<UnauthorizedException>(() => LoginAsync(password: "WrongPassword1"));

        Assert.Empty(await _ctx.NewDbContext().RefreshTokens.ToListAsync());
    }

    [Fact]
    public async Task Login_WithHashInOlderFormat_UpgradesTheStoredHash()
    {
        var legacyHash = AuthTestContext.LegacyHash(AuthTestContext.Password);
        var user = await _ctx.AddUserAsync(AgentEmail, passwordHash: legacyHash);

        await LoginAsync();

        var stored = await _ctx.NewDbContext().Users.AsNoTracking().SingleAsync(u => u.Id == user.Id);
        Assert.NotEqual(legacyHash, stored.PasswordHash);
        Assert.Equal(PasswordVerification.Success, _ctx.PasswordHasher.Verify(stored.PasswordHash, AuthTestContext.Password));
    }

    [Fact]
    public async Task Login_Twice_StartsTwoSeparateFamilies()
    {
        await _ctx.AddUserAsync(AgentEmail);

        var first = await StoredAsync((await LoginAsync()).RefreshToken);
        var second = await StoredAsync((await LoginAsync()).RefreshToken);

        Assert.NotEqual(first.FamilyId, second.FamilyId);
    }

    [Fact]
    public async Task Register_CreatesClientWithHashedPassword()
    {
        var response = await RegisterAsync("new@example.com");

        var user = await _ctx.NewDbContext().Users.AsNoTracking().SingleAsync(u => u.Email == Email.Create("new@example.com"));
        Assert.Equal(RolesEnum.Client, user.Role);
        Assert.NotEqual("ClientPass123", user.PasswordHash);
        Assert.Equal(PasswordVerification.Success, _ctx.PasswordHasher.Verify(user.PasswordHash, "ClientPass123"));
        Assert.Equal(nameof(RolesEnum.Client), AuthTestContext.Read(response.AccessToken).GetClaim("role").Value);
        Assert.Equal(user.Id.ToString(), AuthTestContext.Read(response.AccessToken).Subject);
    }

    [Fact]
    public async Task Register_ReturnsUsableRefreshToken()
    {
        var response = await RegisterAsync("new@example.com");

        var refreshed = await RefreshAsync(response.RefreshToken);

        Assert.False(string.IsNullOrEmpty(refreshed.AccessToken));
    }

    [Fact]
    public async Task Register_ExistingEmailInDifferentCase_ThrowsConflict()
    {
        await _ctx.AddUserAsync(AgentEmail);

        var ex = await Assert.ThrowsAsync<ConflictException>(() => RegisterAsync("Agent@Example.COM"));

        Assert.Equal("user.email_taken", ex.Code);
    }

    [Fact]
    public async Task Refresh_RotatesTheToken()
    {
        await _ctx.AddUserAsync(AgentEmail);
        var login = await LoginAsync();
        _ctx.Clock.Advance(TimeSpan.FromMinutes(20));

        var refreshed = await RefreshAsync(login.RefreshToken);

        var oldRow = await StoredAsync(login.RefreshToken);
        var newRow = await StoredAsync(refreshed.RefreshToken);
        Assert.NotEqual(login.RefreshToken, refreshed.RefreshToken);
        Assert.Equal(AuthTestContext.Start.AddMinutes(20), oldRow.RevokedOnUtc);
        Assert.Equal(newRow.TokenHash, oldRow.ReplacedByTokenHash);
        Assert.Equal(oldRow.FamilyId, newRow.FamilyId);
        Assert.Null(newRow.RevokedOnUtc);
    }

    [Fact]
    public async Task Refresh_IssuesTokensForTheTokenOwnerOnly()
    {
        var owner = await _ctx.AddUserAsync("owner@example.com", RolesEnum.Client);
        await _ctx.AddUserAsync("admin@example.com", RolesEnum.Admin);
        var login = await LoginAsync("owner@example.com");

        var refreshed = await RefreshAsync(login.RefreshToken);

        var token = AuthTestContext.Read(refreshed.AccessToken);
        Assert.Equal(owner.Id.ToString(), token.Subject);
        Assert.Equal(nameof(RolesEnum.Client), token.GetClaim("role").Value);
    }

    [Fact]
    public void RefreshCommand_HasNoUserIdToSpoof()
    {
        var properties = typeof(RefreshTokenCommand).GetProperties().Select(p => p.Name);

        Assert.Equal([nameof(RefreshTokenCommand.RefreshToken)], properties);
    }

    [Fact]
    public async Task Refresh_PicksUpRoleChange()
    {
        var user = await _ctx.AddUserAsync(AgentEmail, RolesEnum.Client);
        var login = await LoginAsync();

        await using (var db = _ctx.NewDbContext())
        {
            var tracked = await db.Users.SingleAsync(u => u.Id == user.Id);
            tracked.ChangeRole(RolesEnum.Agent, user.Id, AuthTestContext.Start);
            tracked.ClearDomainEvents();
            await db.SaveChangesAsync();
        }

        var refreshed = await RefreshAsync(login.RefreshToken);

        Assert.Equal(nameof(RolesEnum.Agent), AuthTestContext.Read(refreshed.AccessToken).GetClaim("role").Value);
    }

    [Fact]
    public async Task Refresh_ReusingARevokedToken_RevokesTheWholeFamily()
    {
        await _ctx.AddUserAsync(AgentEmail);
        var login = await LoginAsync();
        var refreshed = await RefreshAsync(login.RefreshToken);

        var ex = await Assert.ThrowsAsync<UnauthorizedException>(() => RefreshAsync(login.RefreshToken));

        Assert.Equal("auth.invalid_refresh_token", ex.Code);
        Assert.NotNull((await StoredAsync(refreshed.RefreshToken)).RevokedOnUtc);
        await Assert.ThrowsAsync<UnauthorizedException>(() => RefreshAsync(refreshed.RefreshToken));
    }

    [Fact]
    public async Task Refresh_ReuseDoesNotTouchOtherFamilies()
    {
        await _ctx.AddUserAsync(AgentEmail);
        var phone = await LoginAsync();
        var laptop = await LoginAsync();
        await RefreshAsync(phone.RefreshToken);

        await Assert.ThrowsAsync<UnauthorizedException>(() => RefreshAsync(phone.RefreshToken));

        Assert.Null((await StoredAsync(laptop.RefreshToken)).RevokedOnUtc);
        Assert.False(string.IsNullOrEmpty((await RefreshAsync(laptop.RefreshToken)).AccessToken));
    }

    [Fact]
    public async Task Refresh_ExpiredToken_ThrowsInvalidRefreshToken()
    {
        await _ctx.AddUserAsync(AgentEmail);
        var login = await LoginAsync();
        _ctx.Clock.Advance(TimeSpan.FromDays(7));

        var ex = await Assert.ThrowsAsync<UnauthorizedException>(() => RefreshAsync(login.RefreshToken));

        Assert.Equal("auth.invalid_refresh_token", ex.Code);
    }

    [Fact]
    public async Task Refresh_UnknownToken_ThrowsInvalidRefreshToken()
    {
        var ex = await Assert.ThrowsAsync<UnauthorizedException>(() => RefreshAsync("made-up-token"));

        Assert.Equal("auth.invalid_refresh_token", ex.Code);
    }

    [Fact]
    public async Task Refresh_AllFailures_ShareOneCodeAndMessage()
    {
        await _ctx.AddUserAsync(AgentEmail);
        var login = await LoginAsync();
        await RefreshAsync(login.RefreshToken);
        var expiring = await LoginAsync();

        var unknown = await Assert.ThrowsAsync<UnauthorizedException>(() => RefreshAsync("made-up-token"));
        var reused = await Assert.ThrowsAsync<UnauthorizedException>(() => RefreshAsync(login.RefreshToken));
        _ctx.Clock.Advance(TimeSpan.FromDays(8));
        var expired = await Assert.ThrowsAsync<UnauthorizedException>(() => RefreshAsync(expiring.RefreshToken));

        Assert.All([reused, expired], e =>
        {
            Assert.Equal(unknown.Code, e.Code);
            Assert.Equal(unknown.Message, e.Message);
        });
    }

    [Fact]
    public async Task Logout_RevokesTheSession()
    {
        await _ctx.AddUserAsync(AgentEmail);
        var login = await LoginAsync();

        await LogoutAsync(login.RefreshToken);

        Assert.NotNull((await StoredAsync(login.RefreshToken)).RevokedOnUtc);
        await Assert.ThrowsAsync<UnauthorizedException>(() => RefreshAsync(login.RefreshToken));
    }

    [Fact]
    public async Task Logout_WithOlderTokenOfTheFamily_RevokesTheCurrentOne()
    {
        await _ctx.AddUserAsync(AgentEmail);
        var login = await LoginAsync();
        var refreshed = await RefreshAsync(login.RefreshToken);

        await LogoutAsync(login.RefreshToken);

        Assert.NotNull((await StoredAsync(refreshed.RefreshToken)).RevokedOnUtc);
    }

    [Fact]
    public async Task Logout_KeepsOtherSessions()
    {
        await _ctx.AddUserAsync(AgentEmail);
        var phone = await LoginAsync();
        var laptop = await LoginAsync();

        await LogoutAsync(phone.RefreshToken);

        Assert.Null((await StoredAsync(laptop.RefreshToken)).RevokedOnUtc);
    }

    [Fact]
    public async Task Logout_UnknownToken_DoesNotThrow()
    {
        await LogoutAsync("made-up-token");
    }

    [Fact]
    public async Task Logout_Twice_DoesNotThrow()
    {
        await _ctx.AddUserAsync(AgentEmail);
        var login = await LoginAsync();

        await LogoutAsync(login.RefreshToken);
        await LogoutAsync(login.RefreshToken);
    }
}
