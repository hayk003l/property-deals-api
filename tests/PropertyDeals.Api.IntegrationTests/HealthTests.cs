using System.Net;
using PropertyDeals.Api.IntegrationTests.Infrastructure;
using PropertyDeals.API.Health;

namespace PropertyDeals.Api.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class HealthTests(ApiFactory factory)
{
    private readonly TestApi _api = new(factory);

    [Theory]
    [InlineData(HealthEndpoints.LivePath)]
    [InlineData(HealthEndpoints.ReadyPath)]
    public async Task HealthEndpoint_WithoutAToken_ReportsHealthy(string path)
    {
        var response = await _api.Anonymous().GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ApiEndpoint_WithoutAToken_IsStillUnauthorized()
    {
        var response = await _api.Anonymous().GetAsync("/api/v1/properties");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
