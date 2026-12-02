using PropertyDeals.Domain.Enums;

namespace PropertyDeals.API.Models;

public sealed record MeResponse(int UserId, RolesEnum Role);
