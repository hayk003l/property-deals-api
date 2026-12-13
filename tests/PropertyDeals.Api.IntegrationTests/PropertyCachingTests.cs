using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Npgsql;
using PropertyDeals.Api.IntegrationTests.Infrastructure;
using PropertyDeals.Application.Properties;
using PropertyDeals.Domain.Enums;

namespace PropertyDeals.Api.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class PropertyCachingTests(ApiFactory factory)
{
    private readonly TestApi _api = new(factory);

    private static string UniqueCity() => $"cachetown{Guid.NewGuid():N}";

    private async Task SetBedroomsInDatabaseAsync(int propertyId, int bedrooms)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("UPDATE properties SET bedrooms = @bedrooms WHERE id = @id", connection);
        command.Parameters.AddWithValue("bedrooms", bedrooms);
        command.Parameters.AddWithValue("id", propertyId);
        Assert.Equal(1, await command.ExecuteNonQueryAsync());
    }

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string url)
    {
        var response = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(TestApi.Json);
    }

    private static int Bedrooms(JsonElement page, int propertyId) =>
        page.GetProperty("items").EnumerateArray()
            .Single(p => p.GetProperty("id").GetInt32() == propertyId)
            .GetProperty("bedrooms").GetInt32();

    [Fact]
    public async Task GetById_SecondRead_IsServedFromTheCache()
    {
        var agent = await _api.CreateUserAsync(RolesEnum.Agent);
        var propertyId = await _api.CreatePropertyAsync(agent);
        var client = _api.ClientFor(agent);

        var first = await GetJsonAsync(client, $"/api/v1/properties/{propertyId}");
        await SetBedroomsInDatabaseAsync(propertyId, 9);
        var second = await GetJsonAsync(client, $"/api/v1/properties/{propertyId}");

        Assert.Equal(2, first.GetProperty("bedrooms").GetInt32());
        Assert.Equal(2, second.GetProperty("bedrooms").GetInt32());
        Assert.True(await factory.Redis.KeyExistsAsync(PropertyCacheKeys.Details(propertyId)));
    }

    [Fact]
    public async Task GetById_MissingProperty_IsNotCached()
    {
        var agent = await _api.CreateUserAsync(RolesEnum.Agent);
        const int missingId = int.MaxValue;

        var response = await _api.ClientFor(agent).GetAsync($"/api/v1/properties/{missingId}");

        await TestApi.AssertProblemAsync(response, HttpStatusCode.NotFound);
        Assert.False(await factory.Redis.KeyExistsAsync(PropertyCacheKeys.Details(missingId)));
    }

    [Fact]
    public async Task List_IsCachedUntilAPropertyIsCreated()
    {
        var agent = await _api.CreateUserAsync(RolesEnum.Agent);
        var city = UniqueCity();
        var firstId = await _api.CreatePropertyAsync(agent, city);
        var client = _api.ClientFor(agent);
        var url = $"/api/v1/properties?city={city}";

        var before = await GetJsonAsync(client, url);
        await SetBedroomsInDatabaseAsync(firstId, 9);
        var cached = await GetJsonAsync(client, url);
        var secondId = await _api.CreatePropertyAsync(agent, city);
        var after = await GetJsonAsync(client, url);

        Assert.Equal(1, before.GetProperty("totalCount").GetInt32());
        Assert.Equal(2, Bedrooms(cached, firstId));
        Assert.Equal(2, after.GetProperty("totalCount").GetInt32());
        Assert.Equal(9, Bedrooms(after, firstId));
        Assert.Equal(2, Bedrooms(after, secondId));
    }

    [Fact]
    public async Task List_CityInAnotherCase_UsesTheSameCacheEntry()
    {
        var agent = await _api.CreateUserAsync(RolesEnum.Agent);
        var city = UniqueCity();
        var propertyId = await _api.CreatePropertyAsync(agent, city);
        var client = _api.ClientFor(agent);

        await GetJsonAsync(client, $"/api/v1/properties?city={city}");
        await SetBedroomsInDatabaseAsync(propertyId, 9);
        var upperCase = await GetJsonAsync(client, $"/api/v1/properties?city={city.ToUpperInvariant()}");

        Assert.Equal(2, Bedrooms(upperCase, propertyId));
    }
}
