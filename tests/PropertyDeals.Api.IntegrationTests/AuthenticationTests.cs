using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using PropertyDeals.Api.IntegrationTests.Infrastructure;
using PropertyDeals.Domain.Enums;

namespace PropertyDeals.Api.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class AuthenticationTests(ApiFactory factory)
{
    private const string MeUrl = "/api/v1/me";

    private readonly TestApi _api = new(factory);

    private static async Task AssertUnauthorizedAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains(response.Headers.WwwAuthenticate, h => h.Scheme == "Bearer");
    }

    [Fact]
    public async Task ValidToken_IdentifiesTheUser()
    {
        var agent = await _api.CreateUserAsync(RolesEnum.Agent);

        var me = await _api.ClientFor(agent).GetFromJsonAsync<JsonElement>(MeUrl, TestApi.Json);

        Assert.Equal(agent.Id, me.GetProperty("userId").GetInt32());
        Assert.Equal(nameof(RolesEnum.Agent), me.GetProperty("role").GetString());
    }

    [Fact]
    public async Task NoToken_Returns401()
    {
        await AssertUnauthorizedAsync(await _api.Anonymous().GetAsync(MeUrl));
    }

    [Fact]
    public async Task GarbageToken_Returns401()
    {
        await AssertUnauthorizedAsync(await _api.ClientWithToken("not.a.jwt").GetAsync(MeUrl));
    }

    [Fact]
    public async Task TokenSignedWithAnotherKey_Returns401()
    {
        var agent = await _api.CreateUserAsync(RolesEnum.Agent);
        var token = _api.TokenWith(agent, signingKey: new string('x', 88));

        await AssertUnauthorizedAsync(await _api.ClientWithToken(token).GetAsync(MeUrl));
    }

    [Fact]
    public async Task ExpiredToken_Returns401()
    {
        var agent = await _api.CreateUserAsync(RolesEnum.Agent);
        var token = _api.TokenWith(agent, issuedAtUtc: DateTime.UtcNow.AddMinutes(-20));

        await AssertUnauthorizedAsync(await _api.ClientWithToken(token).GetAsync(MeUrl));
    }

    [Fact]
    public async Task TokenWithEditedRole_Returns401()
    {
        var client = await _api.CreateUserAsync(RolesEnum.Client);
        var parts = _api.TokenFor(client).Split('.');
        var payload = Encoding.UTF8.GetString(Base64UrlDecode(parts[1])).Replace("\"Client\"", "\"Admin\"");
        var forged = $"{parts[0]}.{Base64UrlEncode(Encoding.UTF8.GetBytes(payload))}.{parts[2]}";

        await AssertUnauthorizedAsync(await _api.ClientWithToken(forged).GetAsync(MeUrl));
    }

    [Fact]
    public async Task UnsignedToken_Returns401()
    {
        var client = await _api.CreateUserAsync(RolesEnum.Client);
        var parts = _api.TokenFor(client).Split('.');
        var header = Base64UrlEncode("""{"alg":"none","typ":"JWT"}"""u8.ToArray());

        await AssertUnauthorizedAsync(await _api.ClientWithToken($"{header}.{parts[1]}.").GetAsync(MeUrl));
    }

    [Fact]
    public async Task OldDevHeader_IsNotAccepted()
    {
        var anonymous = _api.Anonymous();
        anonymous.DefaultRequestHeaders.Add("X-User-Id", "1");

        await AssertUnauthorizedAsync(await anonymous.GetAsync(MeUrl));
    }

    [Fact]
    public async Task EveryProtectedEndpoint_RequiresAToken()
    {
        var anonymous = _api.Anonymous();

        foreach (var url in new[] { MeUrl, "/api/v1/properties", "/api/v1/properties/1", "/api/v1/deals", "/api/v1/deals/1", "/api/v1/deals/1/activity" })
        {
            await AssertUnauthorizedAsync(await anonymous.GetAsync(url));
        }
    }

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Base64UrlDecode(string text)
    {
        var base64 = text.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(base64.PadRight(base64.Length + (4 - base64.Length % 4) % 4, '='));
    }
}
