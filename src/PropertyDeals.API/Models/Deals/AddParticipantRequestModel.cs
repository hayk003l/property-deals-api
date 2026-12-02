using PropertyDeals.Domain.Enums;

namespace PropertyDeals.API.Models.Deals;

public sealed record AddParticipantRequestModel(int UserId, ParticipantRoleEnum Role);
