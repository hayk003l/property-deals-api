using System.Runtime.CompilerServices;

namespace PropertyDeals.Infrastructure.Outbox;

public class OutboxMessage
{
    public const int ErrorMaxLength = 2000;
    public const int TypeMaxLength = 200;
    public const int CorrelationIdMaxLength = 64;
    public static readonly TimeSpan MaxRetryDelay = TimeSpan.FromMinutes(5);

    public Guid Id { get; private set; }
    public string Type { get; private set; } = null!;
    public string Payload { get; private set; } = null!;
    public DateTime OccurredOnUtc { get; private set; }
    public DateTime? ProcessedOnUtc { get; private set; }
    public int Attempts { get; private set; }
    public string? Error { get; private set; }
    public DateTime? NextAttemptOnUtc { get; private set; }
    public string? CorrelationId { get; private set; }

    private OutboxMessage() { }

    public bool CanRetry => ProcessedOnUtc is null;

    public static OutboxMessage Create(Guid id, string type, string payload, DateTime occurredOnUtc, string? correlationId = null)
    {
        EnsureUtc(occurredOnUtc);

        if (id == Guid.Empty)
        {
            throw new ArgumentException("Id cannot be empty.", nameof(id));
        }

        if (string.IsNullOrWhiteSpace(type))
        {
            throw new ArgumentException("Type cannot be empty or whitespace.", nameof(type));
        }

        type = type.Trim();

        if (type.Length > TypeMaxLength)
        {
            throw new ArgumentException($"Type cannot be longer than {TypeMaxLength} characters.", nameof(type));
        }

        if (string.IsNullOrWhiteSpace(payload))
        {
            throw new ArgumentException("Payload cannot be empty or whitespace.", nameof(payload));
        }

        if (correlationId is { Length: > CorrelationIdMaxLength })
        {
            throw new ArgumentException($"CorrelationId cannot be longer than {CorrelationIdMaxLength} characters.", nameof(correlationId));
        }

        return new OutboxMessage
        {
            Id = id,
            Type = type,
            Payload = payload,
            OccurredOnUtc = occurredOnUtc,
            CorrelationId = string.IsNullOrWhiteSpace(correlationId) ? null : correlationId
        };
    }

    public void MarkProcessed(DateTime utcNow)
    {
        EnsureUtc(utcNow);

        ProcessedOnUtc = utcNow;
        Error = null;
    }

    public void MarkFailed(string error, DateTime utcNow)
    {
        EnsureUtc(utcNow);

        error = string.IsNullOrWhiteSpace(error) ? "Unknown error." : error.Trim();
        Error = error.Length > ErrorMaxLength ? error[..ErrorMaxLength] : error;
        Attempts++;
        NextAttemptOnUtc = utcNow + RetryDelay(Attempts);
    }

    public static TimeSpan RetryDelay(int attempts) =>
        TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempts), MaxRetryDelay.TotalSeconds));

    private static void EnsureUtc(DateTime value, [CallerArgumentExpression(nameof(value))] string? paramName = null)
    {
        if (value.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException($"{paramName} must be a UTC time, but its Kind is {value.Kind}.", paramName);
        }
    }
}
