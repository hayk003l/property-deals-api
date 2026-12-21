using PropertyDeals.Infrastructure.Outbox;

namespace PropertyDeals.Infrastructure.Tests.Outbox;

public class OutboxMessageTests
{
    private const string Type = "DealStatusChanged";
    private const string Payload = "{\"dealId\":1}";

    private static readonly DateTime Now = new(2026, 1, 15, 10, 0, 0, DateTimeKind.Utc);

    private static DateTime NowAs(DateTimeKind kind) => DateTime.SpecifyKind(Now, kind);

    private static OutboxMessage NewMessage() => OutboxMessage.Create(Guid.NewGuid(), Type, Payload, Now);

    [Fact]
    public void Create_WithValidInput_StartsPendingWithNoAttempts()
    {
        var id = Guid.NewGuid();

        var message = OutboxMessage.Create(id, Type, Payload, Now);

        Assert.Equal(id, message.Id);
        Assert.Equal(Type, message.Type);
        Assert.Equal(Payload, message.Payload);
        Assert.Equal(Now, message.OccurredOnUtc);
        Assert.Null(message.ProcessedOnUtc);
        Assert.Equal(0, message.Attempts);
        Assert.Null(message.Error);
        Assert.True(message.CanRetry);
        Assert.Null(message.CorrelationId);
    }

    [Fact]
    public void Create_WithACorrelationId_KeepsIt()
    {
        var message = OutboxMessage.Create(Guid.NewGuid(), Type, Payload, Now, "request-1");

        Assert.Equal("request-1", message.CorrelationId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_WithABlankCorrelationId_StoresNull(string correlationId)
    {
        var message = OutboxMessage.Create(Guid.NewGuid(), Type, Payload, Now, correlationId);

        Assert.Null(message.CorrelationId);
    }

    [Fact]
    public void Create_WithATooLongCorrelationId_Throws()
    {
        var correlationId = new string('a', OutboxMessage.CorrelationIdMaxLength + 1);

        Assert.Throws<ArgumentException>(() => OutboxMessage.Create(Guid.NewGuid(), Type, Payload, Now, correlationId));
    }

    [Fact]
    public void Create_TrimsType()
    {
        var message = OutboxMessage.Create(Guid.NewGuid(), "  DealStatusChanged  ", Payload, Now);

        Assert.Equal(Type, message.Type);
    }

    [Fact]
    public void Create_WithEmptyId_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => OutboxMessage.Create(Guid.Empty, Type, Payload, Now));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_WithMissingType_ThrowsArgumentException(string? type)
    {
        Assert.Throws<ArgumentException>(() => OutboxMessage.Create(Guid.NewGuid(), type!, Payload, Now));
    }

    [Fact]
    public void Create_WithTypeAtMaxLength_Succeeds()
    {
        var type = new string('a', OutboxMessage.TypeMaxLength);

        var message = OutboxMessage.Create(Guid.NewGuid(), type, Payload, Now);

        Assert.Equal(type, message.Type);
    }

    [Fact]
    public void Create_WithTypeAboveMaxLength_ThrowsArgumentException()
    {
        var type = new string('a', OutboxMessage.TypeMaxLength + 1);

        Assert.Throws<ArgumentException>(() => OutboxMessage.Create(Guid.NewGuid(), type, Payload, Now));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_WithMissingPayload_ThrowsArgumentException(string? payload)
    {
        Assert.Throws<ArgumentException>(() => OutboxMessage.Create(Guid.NewGuid(), Type, payload!, Now));
    }

    [Theory]
    [InlineData(DateTimeKind.Local)]
    [InlineData(DateTimeKind.Unspecified)]
    public void Create_WithNonUtcTime_ThrowsArgumentExceptionNamingTheParameter(DateTimeKind kind)
    {
        var exception = Assert.Throws<ArgumentException>(
            () => OutboxMessage.Create(Guid.NewGuid(), Type, Payload, NowAs(kind)));

        Assert.Equal("occurredOnUtc", exception.ParamName);
    }

    [Fact]
    public void MarkProcessed_SetsProcessedTimeAndStopsRetries()
    {
        var message = NewMessage();
        var processedAt = Now.AddSeconds(5);

        message.MarkProcessed(processedAt);

        Assert.Equal(processedAt, message.ProcessedOnUtc);
        Assert.False(message.CanRetry);
    }

    [Fact]
    public void MarkProcessed_AfterFailure_ClearsError()
    {
        var message = NewMessage();
        message.MarkFailed("RabbitMQ unavailable", Now);

        message.MarkProcessed(Now);

        Assert.Null(message.Error);
        Assert.Equal(1, message.Attempts);
    }

    [Theory]
    [InlineData(DateTimeKind.Local)]
    [InlineData(DateTimeKind.Unspecified)]
    public void MarkProcessed_WithNonUtcTime_ThrowsAndStaysPending(DateTimeKind kind)
    {
        var message = NewMessage();

        Assert.Throws<ArgumentException>(() => message.MarkProcessed(NowAs(kind)));

        Assert.Null(message.ProcessedOnUtc);
    }

    [Fact]
    public void MarkFailed_StoresTrimmedErrorAndCountsAttempt()
    {
        var message = NewMessage();

        message.MarkFailed("  RabbitMQ unavailable  ", Now);

        Assert.Equal("RabbitMQ unavailable", message.Error);
        Assert.Equal(1, message.Attempts);
        Assert.Null(message.ProcessedOnUtc);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void MarkFailed_WithMissingError_StoresUnknownErrorAndCountsAttempt(string? error)
    {
        var message = NewMessage();

        message.MarkFailed(error!, Now);

        Assert.Equal("Unknown error.", message.Error);
        Assert.Equal(1, message.Attempts);
    }

    [Fact]
    public void MarkFailed_WithErrorAboveMaxLength_TruncatesAndCountsAttempt()
    {
        var message = NewMessage();

        message.MarkFailed(new string('x', OutboxMessage.ErrorMaxLength + 500), Now);

        Assert.Equal(OutboxMessage.ErrorMaxLength, message.Error!.Length);
        Assert.Equal(1, message.Attempts);
    }

    [Fact]
    public void Create_HasNoScheduledAttempt()
    {
        Assert.Null(NewMessage().NextAttemptOnUtc);
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 4)]
    [InlineData(3, 8)]
    [InlineData(5, 32)]
    [InlineData(8, 256)]
    public void MarkFailed_SchedulesNextAttemptWithExponentialBackOff(int failures, int expectedDelaySeconds)
    {
        var message = NewMessage();
        var failedAt = Now;

        for (var i = 0; i < failures; i++)
        {
            failedAt = Now.AddMinutes(i);
            message.MarkFailed("boom", failedAt);
        }

        Assert.Equal(failures, message.Attempts);
        Assert.Equal(failedAt.AddSeconds(expectedDelaySeconds), message.NextAttemptOnUtc);
    }

    [Theory]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(50)]
    public void MarkFailed_NeverWaitsLongerThanTheMaximumDelay(int failures)
    {
        var message = NewMessage();

        for (var i = 0; i < failures; i++)
        {
            message.MarkFailed("boom", Now);
        }

        Assert.Equal(Now + OutboxMessage.MaxRetryDelay, message.NextAttemptOnUtc);
    }

    [Fact]
    public void CanRetry_AfterManyFailures_IsStillTrue()
    {
        var message = NewMessage();

        for (var i = 0; i < 100; i++)
        {
            message.MarkFailed("RabbitMQ unavailable", Now);
        }

        Assert.True(message.CanRetry);
        Assert.Null(message.ProcessedOnUtc);
    }

    [Theory]
    [InlineData(DateTimeKind.Local)]
    [InlineData(DateTimeKind.Unspecified)]
    public void MarkFailed_WithNonUtcTime_ThrowsAndChangesNothing(DateTimeKind kind)
    {
        var message = NewMessage();

        Assert.Throws<ArgumentException>(() => message.MarkFailed("boom", NowAs(kind)));

        Assert.Equal(0, message.Attempts);
        Assert.Null(message.Error);
        Assert.Null(message.NextAttemptOnUtc);
    }
}
