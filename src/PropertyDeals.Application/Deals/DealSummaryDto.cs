using PropertyDeals.Domain.Enums;

namespace PropertyDeals.Application.Deals;

public sealed record DealSummaryDto(int Id,
    int PropertyId,
    string PropertyAddress,
    DealStatusEnum Status,
    DateOnly? ClosingDate,
    ParticipantRoleEnum? MyRole);
