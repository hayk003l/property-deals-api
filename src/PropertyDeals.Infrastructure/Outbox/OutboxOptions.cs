using System.ComponentModel.DataAnnotations;

namespace PropertyDeals.Infrastructure.Outbox;

public sealed class OutboxOptions
{
    public const string SectionName = "Outbox";

    public bool Enabled { get; init; } = true;
    [Range(1, 60)] public int PollingIntervalSeconds { get; init; } = 2;
    [Range(1, 100)] public int BatchSize { get; init; } = 20;

}
