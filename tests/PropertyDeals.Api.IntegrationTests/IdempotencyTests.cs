using System.Net;
using System.Net.Http.Json;
using Npgsql;
using PropertyDeals.Api.IntegrationTests.Infrastructure;
using PropertyDeals.API.Idempotency;
using PropertyDeals.Domain.Enums;

namespace PropertyDeals.Api.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class IdempotencyTests(ApiFactory factory)
{
    private readonly TestApi _api = new(factory);

    private static HttpRequestMessage CreateDeal(int propertyId, string? idempotencyKey)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/deals")
        {
            Content = JsonContent.Create(new { propertyId }, options: TestApi.Json)
        };

        if (idempotencyKey is not null)
        {
            request.Headers.TryAddWithoutValidation(IdempotencyFilter.HeaderName, idempotencyKey);
        }

        return request;
    }

    private async Task<long> CountDealsAsync(int propertyId)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT count(*) FROM deals WHERE property_id = @id", connection);
        command.Parameters.AddWithValue("id", propertyId);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private static bool IsReplayed(HttpResponseMessage response) =>
        response.Headers.TryGetValues(IdempotencyFilter.ReplayedHeaderName, out var values) && values.Single() == "true";

    [Fact]
    public async Task SameKeyTwice_ReplaysTheFirstResponseAndCreatesOneDeal()
    {
        var agent = await _api.CreateUserAsync(RolesEnum.Agent);
        var propertyId = await _api.CreatePropertyAsync(agent);
        var client = _api.ClientFor(agent);
        var key = Guid.NewGuid().ToString();

        var first = await client.SendAsync(CreateDeal(propertyId, key));
        var second = await client.SendAsync(CreateDeal(propertyId, key));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        Assert.Equal(await first.Content.ReadAsStringAsync(), await second.Content.ReadAsStringAsync());
        Assert.Equal(first.Headers.Location, second.Headers.Location);
        Assert.False(IsReplayed(first));
        Assert.True(IsReplayed(second));
        Assert.Equal(1, await CountDealsAsync(propertyId));
    }

    [Fact]
    public async Task SameKeyWithADifferentBody_Returns422()
    {
        var agent = await _api.CreateUserAsync(RolesEnum.Agent);
        var firstProperty = await _api.CreatePropertyAsync(agent);
        var secondProperty = await _api.CreatePropertyAsync(agent);
        var client = _api.ClientFor(agent);
        var key = Guid.NewGuid().ToString();
        await client.SendAsync(CreateDeal(firstProperty, key));

        var response = await client.SendAsync(CreateDeal(secondProperty, key));

        await TestApi.AssertProblemAsync(response, HttpStatusCode.UnprocessableEntity, "idempotency.key_reused");
        Assert.Equal(0, await CountDealsAsync(secondProperty));
    }

    [Fact]
    public async Task ParallelRequestsWithOneKey_CreateOneDeal()
    {
        var agent = await _api.CreateUserAsync(RolesEnum.Agent);
        var propertyId = await _api.CreatePropertyAsync(agent);
        var client = _api.ClientFor(agent);
        var key = Guid.NewGuid().ToString();

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => client.SendAsync(CreateDeal(propertyId, key))));

        Assert.Equal(1, await CountDealsAsync(propertyId));
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created && !IsReplayed(r));
        foreach (var response in responses.Where(r => r.StatusCode != HttpStatusCode.Created))
        {
            await TestApi.AssertProblemAsync(response, HttpStatusCode.Conflict, "idempotency.in_progress");
            Assert.Equal(TimeSpan.FromSeconds(1), response.Headers.RetryAfter?.Delta);
        }
    }

    [Fact]
    public async Task FailedRequest_ReleasesTheKey()
    {
        var agent = await _api.CreateUserAsync(RolesEnum.Agent);
        var propertyId = await _api.CreatePropertyAsync(agent);
        var client = _api.ClientFor(agent);
        var key = Guid.NewGuid().ToString();

        var failed = await client.SendAsync(CreateDeal(int.MaxValue, key));
        await TestApi.AssertProblemAsync(failed, HttpStatusCode.NotFound);
        Assert.False(await factory.Redis.KeyExistsAsync($"idempotency:deals:createdeal:{agent.Id}:{key}"));

        var retried = await client.SendAsync(CreateDeal(propertyId, key));

        Assert.Equal(HttpStatusCode.Created, retried.StatusCode);
        Assert.False(IsReplayed(retried));
    }

    [Fact]
    public async Task AnotherUserWithTheSameKey_GetsTheirOwnResult()
    {
        var first = await _api.CreateUserAsync(RolesEnum.Agent);
        var second = await _api.CreateUserAsync(RolesEnum.Agent);
        var firstProperty = await _api.CreatePropertyAsync(first);
        var secondProperty = await _api.CreatePropertyAsync(second);
        var key = Guid.NewGuid().ToString();

        var firstResponse = await _api.ClientFor(first).SendAsync(CreateDeal(firstProperty, key));
        var secondResponse = await _api.ClientFor(second).SendAsync(CreateDeal(secondProperty, key));

        Assert.Equal(HttpStatusCode.Created, secondResponse.StatusCode);
        Assert.False(IsReplayed(secondResponse));
        Assert.NotEqual(firstResponse.Headers.Location, secondResponse.Headers.Location);
    }

    public static TheoryData<string> InvalidKeys => [" ",new string('k', IdempotencyFilter.MaxKeyLength + 1)];

    [Theory]
    [MemberData(nameof(InvalidKeys))]
    public async Task InvalidKey_Returns400(string key)
    {
        var agent = await _api.CreateUserAsync(RolesEnum.Agent);
        var propertyId = await _api.CreatePropertyAsync(agent);

        var response = await _api.ClientFor(agent).SendAsync(CreateDeal(propertyId, key));

        await TestApi.AssertProblemAsync(response, HttpStatusCode.BadRequest, "idempotency.invalid_key");
        Assert.Equal(0, await CountDealsAsync(propertyId));
    }

    [Fact]
    public async Task KeyOfMaximumLength_IsAccepted()
    {
        var agent = await _api.CreateUserAsync(RolesEnum.Agent);
        var propertyId = await _api.CreatePropertyAsync(agent);

        var response = await _api.ClientFor(agent).SendAsync(CreateDeal(propertyId, new string('k', IdempotencyFilter.MaxKeyLength)));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }
}
