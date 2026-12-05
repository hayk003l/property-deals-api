using System.Net;
using System.Net.Http.Json;
using Npgsql;
using PropertyDeals.Api.IntegrationTests.Infrastructure;
using PropertyDeals.Domain.Enums;

namespace PropertyDeals.Api.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class DatabaseRuleTests(ApiFactory factory)
{
    private readonly TestApi _api = new(factory);

    [Fact]
    public async Task ParallelDealsForOneProperty_OnlyOneIsCreated()
    {
        var agent = await _api.CreateUserAsync(RolesEnum.Agent);
        var propertyId = await _api.CreatePropertyAsync(agent);
        var client = _api.ClientFor(agent);

        var responses = await Task.WhenAll(Enumerable.Range(0, 5)
            .Select(_ => client.PostAsJsonAsync("/api/v1/deals", new { propertyId }, TestApi.Json)));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        foreach (var conflict in responses.Where(r => r.StatusCode != HttpStatusCode.Created))
        {
            await TestApi.AssertProblemAsync(conflict, HttpStatusCode.Conflict, "deal.property_has_open_deal");
        }
    }

    [Fact]
    public async Task ConcurrentChangeToTheSameDeal_IsRejected()
    {
        var agent = await _api.CreateUserAsync(RolesEnum.Agent);
        var dealId = await _api.CreateDealAsync(agent);
        var client = _api.ClientFor(agent);

        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using (var command = new NpgsqlCommand("UPDATE deals SET closing_date = closing_date WHERE id = @id", connection, transaction))
        {
            command.Parameters.AddWithValue("id", dealId);
            await command.ExecuteNonQueryAsync();
        }

        var pending = client.PatchAsJsonAsync($"/api/v1/deals/{dealId}/status", new { status = DealStatusEnum.Active }, TestApi.Json);
        await Task.Delay(TimeSpan.FromSeconds(1.5));
        await transaction.CommitAsync();

        await TestApi.AssertProblemAsync(await pending, HttpStatusCode.Conflict, "conflict.concurrent_update");
        Assert.Equal(DealStatusEnum.Draft, (await _api.GetDealAsync(agent, dealId)).Status);

        var retry = await client.PatchAsJsonAsync($"/api/v1/deals/{dealId}/status", new { status = DealStatusEnum.Active }, TestApi.Json);
        Assert.Equal(HttpStatusCode.NoContent, retry.StatusCode);
    }

    [Fact]
    public async Task CityFilter_IsCaseInsensitive()
    {
        var agent = await _api.CreateUserAsync(RolesEnum.Agent);
        var propertyId = await _api.CreatePropertyAsync(agent);

        var page = await _api.ClientFor(agent).GetFromJsonAsync<System.Text.Json.JsonElement>(
            "/api/v1/properties?city=OSLO&pageSize=100", TestApi.Json);

        Assert.Contains(page.GetProperty("items").EnumerateArray(), p => p.GetProperty("id").GetInt32() == propertyId);
    }
}
