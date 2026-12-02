using PropertyDeals.Domain.Enums;

namespace PropertyDeals.Application.Deals;

public sealed record DealDetailsDto(int Id,
    int PropertyId,
    string PropertyAddress,
    DealStatusEnum Status,
    DateOnly? ClosingDate,
    int CreatedBy,
    IReadOnlyList<DealParticipantDto> Participants);
