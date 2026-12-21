using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Npgsql;
using PropertyDeals.Api.IntegrationTests.Infrastructure;
using PropertyDeals.API.Correlation;
using PropertyDeals.API.Health;
using PropertyDeals.Domain.Enums;

namespace PropertyDeals.Api.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class CorrelationIdTests(ApiFactory factory)
{
    private readonly TestApi _api = new(factory);

    [Fact]
    public async Task Request_WithoutACorrelationId_GetsANewOneInTheResponse()
    {
        var response = await _api.Anonymous().GetAsync(HealthEndpoints.LivePath);

        var correlationId = Assert.Single(response.Headers.GetValues(CorrelationIdMiddleware.HeaderName));
        Assert.Matches("^[0-9a-f]{32}$", correlationId);
    }

    [Fact]
    public async Task Request_WithAValidCorrelationId_GetsTheSameOneBack()
    {
        var response = await SendLiveAsync("client-request.42_A");

        Assert.Equal("client-request.42_A", Assert.Single(response.Headers.GetValues(CorrelationIdMiddleware.HeaderName)));
    }

    [Theory]
    [InlineData("has spaces")]
    [InlineData("back\\slash")]
    [InlineData("<script>")]
    public async Task Request_WithAnUnsafeCorrelationId_GetsANewOne(string incoming)
    {
        var response = await SendLiveAsync(incoming);

        Assert.Matches("^[0-9a-f]{32}$", Assert.Single(response.Headers.GetValues(CorrelationIdMiddleware.HeaderName)));
    }

    [Fact]
    public async Task Request_WithATooLongCorrelationId_GetsANewOne()
    {
        var response = await SendLiveAsync(new string('a', CorrelationIdMiddleware.MaxLength + 1));

        Assert.Matches("^[0-9a-f]{32}$", Assert.Single(response.Headers.GetValues(CorrelationIdMiddleware.HeaderName)));
    }

    [Theory]
    [InlineData("abc\n")]
    [InlineData("abc\r\n")]
    [InlineData("")]
    public void Resolve_RejectsLineBreaksAndEmptyValues(string incoming)
    {
        Assert.Matches("^[0-9a-f]{32}$", CorrelationIdMiddleware.Resolve(incoming));
    }

    [Fact]
    public void Resolve_KeepsAValueOfExactlyTheMaximumLength()
    {
        var incoming = new string('a', CorrelationIdMiddleware.MaxLength);

        Assert.Equal(incoming, CorrelationIdMiddleware.Resolve(incoming));
    }

    [Fact]
    public async Task ErrorResponse_IncludesTheCorrelationId()
    {
        var agent = await _api.CreateUserAsync(RolesEnum.Agent);
        var client = _api.ClientFor(agent);
        client.DefaultRequestHeaders.Add(CorrelationIdMiddleware.HeaderName, "error-trace-1");

        var response = await client.GetAsync("/api/v1/deals/999999999");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestApi.Json);
        Assert.Equal("error-trace-1", problem.GetProperty("correlationId").GetString());
    }

    [Fact]
    public async Task StatusChange_StoresTheRequestCorrelationIdOnTheOutboxMessage()
    {
        var agent = await _api.CreateUserAsync(RolesEnum.Agent);
        var dealId = await _api.CreateDealAsync(agent);
        var correlationId = $"status-{Guid.NewGuid():N}";
        var client = _api.ClientFor(agent);
        client.DefaultRequestHeaders.Add(CorrelationIdMiddleware.HeaderName, correlationId);

        var patch = await client.PatchAsJsonAsync($"/api/v1/deals/{dealId}/status", new { status = DealStatusEnum.Active }, TestApi.Json);

        Assert.Equal(HttpStatusCode.NoContent, patch.StatusCode);
        Assert.Equal(correlationId, await ReadOutboxCorrelationIdAsync(dealId));
    }

    private async Task<HttpResponseMessage> SendLiveAsync(string correlationId)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, HealthEndpoints.LivePath);
        request.Headers.TryAddWithoutValidation(CorrelationIdMiddleware.HeaderName, correlationId);
        return await _api.Anonymous().SendAsync(request);
    }

    private async Task<string?> ReadOutboxCorrelationIdAsync(int dealId)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("""
            SELECT correlation_id
            FROM outbox_messages
            WHERE (payload::jsonb ->> 'dealId')::int = @dealId
            """, connection);
        command.Parameters.AddWithValue("dealId", dealId);

        return await command.ExecuteScalarAsync() as string;
    }
}
