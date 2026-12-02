using MediatR;
using PropertyDeals.Domain.Enums;

namespace PropertyDeals.Application.Deals.Commands.ChangeDealStatus;

public sealed record ChangeDealStatusCommand(int DealId, DealStatusEnum Status, DateOnly? ClosingDate) : IRequest;

