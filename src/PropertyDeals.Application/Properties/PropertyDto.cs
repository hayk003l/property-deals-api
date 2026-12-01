using System.Linq.Expressions;
using PropertyDeals.Domain.Entities;
using PropertyDeals.Domain.Enums;

namespace PropertyDeals.Application.Properties;

public record PropertyDto(int Id,
    string Street,
    string City,
    string? State,
    string ZipCode,
    string Country,
    PropertyTypeEnum Type,
    decimal PriceAmount,
    string Currency,
    int Bedrooms,
    int ListedById)
{
    public static readonly Expression<Func<Property, PropertyDto>> Projection = p =>
        new PropertyDto(p.Id,
            p.Address.Street,
            p.Address.City,
            p.Address.State,
            p.Address.ZipCode,
            p.Address.Country,
            p.Type,
            p.Price.Amount,
            p.Price.Currency,
            p.Bedrooms,
            p.ListedById);
}
