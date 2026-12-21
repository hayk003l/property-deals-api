using System.Text.Json;
using Microsoft.Extensions.Options;
using PropertyDeals.Contracts;
using PropertyDeals.Contracts.Deals;
using PropertyDeals.NotificationWorker.Deduplication;
using PropertyDeals.NotificationWorker.Notifications;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;

namespace PropertyDeals.NotificationWorker.Messaging;

public sealed class DealStatusChangedConsumer(
    IOptions<RabbitMqOptions> options,
    IProcessedMessageStore processedMessages,
    INotificationSender notificationSender,
    ILogger<DealStatusChangedConsumer> logger) : BackgroundService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan ConnectRetryDelay = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var connection = await ConnectAsync(stoppingToken);
        if (connection is null)
        {
            return;
        }

        await using (connection)
        await using (var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken))
        {
            await DeclareTopologyAsync(channel, stoppingToken);
            await channel.BasicQosAsync(prefetchSize: 0, prefetchCount: NotificationTopology.Prefetch, global: false, stoppingToken);

            var consumer = new AsyncEventingBasicConsumer(channel);
            consumer.ReceivedAsync += (_, delivery) => HandleAsync(channel, delivery);
            await channel.BasicConsumeAsync(NotificationTopology.Queue, autoAck: false, consumer, stoppingToken);

            logger.LogInformation("Consuming {Queue}.", NotificationTopology.Queue);

            try
            {
                await Task.Delay(Timeout.Infinite, stoppingToken);
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    private async Task<IConnection?> ConnectAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        var factory = new ConnectionFactory
        {
            HostName = settings.HostName,
            Port = settings.Port,
            UserName = settings.UserName,
            Password = settings.Password,
            VirtualHost = settings.VirtualHost,
            ClientProvidedName = "property-deals-notification-worker",
            AutomaticRecoveryEnabled = true,
            TopologyRecoveryEnabled = true
        };

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                return await factory.CreateConnectionAsync(stoppingToken);
            }
            catch (BrokerUnreachableException exception)
            {
                logger.LogWarning(exception, "RabbitMQ is not reachable; retrying in {Delay}.", ConnectRetryDelay);
                await Task.Delay(ConnectRetryDelay, stoppingToken);
            }
        }

        return null;
    }

    private static async Task DeclareTopologyAsync(IChannel channel, CancellationToken cancellationToken)
    {
        await channel.ExchangeDeclareAsync(MessagingTopology.EventsExchange,
            ExchangeType.Topic,
            durable: true,
            cancellationToken: cancellationToken);

        await channel.ExchangeDeclareAsync(NotificationTopology.DeadLetterExchange,
            ExchangeType.Direct,
            durable: true,
            cancellationToken: cancellationToken);

        await channel.QueueDeclareAsync(NotificationTopology.DeadLetterQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: new Dictionary<string, object?> { ["x-queue-type"] = "quorum" },
            cancellationToken: cancellationToken);

        await channel.QueueBindAsync(NotificationTopology.DeadLetterQueue,
            NotificationTopology.DeadLetterExchange,
            NotificationTopology.Queue,
            cancellationToken: cancellationToken);

        await channel.QueueDeclareAsync(NotificationTopology.Queue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: new Dictionary<string, object?>
            {
                ["x-queue-type"] = "quorum",
                ["x-delivery-limit"] = NotificationTopology.DeliveryLimit,
                ["x-dead-letter-exchange"] = NotificationTopology.DeadLetterExchange,
                ["x-dead-letter-routing-key"] = NotificationTopology.Queue,
                ["x-dead-letter-strategy"] = "at-least-once",
                ["x-overflow"] = "reject-publish"
            },
            cancellationToken: cancellationToken);

        await channel.QueueBindAsync(NotificationTopology.Queue,
            MessagingTopology.EventsExchange,
            DealStatusChangedIntegrationEvent.Name,
            cancellationToken: cancellationToken);
    }

    private async Task HandleAsync(IChannel channel, BasicDeliverEventArgs delivery)
    {
        using var scope = logger.BeginScope("CorrelationId:{CorrelationId}", delivery.BasicProperties.CorrelationId);

        var messageId = delivery.BasicProperties.MessageId;
        var statusChanged = TryRead(delivery);

        if (string.IsNullOrWhiteSpace(messageId) || statusChanged is null)
        {
            logger.LogError("Unreadable message {MessageId} on {Queue}; moving it to the dead-letter queue.",
                messageId, NotificationTopology.Queue);
            await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: false);
            return;
        }

        try
        {
            if (await processedMessages.IsProcessedAsync(messageId))
            {
                logger.LogInformation("Message {MessageId} was already handled; skipping it.", messageId);
            }
            else
            {
                await notificationSender.SendAsync(statusChanged, CancellationToken.None);
                await processedMessages.MarkProcessedAsync(messageId);
            }

            await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Handling message {MessageId} failed (delivery {Delivery}); it will be retried.",
                messageId, DeliveryCount(delivery) + 1);
            await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: true);
        }
    }

    private static DealStatusChangedIntegrationEvent? TryRead(BasicDeliverEventArgs delivery)
    {
        try
        {
            return JsonSerializer.Deserialize<DealStatusChangedIntegrationEvent>(delivery.Body.Span, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static long DeliveryCount(BasicDeliverEventArgs delivery) =>
        delivery.BasicProperties.Headers?.TryGetValue("x-delivery-count", out var count) == true && count is long value
            ? value
            : 0;
}
