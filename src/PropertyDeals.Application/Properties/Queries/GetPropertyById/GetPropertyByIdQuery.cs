using MediatR;

namespace PropertyDeals.Application.Properties.Queries.GetPropertyById;

public sealed record GetPropertyByIdQuery(int Id) : IRequest<PropertyDto>;

