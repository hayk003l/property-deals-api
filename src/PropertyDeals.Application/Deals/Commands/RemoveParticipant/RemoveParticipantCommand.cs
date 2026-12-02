using MediatR;

namespace PropertyDeals.Application.Deals.Commands.RemoveParticipant;

public sealed record RemoveParticipantCommand(int DealId, int UserId) : IRequest;

