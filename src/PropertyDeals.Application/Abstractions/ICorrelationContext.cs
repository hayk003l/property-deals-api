namespace PropertyDeals.Application.Abstractions;

public interface ICorrelationContext
{
    string? CorrelationId { get; }
}
