using PropertyDeals.Domain.Enums;

namespace PropertyDeals.Application.Deals;

public sealed record DealActivityDto(long Id,
    ActivityActionEnum Action,
    int UserId,
    string Details,
    DateTime OccurredOnUtc);
