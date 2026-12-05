using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using PropertyDeals.Api.IntegrationTests.Infrastructure;
using PropertyDeals.Domain.Enums;

namespace PropertyDeals.Api.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class DealAccessTests(ApiFactory factory)
{
    private readonly TestApi _api = new(factory);

    private async Task<(TestUser Agent, TestUser Buyer, int DealId)> DealWithBuyerAsync()
    {
        var agent = await _api.CreateUserAsync(RolesEnum.Agent);
        var buyer = await _api.CreateUserAsync(RolesEnum.Client);
        var dealId = await _api.CreateDealAsync(agent);
        await _api.AddParticipantAsync(agent, dealId, buyer, ParticipantRoleEnum.Buyer);
        return (agent, buyer, dealId);
    }

    private static IEnumerable<Func<HttpClient, Task<HttpResponseMessage>>> EveryDealEndpoint(int dealId, int removableUserId, int addableUserId) =>
    [
        c => c.GetAsync($"/api/v1/deals/{dealId}"),
        c => c.GetAsync($"/api/v1/deals/{dealId}/activity"),
        c => c.PatchAsJsonAsync($"/api/v1/deals/{dealId}/status", new { status = DealStatusEnum.Cancelled }, TestApi.Json),
        c => c.PostAsJsonAsync($"/api/v1/deals/{dealId}/participants", new { userId = addableUserId, role = ParticipantRoleEnum.Seller }, TestApi.Json),
        c => c.DeleteAsync($"/api/v1/deals/{dealId}/participants/{removableUserId}")
    ];

    [Theory]
    [InlineData(RolesEnum.Client)]
    [InlineData(RolesEnum.Agent)]
    public async Task Stranger_CannotReadOrChangeTheDeal(RolesEnum strangerRole)
    {
        var (agent, buyer, dealId) = await DealWithBuyerAsync();
        var stranger = await _api.CreateUserAsync(strangerRole);
        var seller = await _api.CreateUserAsync(RolesEnum.Client);
        var client = _api.ClientFor(stranger);

        foreach (var send in EveryDealEndpoint(dealId, buyer.Id, seller.Id))
        {
            await TestApi.AssertProblemAsync(await send(client), HttpStatusCode.NotFound, "deal.not_found");
        }

        var deal = await _api.GetDealAsync(agent, dealId);
        Assert.Equal(DealStatusEnum.Draft, deal.Status);
        Assert.Equal([agent.Id, buyer.Id], deal.Participants.Select(p => p.UserId).Order().ToArray());
    }

    [Fact]
    public async Task Stranger_GetsTheSame404AsForADealThatDoesNotExist()
    {
        var (_, _, dealId) = await DealWithBuyerAsync();
        var client = _api.ClientFor(await _api.CreateUserAsync(RolesEnum.Client));

        var hidden = await client.GetAsync($"/api/v1/deals/{dealId}");
        var missing = await client.GetAsync("/api/v1/deals/999999");

        Assert.Equal(missing.StatusCode, hidden.StatusCode);
        Assert.Equal((await TestApi.ReadProblemAsync(missing)).Code, (await TestApi.ReadProblemAsync(hidden)).Code);
    }

    [Fact]
    public async Task Stranger_DoesNotSeeTheDealInTheList()
    {
        var (_, _, dealId) = await DealWithBuyerAsync();
        var client = _api.ClientFor(await _api.CreateUserAsync(RolesEnum.Client));

        var page = await client.GetFromJsonAsync<JsonElement>("/api/v1/deals?pageSize=100", TestApi.Json);

        Assert.DoesNotContain(page.GetProperty("items").EnumerateArray(), d => d.GetProperty("id").GetInt32() == dealId);
    }

    [Fact]
    public async Task Buyer_CanReadTheDealAndItsActivity()
    {
        var (_, buyer, dealId) = await DealWithBuyerAsync();
        var client = _api.ClientFor(buyer);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/v1/deals/{dealId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/v1/deals/{dealId}/activity")).StatusCode);

        var page = await client.GetFromJsonAsync<JsonElement>("/api/v1/deals?pageSize=100", TestApi.Json);
        var item = Assert.Single(page.GetProperty("items").EnumerateArray(), d => d.GetProperty("id").GetInt32() == dealId);
        Assert.Equal(nameof(ParticipantRoleEnum.Buyer), item.GetProperty("myRole").GetString());
    }

    [Fact]
    public async Task Buyer_CannotChangeTheDeal()
    {
        var (agent, buyer, dealId) = await DealWithBuyerAsync();
        var seller = await _api.CreateUserAsync(RolesEnum.Client);
        var client = _api.ClientFor(buyer);

        await TestApi.AssertProblemAsync(
            await client.PatchAsJsonAsync($"/api/v1/deals/{dealId}/status", new { status = DealStatusEnum.Cancelled }, TestApi.Json),
            HttpStatusCode.Forbidden, "deal.forbidden");
        await TestApi.AssertProblemAsync(
            await client.PostAsJsonAsync($"/api/v1/deals/{dealId}/participants", new { userId = seller.Id, role = ParticipantRoleEnum.Seller }, TestApi.Json),
            HttpStatusCode.Forbidden, "deal.forbidden");
        await TestApi.AssertProblemAsync(
            await client.DeleteAsync($"/api/v1/deals/{dealId}/participants/{agent.Id}"),
            HttpStatusCode.Forbidden, "deal.forbidden");

        var deal = await _api.GetDealAsync(agent, dealId);
        Assert.Equal(DealStatusEnum.Draft, deal.Status);
        Assert.Equal(2, deal.Participants.Count);
    }

    [Fact]
    public async Task ListingAgent_CanChangeTheDeal()
    {
        var (agent, buyer, dealId) = await DealWithBuyerAsync();
        var seller = await _api.CreateUserAsync(RolesEnum.Client);
        var client = _api.ClientFor(agent);

        Assert.Equal(HttpStatusCode.NoContent,
            (await client.PatchAsJsonAsync($"/api/v1/deals/{dealId}/status", new { status = DealStatusEnum.Active }, TestApi.Json)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await client.PostAsJsonAsync($"/api/v1/deals/{dealId}/participants", new { userId = seller.Id, role = ParticipantRoleEnum.Seller }, TestApi.Json)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await client.DeleteAsync($"/api/v1/deals/{dealId}/participants/{buyer.Id}")).StatusCode);

        var deal = await _api.GetDealAsync(agent, dealId);
        Assert.Equal(DealStatusEnum.Active, deal.Status);
        Assert.Equal([agent.Id, seller.Id], deal.Participants.Select(p => p.UserId).Order().ToArray());
    }

    [Fact]
    public async Task Admin_CanReadButNotChangeTheDeal()
    {
        var (agent, _, dealId) = await DealWithBuyerAsync();
        var admin = await _api.CreateUserAsync(RolesEnum.Admin);
        var client = _api.ClientFor(admin);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/v1/deals/{dealId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/v1/deals/{dealId}/activity")).StatusCode);

        await TestApi.AssertProblemAsync(
            await client.PatchAsJsonAsync($"/api/v1/deals/{dealId}/status", new { status = DealStatusEnum.Cancelled }, TestApi.Json),
            HttpStatusCode.NotFound, "deal.not_found");

        Assert.Equal(DealStatusEnum.Draft, (await _api.GetDealAsync(agent, dealId)).Status);
    }
}
