using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using PropertyDeals.Application.Common.Behaviors;

namespace PropertyDeals.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services, string? mediatRLicenseKey)
    {
        var assembly = typeof(DependencyInjection).Assembly;

        services.AddMediatR(configurations =>
        {
            configurations.LicenseKey = mediatRLicenseKey;
            configurations.RegisterServicesFromAssembly(assembly);
            configurations.AddOpenBehavior(typeof(LoggingBehavior<,>));
            configurations.AddOpenBehavior(typeof(ValidationBehavior<,>));
        });

        services.AddValidatorsFromAssembly(assembly);

        return services;
    }

}
