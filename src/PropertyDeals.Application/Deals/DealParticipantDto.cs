using PropertyDeals.Domain.Enums;

namespace PropertyDeals.Application.Deals;

public sealed record DealParticipantDto(int UserId, ParticipantRoleEnum Role);
