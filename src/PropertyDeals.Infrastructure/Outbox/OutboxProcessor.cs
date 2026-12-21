using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PropertyDeals.Infrastructure.Messaging;
using PropertyDeals.Infrastructure.Persistence;

namespace PropertyDeals.Infrastructure.Outbox;

public sealed class OutboxProcessor(AppDbContext dbContext,
    IMessagePublisher publisher,
    TimeProvider timeProvider,
    IOptions<OutboxOptions> options,
    ILogger<OutboxProcessor> logger)
{
    public async Task<int> ProcessBatchAsync(CancellationToken cancellationToken)
    {
        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        var batch = await dbContext.OutboxMessages
            .FromSql($"""
                SELECT * FROM outbox_messages
                WHERE processed_on_utc IS NULL AND (next_attempt_on_utc IS NULL OR next_attempt_on_utc <= {utcNow})
                ORDER BY occurred_on_utc
                LIMIT {options.Value.BatchSize}
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(cancellationToken);

        var count = 0;

        foreach (var message in batch)
        {
            using var scope = logger.BeginScope("CorrelationId:{CorrelationId}", message.CorrelationId);

            try
            {
                await publisher.PublishAsync(message.Id, message.Type, message.Payload, message.OccurredOnUtc,
                    message.CorrelationId, cancellationToken);
                message.MarkProcessed(utcNow);
                count++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                message.MarkFailed(ex.Message, utcNow);
                logger.LogWarning(ex, "Publishing outbox message {MessageId} failed (attempt {Attempts}).", message.Id, message.Attempts);
                break;
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return count;
    }
}
