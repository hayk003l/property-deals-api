using Amazon.S3;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PropertyDeals.API.Authorization;
using PropertyDeals.Infrastructure.Persistence;
using PropertyDeals.Infrastructure.Storage;
using StackExchange.Redis;
using Testcontainers.LocalStack;
using Testcontainers.PostgreSql;
using Testcontainers.Redis;

namespace PropertyDeals.Api.IntegrationTests.Infrastructure;

public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string BucketName = "integration-tests";
    public static readonly string SigningKey = new('t', 88);

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();

    private readonly LocalStackContainer _localStack = new LocalStackBuilder("localstack/localstack:4.12.0")
        .WithEnvironment("SERVICES", "s3")
        .WithEnvironment("S3_SKIP_SIGNATURE_VALIDATION", "0")
        .Build();

    private readonly RedisContainer _redis = new RedisBuilder("redis:7.4-alpine").Build();

    public string ConnectionString => _postgres.GetConnectionString();

    public string RedisConnectionString => _redis.GetConnectionString();

    public IDatabase Redis => Services.GetRequiredService<IConnectionMultiplexer>().GetDatabase();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:PropertyDeals", ConnectionString);
        builder.UseSetting("ConnectionStrings:Redis", RedisConnectionString);
        builder.UseSetting("Jwt:SigningKey", SigningKey);
        builder.UseSetting(AuthRateLimiting.PermitLimitKey, "1000");
        builder.UseSetting("Storage:BucketName", BucketName);
        builder.UseSetting("Storage:ServiceUrl", _localStack.GetConnectionString());
        builder.UseSetting("Storage:AccessKey", "test");
        builder.UseSetting("Storage:SecretKey", "test");
        builder.UseSetting("Outbox:Enabled", "false");
        builder.UseSetting("RabbitMq:HostName", "localhost");
        builder.UseSetting("RabbitMq:UserName", "unused");
        builder.UseSetting("RabbitMq:Password", "unused");
    }

    public async Task InitializeAsync()
    {
        await Task.WhenAll(_postgres.StartAsync(), _localStack.StartAsync(), _redis.StartAsync());

        await using var scope = Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
        await DevelopmentBucket.EnsureExistsAsync(scope.ServiceProvider.GetRequiredService<IAmazonS3>(), BucketName);
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
        await _localStack.DisposeAsync();
        await _redis.DisposeAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFactory>
{
    public const string Name = "api";
}
