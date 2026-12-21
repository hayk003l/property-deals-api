using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using PropertyDeals.Api.IntegrationTests.Infrastructure;
using PropertyDeals.API.Correlation;
using PropertyDeals.Contracts;
using PropertyDeals.Contracts.Deals;
using PropertyDeals.Domain.Enums;
using PropertyDeals.Infrastructure.Messaging;
using PropertyDeals.Infrastructure.Outbox;
using PropertyDeals.Infrastructure.Persistence;
using RabbitMQ.Client;
using Testcontainers.RabbitMq;

namespace PropertyDeals.Api.IntegrationTests.Messaging;

[Collection(ApiCollection.Name)]
public sealed class OutboxDeliveryTests(ApiFactory factory) : IAsyncLifetime
{
    private const string UserName = "tests";
    private const string Password = "tests-password";
    private const int AmqpPort = 5672;

    private readonly TestApi _api = new(factory);

    private readonly RabbitMqContainer _rabbitMq = new RabbitMqBuilder("rabbitmq:4.1-management-alpine")
        .WithUsername(UserName)
        .WithPassword(Password)
        .WithPortBinding(FreePort(), AmqpPort)
        .Build();

    private RabbitMqOptions RabbitMqOptions => new()
    {
        HostName = _rabbitMq.Hostname,
        Port = _rabbitMq.GetMappedPublicPort(AmqpPort),
        UserName = UserName,
        Password = Password
    };

    public Task InitializeAsync() => _rabbitMq.StartAsync();

    public Task DisposeAsync() => _rabbitMq.DisposeAsync().AsTask();

    [Fact]
    public async Task StatusChange_WhileRabbitMqIsBrieflyDown_IsPublishedExactlyOnce()
    {
        await MarkPendingOutboxMessagesProcessedAsync();
        var queue = await DeclareDurableTestQueueAsync();
        var agent = await _api.CreateUserAsync(RolesEnum.Agent);
        var dealId = await _api.CreateDealAsync(agent);

        var client = _api.ClientFor(agent);
        client.DefaultRequestHeaders.Add(CorrelationIdMiddleware.HeaderName, "outbox-flow-1");
        var patch = await client
            .PatchAsJsonAsync($"/api/v1/deals/{dealId}/status", new { status = DealStatusEnum.Active }, TestApi.Json);
        Assert.Equal(HttpStatusCode.NoContent, patch.StatusCode);

        var clock = new ManualTimeProvider(DateTime.UtcNow);
        await using var publisher = new RabbitMqPublisher(Options.Create(RabbitMqOptions), NullLogger<RabbitMqPublisher>.Instance);

        await _rabbitMq.StopAsync();

        Assert.Equal(0, await ProcessBatchAsync(publisher, clock));
        var failed = await ReadOutboxRowAsync(dealId);
        Assert.Equal(1, failed.Attempts);
        Assert.Null(failed.ProcessedOnUtc);
        Assert.NotNull(failed.Error);

        Assert.Equal(0, await ProcessBatchAsync(publisher, clock));
        Assert.Equal(1, (await ReadOutboxRowAsync(dealId)).Attempts);

        await _rabbitMq.StartAsync();

        var deadline = DateTime.UtcNow.AddSeconds(60);
        while ((await ReadOutboxRowAsync(dealId)).ProcessedOnUtc is null)
        {
            Assert.True(DateTime.UtcNow < deadline, "The outbox message was not published after RabbitMQ came back.");
            clock.Advance(OutboxMessage.MaxRetryDelay);
            await ProcessBatchAsync(publisher, clock);
            await Task.Delay(500);
        }

        clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(0, await ProcessBatchAsync(publisher, clock));

        var delivered = await DrainQueueAsync(queue);
        var message = Assert.Single(delivered);
        Assert.Equal(failed.Id.ToString(), message.MessageId);
        Assert.Equal("outbox-flow-1", message.CorrelationId);
        Assert.Equal(dealId, message.Event.DealId);
        Assert.Equal(nameof(DealStatusEnum.Draft), message.Event.OldStatus);
        Assert.Equal(nameof(DealStatusEnum.Active), message.Event.NewStatus);
        Assert.Equal(agent.Id, message.Event.ChangedBy);
    }

    private async Task<int> ProcessBatchAsync(IMessagePublisher publisher, TimeProvider clock)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var processor = new OutboxProcessor(scope.ServiceProvider.GetRequiredService<AppDbContext>(),
            publisher,
            clock,
            Options.Create(new OutboxOptions()),
            NullLogger<OutboxProcessor>.Instance);

        return await processor.ProcessBatchAsync(CancellationToken.None);
    }

    private async Task MarkPendingOutboxMessagesProcessedAsync()
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "UPDATE outbox_messages SET processed_on_utc = now() WHERE processed_on_utc IS NULL", connection);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<OutboxRow> ReadOutboxRowAsync(int dealId)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("""
            SELECT id, attempts, processed_on_utc, error
            FROM outbox_messages
            WHERE (payload::jsonb ->> 'dealId')::int = @dealId
            """, connection);
        command.Parameters.AddWithValue("dealId", dealId);

        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync(), $"No outbox message for deal {dealId}.");
        var row = new OutboxRow(reader.GetGuid(0),
            reader.GetInt32(1),
            reader.IsDBNull(2) ? null : reader.GetDateTime(2),
            reader.IsDBNull(3) ? null : reader.GetString(3));
        Assert.False(await reader.ReadAsync(), $"More than one outbox message for deal {dealId}.");

        return row;
    }

    private async Task<IConnection> ConnectAsync()
    {
        var options = RabbitMqOptions;
        return await new ConnectionFactory
        {
            HostName = options.HostName,
            Port = options.Port,
            UserName = options.UserName,
            Password = options.Password
        }.CreateConnectionAsync();
    }

    private async Task<string> DeclareDurableTestQueueAsync()
    {
        await using var connection = await ConnectAsync();
        await using var channel = await connection.CreateChannelAsync();
        await channel.ExchangeDeclareAsync(MessagingTopology.EventsExchange, ExchangeType.Topic, durable: true);
        var queue = $"tests.outbox.{Guid.NewGuid():N}";
        await channel.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false);
        await channel.QueueBindAsync(queue, MessagingTopology.EventsExchange, DealStatusChangedIntegrationEvent.Name);
        return queue;
    }

    private async Task<List<DeliveredMessage>> DrainQueueAsync(string queue)
    {
        await using var connection = await ConnectAsync();
        await using var channel = await connection.CreateChannelAsync();
        var messages = new List<DeliveredMessage>();

        while (await channel.BasicGetAsync(queue, autoAck: true) is { } result)
        {
            var statusChanged = JsonSerializer.Deserialize<DealStatusChangedIntegrationEvent>(result.Body.Span, JsonSerializerOptions.Web)!;
            messages.Add(new DeliveredMessage(result.BasicProperties.MessageId, result.BasicProperties.CorrelationId, statusChanged));
        }

        return messages;
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private sealed record OutboxRow(Guid Id, int Attempts, DateTime? ProcessedOnUtc, string? Error);

    private sealed record DeliveredMessage(string? MessageId, string? CorrelationId, DealStatusChangedIntegrationEvent Event);

    private sealed class ManualTimeProvider(DateTime utcNow) : TimeProvider
    {
        private DateTime _utcNow = utcNow;

        public void Advance(TimeSpan by) => _utcNow += by;

        public override DateTimeOffset GetUtcNow() => new(_utcNow, TimeSpan.Zero);
    }
}
