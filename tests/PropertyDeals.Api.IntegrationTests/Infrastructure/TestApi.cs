using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PropertyDeals.Application.Abstractions;
using PropertyDeals.Domain.Entities;
using PropertyDeals.Domain.Enums;
using PropertyDeals.Domain.ValueObjects;
using PropertyDeals.Infrastructure.Authentication;
using PropertyDeals.Infrastructure.Persistence;

namespace PropertyDeals.Api.IntegrationTests.Infrastructure;

public sealed record TestUser(int Id, string Email, RolesEnum Role);

public sealed record Problem(int Status, string? Code);

public sealed class TestApi(WebApplicationFactory<Program> factory)
{
    public const string Password = "Integration-Password-1";

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private static string? _passwordHash;

    public async Task<TestUser> CreateUserAsync(RolesEnum role)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        _passwordHash ??= scope.ServiceProvider.GetRequiredService<IPasswordHasher>().Hash(Password);

        var email = $"{role.ToString().ToLowerInvariant()}-{Guid.NewGuid():N}@integration.test";
        var user = User.Create(Email.Create(email), _passwordHash, role, DateTime.UtcNow);
        user.ClearDomainEvents();

        db.Users.Add(user);
        await db.SaveChangesAsync();

        return new TestUser(user.Id, email, role);
    }

    public string TokenFor(TestUser user) =>
        factory.Services.GetRequiredService<ITokenService>().CreateAccessToken(user.Id, user.Role).Token;

    public string TokenWith(TestUser user, string? signingKey = null, DateTime? issuedAtUtc = null)
    {
        var options = factory.Services.GetRequiredService<IOptions<JwtOptions>>().Value;
        var custom = new JwtOptions
        {
            Issuer = options.Issuer,
            Audience = options.Audience,
            SigningKey = signingKey ?? options.SigningKey,
            AccessTokenMinutes = options.AccessTokenMinutes,
            RefreshTokenDays = options.RefreshTokenDays
        };
        var clock = new FixedTimeProvider(issuedAtUtc ?? DateTime.UtcNow);

        return new TokenService(Options.Create(custom), clock).CreateAccessToken(user.Id, user.Role).Token;
    }

    public HttpClient Anonymous() => factory.CreateClient();

    public HttpClient ClientWithToken(string token)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public HttpClient ClientFor(TestUser user) => ClientWithToken(TokenFor(user));

    public async Task<int> CreatePropertyAsync(TestUser agentOrAdmin, string city = "Oslo")
    {
        var response = await ClientFor(agentOrAdmin).PostAsJsonAsync("/api/v1/properties", NewProperty(city), Json);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<IdResponse>(Json))!.Id;
    }

    public async Task<int> CreateDealAsync(TestUser listingAgent, int? propertyId = null)
    {
        propertyId ??= await CreatePropertyAsync(listingAgent);
        var response = await ClientFor(listingAgent).PostAsJsonAsync("/api/v1/deals", new { propertyId }, Json);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<IdResponse>(Json))!.Id;
    }

    public async Task AddParticipantAsync(TestUser listingAgent, int dealId, TestUser user, ParticipantRoleEnum role)
    {
        var response = await ClientFor(listingAgent)
            .PostAsJsonAsync($"/api/v1/deals/{dealId}/participants", new { userId = user.Id, role }, Json);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    public async Task<DealView> GetDealAsync(TestUser viewer, int dealId)
    {
        var response = await ClientFor(viewer).GetAsync($"/api/v1/deals/{dealId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<DealView>(Json))!;
    }

    public static object NewProperty(string city = "Oslo") => new
    {
        street = "1 Integration Street",
        city,
        zipCode = "0150",
        country = "NO",
        type = PropertyTypeEnum.Apartment,
        priceAmount = 350_000m,
        currency = "EUR",
        bedrooms = 2
    };

    public static async Task<Problem> ReadProblemAsync(HttpResponseMessage response)
    {
        var document = await response.Content.ReadFromJsonAsync<JsonElement>(Json);
        var code = document.TryGetProperty("code", out var value) ? value.GetString() : null;
        return new Problem(document.GetProperty("status").GetInt32(), code);
    }

    public static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string? code = null)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var problem = await ReadProblemAsync(response);
        Assert.Equal((int)status, problem.Status);
        if (code is not null)
        {
            Assert.Equal(code, problem.Code);
        }
    }

    private sealed record IdResponse(int Id);

    private sealed class FixedTimeProvider(DateTime utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), TimeSpan.Zero);
    }
}

public sealed record DealView(int Id, DealStatusEnum Status, DateOnly? ClosingDate, IReadOnlyList<ParticipantView> Participants);

public sealed record ParticipantView(int UserId, ParticipantRoleEnum Role);
