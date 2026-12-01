using PropertyDeals.Domain.Enums;

namespace PropertyDeals.API.Models.Deals;

public sealed record ChangeDealStatusRequestModel(DealStatusEnum Status, DateOnly? ClosingDate);
