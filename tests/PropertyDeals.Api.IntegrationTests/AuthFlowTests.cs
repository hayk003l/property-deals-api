using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using PropertyDeals.Api.IntegrationTests.Infrastructure;
using PropertyDeals.Application.Auth;
using PropertyDeals.Domain.Enums;

namespace PropertyDeals.Api.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class AuthFlowTests(ApiFactory factory)
{
    private readonly TestApi _api = new(factory);

    private Task<HttpResponseMessage> PostAsync(string action, object body) =>
        _api.Anonymous().PostAsJsonAsync($"/api/v1/auth/{action}", body, TestApi.Json);

    private async Task<AuthResponse> LoginAsync(TestUser user)
    {
        var response = await PostAsync("login", new { email = user.Email, password = TestApi.Password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AuthResponse>(TestApi.Json))!;
    }

    private async Task<JsonElement> MeAsync(string accessToken) =>
        await _api.ClientWithToken(accessToken).GetFromJsonAsync<JsonElement>("/api/v1/me", TestApi.Json);

    [Fact]
    public async Task Login_ReturnsTokensThatWork()
    {
        var agent = await _api.CreateUserAsync(RolesEnum.Agent);

        var tokens = await LoginAsync(agent);

        Assert.Equal(agent.Id, (await MeAsync(tokens.AccessToken)).GetProperty("userId").GetInt32());
        Assert.InRange(tokens.AccessTokenExpiresOnUtc, DateTime.UtcNow.AddMinutes(14), DateTime.UtcNow.AddMinutes(16));
        Assert.InRange(tokens.RefreshTokenExpiresOnUtc, DateTime.UtcNow.AddDays(6.9), DateTime.UtcNow.AddDays(7.1));
    }

    [Fact]
    public async Task Login_WrongPasswordAndUnknownEmail_LookTheSame()
    {
        var agent = await _api.CreateUserAsync(RolesEnum.Agent);

        var wrongPassword = await PostAsync("login", new { email = agent.Email, password = "Wrong-Password-1" });
        var unknownEmail = await PostAsync("login", new { email = "nobody@integration.test", password = TestApi.Password });

        await TestApi.AssertProblemAsync(wrongPassword, HttpStatusCode.Unauthorized, "auth.invalid_credentials");
        await TestApi.AssertProblemAsync(unknownEmail, HttpStatusCode.Unauthorized, "auth.invalid_credentials");
    }

    [Fact]
    public async Task Register_CreatesAClientEvenIfARoleIsSent()
    {
        var email = $"register-{Guid.NewGuid():N}@integration.test";

        var response = await PostAsync("register", new { email, password = "Register-Pass-1", role = "Admin" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var tokens = (await response.Content.ReadFromJsonAsync<AuthResponse>(TestApi.Json))!;
        Assert.Equal(nameof(RolesEnum.Client), (await MeAsync(tokens.AccessToken)).GetProperty("role").GetString());
    }

    [Fact]
    public async Task Register_ExistingEmail_Returns409()
    {
        var agent = await _api.CreateUserAsync(RolesEnum.Agent);

        var response = await PostAsync("register", new { email = agent.Email.ToUpperInvariant(), password = "Register-Pass-1" });

        await TestApi.AssertProblemAsync(response, HttpStatusCode.Conflict, "user.email_taken");
    }

    [Fact]
    public async Task Refresh_RotatesAndDetectsReuse()
    {
        var agent = await _api.CreateUserAsync(RolesEnum.Agent);
        var login = await LoginAsync(agent);

        var refreshResponse = await PostAsync("refresh", new { refreshToken = login.RefreshToken });
        Assert.Equal(HttpStatusCode.OK, refreshResponse.StatusCode);
        var refreshed = (await refreshResponse.Content.ReadFromJsonAsync<AuthResponse>(TestApi.Json))!;
        Assert.NotEqual(login.RefreshToken, refreshed.RefreshToken);
        Assert.Equal(agent.Id, (await MeAsync(refreshed.AccessToken)).GetProperty("userId").GetInt32());

        await TestApi.AssertProblemAsync(await PostAsync("refresh", new { refreshToken = login.RefreshToken }),
            HttpStatusCode.Unauthorized, "auth.invalid_refresh_token");
        await TestApi.AssertProblemAsync(await PostAsync("refresh", new { refreshToken = refreshed.RefreshToken }),
            HttpStatusCode.Unauthorized, "auth.invalid_refresh_token");
    }

    [Fact]
    public async Task Refresh_SameTokenInParallel_SucceedsOnlyOnce()
    {
        var agent = await _api.CreateUserAsync(RolesEnum.Agent);
        var login = await LoginAsync(agent);

        var responses = await Task.WhenAll(Enumerable.Range(0, 5)
            .Select(_ => PostAsync("refresh", new { refreshToken = login.RefreshToken })));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.OK),
            r => Assert.Contains(r.StatusCode, new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Conflict }));
    }

    [Fact]
    public async Task Logout_EndsTheSession()
    {
        var agent = await _api.CreateUserAsync(RolesEnum.Agent);
        var login = await LoginAsync(agent);

        Assert.Equal(HttpStatusCode.NoContent, (await PostAsync("logout", new { refreshToken = login.RefreshToken })).StatusCode);

        await TestApi.AssertProblemAsync(await PostAsync("refresh", new { refreshToken = login.RefreshToken }),
            HttpStatusCode.Unauthorized, "auth.invalid_refresh_token");
        Assert.Equal(HttpStatusCode.NoContent, (await PostAsync("logout", new { refreshToken = login.RefreshToken })).StatusCode);
    }
}
