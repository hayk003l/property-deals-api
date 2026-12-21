using PropertyDeals.Application.Abstractions;

namespace PropertyDeals.API.Correlation;

public sealed class CorrelationContext : ICorrelationContext
{
    public string? CorrelationId { get; set; }
}
