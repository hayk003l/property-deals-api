using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PropertyDeals.Application.Abstractions;
using PropertyDeals.Infrastructure.Authentication;
using PropertyDeals.Infrastructure.Messaging;
using PropertyDeals.Infrastructure.Outbox;
using PropertyDeals.Infrastructure.Persistence;
using PropertyDeals.Infrastructure.Storage;

namespace PropertyDeals.Infrastructure;

public static class DependencyInjection
{
    private const string ConnectionStringName = "PropertyDeals";

    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        bool isDevelopment)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException($"Connection string '{ConnectionStringName}' is not configured.");

        services.AddDbContext<AppDbContext>(options =>
        {
            options.UseNpgsql(connectionString).UseSnakeCaseNamingConvention();

            if (isDevelopment)
            {
                options.EnableSensitiveDataLogging().EnableDetailedErrors();
            }
        });

        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());

        services.AddSingleton(TimeProvider.System);

        services.AddSingleton<IPasswordHasher, PasswordHasher>();

        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<StorageOptions>()
            .Bind(configuration.GetSection(StorageOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart()
            .Validate(o => (o.AccessKey == null) == (o.SecretKey == null),
                "Storage:AccessKey and Storage:SecretKey must be set together.");

        services.AddOptions<RabbitMqOptions>()
            .Bind(configuration.GetSection(RabbitMqOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<OutboxOptions>()
            .Bind(configuration.GetSection(OutboxOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<ITokenService, TokenService>();

        services.AddSingleton(sp =>
            AmazonS3ClientFactory.Create(sp.GetRequiredService<IOptions<StorageOptions>>().Value));

        services.AddSingleton<IFileStorage, S3FileStorage>();

        services.AddSingleton<IMessagePublisher, RabbitMqPublisher>();

        services.AddScoped<OutboxProcessor>();

        if (configuration.GetValue(OutboxOptions.SectionName + ":Enabled", true))
        {
            services.AddHostedService<OutboxBackgroundService>();
        }

        return services;
    }
}
