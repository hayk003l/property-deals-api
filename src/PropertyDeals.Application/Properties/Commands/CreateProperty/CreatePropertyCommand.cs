using MediatR;
using PropertyDeals.Domain.Enums;

namespace PropertyDeals.Application.Properties.Commands.CreateProperty;

public sealed record CreatePropertyCommand(string Street,
    string City,
    string? State,
    string ZipCode,
    string Country,
    PropertyTypeEnum Type,
    decimal PriceAmount,
    string Currency,
    int Bedrooms) : IRequest<int>;

