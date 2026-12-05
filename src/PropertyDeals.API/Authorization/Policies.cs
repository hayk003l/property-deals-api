using Microsoft.AspNetCore.Authorization;
using PropertyDeals.Domain.Enums;

namespace PropertyDeals.API.Authorization;

public static class Policies
{
    public const string CanCreateProperty = nameof(CanCreateProperty);
    public const string CanCreateDeal = nameof(CanCreateDeal);

    public static AuthorizationBuilder AddAppPolicies(this AuthorizationBuilder builder) => builder
        .AddPolicy(CanCreateProperty, p => p.RequireRole(nameof(RolesEnum.Agent), nameof(RolesEnum.Admin)))
        .AddPolicy(CanCreateDeal, p => p.RequireRole(nameof(RolesEnum.Agent)));
}
