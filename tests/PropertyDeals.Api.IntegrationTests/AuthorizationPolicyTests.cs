using System.Net;
using System.Net.Http.Json;
using PropertyDeals.Api.IntegrationTests.Infrastructure;
using PropertyDeals.Domain.Enums;

namespace PropertyDeals.Api.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class AuthorizationPolicyTests(ApiFactory factory)
{
    private readonly TestApi _api = new(factory);

    [Fact]
    public async Task Client_CannotCreateAProperty()
    {
        var client = await _api.CreateUserAsync(RolesEnum.Client);

        var response = await _api.ClientFor(client).PostAsJsonAsync("/api/v1/properties", TestApi.NewProperty(), TestApi.Json);

        await TestApi.AssertProblemAsync(response, HttpStatusCode.Forbidden, "auth.forbidden");
    }

    [Theory]
    [InlineData(RolesEnum.Agent)]
    [InlineData(RolesEnum.Admin)]
    public async Task AgentAndAdmin_CanCreateAProperty(RolesEnum role)
    {
        var user = await _api.CreateUserAsync(role);

        var response = await _api.ClientFor(user).PostAsJsonAsync("/api/v1/properties", TestApi.NewProperty(), TestApi.Json);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(response.Headers.Location);
    }

    [Theory]
    [InlineData(RolesEnum.Client)]
    [InlineData(RolesEnum.Admin)]
    public async Task OnlyAgents_CanCreateADeal(RolesEnum role)
    {
        var agent = await _api.CreateUserAsync(RolesEnum.Agent);
        var propertyId = await _api.CreatePropertyAsync(agent);
        var user = await _api.CreateUserAsync(role);

        var response = await _api.ClientFor(user).PostAsJsonAsync("/api/v1/deals", new { propertyId }, TestApi.Json);

        await TestApi.AssertProblemAsync(response, HttpStatusCode.Forbidden, "auth.forbidden");
    }

    [Fact]
    public async Task Agent_CanCreateADeal()
    {
        var agent = await _api.CreateUserAsync(RolesEnum.Agent);

        var dealId = await _api.CreateDealAsync(agent);

        var deal = await _api.GetDealAsync(agent, dealId);
        var listingAgent = Assert.Single(deal.Participants);
        Assert.Equal((agent.Id, ParticipantRoleEnum.ListingAgent), (listingAgent.UserId, listingAgent.Role));
    }

    [Fact]
    public async Task AuthEndpoints_AreReachableWithoutAToken()
    {
        var response = await _api.Anonymous().PostAsJsonAsync("/api/v1/auth/login",
            new { email = "nobody@integration.test", password = "whatever-password" }, TestApi.Json);

        await TestApi.AssertProblemAsync(response, HttpStatusCode.Unauthorized, "auth.invalid_credentials");
    }
}
