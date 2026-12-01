using PropertyDeals.Domain.Entities;

namespace PropertyDeals.Application.Deals;

public static class DealQueryExtensions
{
    public static IQueryable<Deal> VisibleTo(this IQueryable<Deal> deals, int userId) =>
        deals.Where(d => d.DealParticipants.Any(p => p.UserId == userId));
}
