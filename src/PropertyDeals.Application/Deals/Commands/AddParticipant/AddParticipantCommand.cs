using MediatR;
using PropertyDeals.Domain.Enums;

namespace PropertyDeals.Application.Deals.Commands.AddParticipant;

public sealed record AddParticipantCommand(int DealId, int UserId, ParticipantRoleEnum Role) : IRequest;
