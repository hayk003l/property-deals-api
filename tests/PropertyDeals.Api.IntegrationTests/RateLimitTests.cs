using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using PropertyDeals.API.Authorization;
using PropertyDeals.Api.IntegrationTests.Infrastructure;
using PropertyDeals.Domain.Enums;

namespace PropertyDeals.Api.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class RateLimitTests(ApiFactory factory)
{
    [Fact]
    public async Task AuthEndpoints_AreLimitedPerClient()
    {
        await using var limited = factory.WithWebHostBuilder(b => b.UseSetting(AuthRateLimiting.PermitLimitKey, "3"));
        var api = new TestApi(limited);
        var anonymous = api.Anonymous();
        var body = new { email = "nobody@integration.test", password = "Wrong-Password-1" };

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/api/v1/auth/login", body, TestApi.Json)).StatusCode);
        }

        var rejected = await anonymous.PostAsJsonAsync("/api/v1/auth/login", body, TestApi.Json);
        await TestApi.AssertProblemAsync(rejected, HttpStatusCode.TooManyRequests, "auth.too_many_requests");
        Assert.NotNull(rejected.Headers.RetryAfter);

        var refresh = await anonymous.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = "made-up" }, TestApi.Json);
        Assert.Equal(HttpStatusCode.TooManyRequests, refresh.StatusCode);

        var agent = await api.CreateUserAsync(RolesEnum.Agent);
        Assert.Equal(HttpStatusCode.OK, (await api.ClientFor(agent).GetAsync("/api/v1/me")).StatusCode);
    }
}
