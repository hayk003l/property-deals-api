using MediatR;

namespace PropertyDeals.Application.Deals.Commands.CreateDeal;

public sealed record CreateDealCommand(int PropertyId) : IRequest<int>;
