using MediatR;

namespace PropertyDeals.Application.Deals.Queries.GetDealById;

public sealed record GetDealByIdQuery(int Id) : IRequest<DealDetailsDto>;

