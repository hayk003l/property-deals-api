using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PropertyDeals.Contracts;
using PropertyDeals.Infrastructure.Messaging;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;
using Testcontainers.RabbitMq;

namespace PropertyDeals.Api.IntegrationTests.Messaging;

public sealed class RabbitMqFixture : IAsyncLifetime
{
    public const string UserName = "tests";
    public const string Password = "tests-password";

    private readonly RabbitMqContainer _rabbitMq = new RabbitMqBuilder("rabbitmq:4.1-management-alpine")
        .WithUsername(UserName)
        .WithPassword(Password)
        .Build();

    public RabbitMqOptions Options => new()
    {
        HostName = _rabbitMq.Hostname,
        Port = _rabbitMq.GetMappedPublicPort(5672),
        UserName = UserName,
        Password = Password
    };

    public Task InitializeAsync() => _rabbitMq.StartAsync();

    public Task DisposeAsync() => _rabbitMq.DisposeAsync().AsTask();

    public async Task CloseClientConnectionsAsync()
    {
        var result = await _rabbitMq.ExecAsync(["rabbitmqctl", "close_all_connections", "closed by test"]);
        Assert.Equal(0, result.ExitCode);
    }

    public async Task<IConnection> ConnectAsync()
    {
        var options = Options;
        return await new ConnectionFactory
        {
            HostName = options.HostName,
            Port = options.Port,
            UserName = options.UserName,
            Password = options.Password
        }.CreateConnectionAsync();
    }
}

public sealed class RabbitMqPublisherTests(RabbitMqFixture rabbitMq) : IClassFixture<RabbitMqFixture>
{
    private static readonly DateTime OccurredOnUtc = new(2026, 5, 1, 12, 0, 0, DateTimeKind.Utc);

    private RabbitMqPublisher NewPublisher(RabbitMqOptions? options = null) =>
        new(Microsoft.Extensions.Options.Options.Create(options ?? rabbitMq.Options), NullLogger<RabbitMqPublisher>.Instance);

    private async Task<(IConnection Connection, IChannel Channel, string Queue)> BindQueueAsync(string routingKey)
    {
        var connection = await rabbitMq.ConnectAsync();
        var channel = await connection.CreateChannelAsync();
        await channel.ExchangeDeclareAsync(MessagingTopology.EventsExchange, ExchangeType.Topic, durable: true);
        var queue = (await channel.QueueDeclareAsync($"test-{Guid.NewGuid():N}", durable: false, exclusive: true, autoDelete: true)).QueueName;
        await channel.QueueBindAsync(queue, MessagingTopology.EventsExchange, routingKey);
        return (connection, channel, queue);
    }

    private static async Task<BasicGetResult> WaitForMessageAsync(IChannel channel, string queue)
    {
        for (var i = 0; i < 50; i++)
        {
            var result = await channel.BasicGetAsync(queue, autoAck: true);
            if (result is not null)
            {
                return result;
            }

            await Task.Delay(100);
        }

        throw new TimeoutException($"No message arrived on {queue}.");
    }

    [Fact]
    public async Task Publish_DeliversPersistentJsonMessageWithItsIdTypeAndCorrelationId()
    {
        var routingKey = $"test.{Guid.NewGuid():N}";
        var (connection, channel, queue) = await BindQueueAsync(routingKey);
        await using var publisher = NewPublisher();
        var messageId = Guid.NewGuid();
        const string payload = "{\"dealId\":7}";

        await publisher.PublishAsync(messageId, routingKey, payload, OccurredOnUtc, "request-7", CancellationToken.None);

        var message = await WaitForMessageAsync(channel, queue);
        Assert.Equal(payload, Encoding.UTF8.GetString(message.Body.Span));
        Assert.Equal(messageId.ToString(), message.BasicProperties.MessageId);
        Assert.Equal("request-7", message.BasicProperties.CorrelationId);
        Assert.Equal(routingKey, message.BasicProperties.Type);
        Assert.Equal("application/json", message.BasicProperties.ContentType);
        Assert.Equal(DeliveryModes.Persistent, message.BasicProperties.DeliveryMode);
        Assert.Equal(new DateTimeOffset(OccurredOnUtc).ToUnixTimeSeconds(), message.BasicProperties.Timestamp.UnixTime);
        Assert.Equal(routingKey, message.RoutingKey);

        await channel.DisposeAsync();
        await connection.DisposeAsync();
    }

    [Fact]
    public async Task Publish_WithNoQueueForTheRoutingKey_Throws()
    {
        await using var publisher = NewPublisher();

        await Assert.ThrowsAnyAsync<PublishException>(() =>
            publisher.PublishAsync(Guid.NewGuid(), $"nobody.listens.{Guid.NewGuid():N}", "{}", OccurredOnUtc, null, CancellationToken.None));
    }

    [Fact]
    public async Task Publish_WhenBrokerIsUnreachable_Throws()
    {
        var options = rabbitMq.Options;
        await using var publisher = NewPublisher(new RabbitMqOptions
        {
            HostName = options.HostName,
            Port = 1,
            UserName = options.UserName,
            Password = options.Password
        });

        await Assert.ThrowsAsync<BrokerUnreachableException>(() =>
            publisher.PublishAsync(Guid.NewGuid(), "any", "{}", OccurredOnUtc, null, CancellationToken.None));
    }

    [Fact]
    public async Task Publish_AfterTheConnectionWasDropped_ReconnectsOnTheNextCall()
    {
        var routingKey = $"test.{Guid.NewGuid():N}";
        await using var publisher = NewPublisher();
        await publisher.PublishAsync(Guid.NewGuid(), "warm.up." + Guid.NewGuid().ToString("N"), "{}", OccurredOnUtc, null, CancellationToken.None)
            .ContinueWith(_ => { });

        await rabbitMq.CloseClientConnectionsAsync();
        var (connection, channel, queue) = await BindQueueAsync(routingKey);

        var firstTry = await Record.ExceptionAsync(() =>
            publisher.PublishAsync(Guid.NewGuid(), routingKey, "{\"try\":1}", OccurredOnUtc, null, CancellationToken.None));
        if (firstTry is not null)
        {
            await publisher.PublishAsync(Guid.NewGuid(), routingKey, "{\"try\":2}", OccurredOnUtc, null, CancellationToken.None);
        }

        var message = await WaitForMessageAsync(channel, queue);
        Assert.StartsWith("{\"try\":", Encoding.UTF8.GetString(message.Body.Span));

        await channel.DisposeAsync();
        await connection.DisposeAsync();
    }
}
