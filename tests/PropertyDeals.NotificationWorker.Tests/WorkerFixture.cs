using System.Text.Json;
using PropertyDeals.Contracts;
using PropertyDeals.Contracts.Deals;
using PropertyDeals.NotificationWorker.Messaging;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;
using StackExchange.Redis;
using Testcontainers.RabbitMq;
using Testcontainers.Redis;

namespace PropertyDeals.NotificationWorker.Tests;

public sealed class WorkerFixture : IAsyncLifetime
{
    private const string UserName = "tests";
    private const string Password = "tests-password";

    private readonly RabbitMqContainer _rabbitMq = new RabbitMqBuilder("rabbitmq:4.1-management-alpine")
        .WithUsername(UserName)
        .WithPassword(Password)
        .Build();

    private readonly RedisContainer _redis = new RedisBuilder("redis:7.4-alpine").Build();

    private IConnection _rabbitConnection = null!;

    public ConnectionMultiplexer Redis { get; private set; } = null!;

    public RabbitMqOptions RabbitMqOptions => new()
    {
        HostName = _rabbitMq.Hostname,
        Port = _rabbitMq.GetMappedPublicPort(5672),
        UserName = UserName,
        Password = Password
    };

    public async Task InitializeAsync()
    {
        await Task.WhenAll(_rabbitMq.StartAsync(), _redis.StartAsync());

        Redis = await ConnectionMultiplexer.ConnectAsync(_redis.GetConnectionString());

        var options = RabbitMqOptions;
        _rabbitConnection = await new ConnectionFactory
        {
            HostName = options.HostName,
            Port = options.Port,
            UserName = options.UserName,
            Password = options.Password
        }.CreateConnectionAsync();
    }

    public async Task DisposeAsync()
    {
        await _rabbitConnection.DisposeAsync();
        await Redis.DisposeAsync();
        await _rabbitMq.DisposeAsync();
        await _redis.DisposeAsync();
    }

    public static DealStatusChangedIntegrationEvent NewEvent() =>
        new(Guid.NewGuid(), Random.Shared.Next(1, int.MaxValue), "Draft", "Active", 1, DateTime.UtcNow);

    public Task PublishAsync(DealStatusChangedIntegrationEvent statusChanged, string? messageId) =>
        PublishAsync(JsonSerializer.SerializeToUtf8Bytes(statusChanged, JsonSerializerOptions.Web), messageId);

    public async Task PublishAsync(byte[] body, string? messageId)
    {
        await using var channel = await _rabbitConnection.CreateChannelAsync();
        var properties = new BasicProperties
        {
            MessageId = messageId,
            ContentType = "application/json",
            DeliveryMode = DeliveryModes.Persistent
        };

        await channel.BasicPublishAsync(MessagingTopology.EventsExchange, DealStatusChangedIntegrationEvent.Name,
            mandatory: false, properties, body);
    }

    public async Task<uint> MessageCountAsync(string queue)
    {
        await using var channel = await _rabbitConnection.CreateChannelAsync();
        return await channel.MessageCountAsync(queue);
    }

    public async Task PurgeAsync(string queue)
    {
        await using var channel = await _rabbitConnection.CreateChannelAsync();
        await channel.QueuePurgeAsync(queue);
    }

    public async Task WaitForConsumersAsync(uint expected)
    {
        await WaitUntilAsync(async () =>
        {
            try
            {
                await using var channel = await _rabbitConnection.CreateChannelAsync();
                return await channel.ConsumerCountAsync(NotificationTopology.Queue) == expected;
            }
            catch (OperationInterruptedException)
            {
                return false;
            }
        }, $"{expected} consumer(s) on {NotificationTopology.Queue}");
    }

    public static async Task WaitUntilAsync(Func<Task<bool>> condition, string description, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(30));
        while (!await condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"Timed out waiting for {description}.");
            }

            await Task.Delay(100);
        }
    }
}
