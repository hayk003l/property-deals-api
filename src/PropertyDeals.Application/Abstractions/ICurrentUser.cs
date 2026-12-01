using PropertyDeals.Domain.Enums;

namespace PropertyDeals.Application.Abstractions;

public interface ICurrentUser
{
    int UserId { get; }
    RolesEnum Role { get; }
}
