using System.ComponentModel.DataAnnotations;

namespace PropertyDeals.NotificationWorker.Messaging;

public sealed class RabbitMqOptions
{
    public const string SectionName = "RabbitMq";

    [Required] public string HostName { get; init; } = null!;
    [Required] public string UserName { get; init; } = null!;
    [Required] public string Password { get; init; } = null!;
    public int Port { get; init; } = 5672;
    public string VirtualHost { get; init; } = "/";
}
