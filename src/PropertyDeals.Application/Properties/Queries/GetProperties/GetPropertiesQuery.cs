using MediatR;
using PropertyDeals.Application.Common.Paging;
using PropertyDeals.Domain.Enums;

namespace PropertyDeals.Application.Properties.Queries.GetProperties;

public sealed record GetPropertiesQuery(string? City,
    string? Country,
    PropertyTypeEnum? Type,
    string? Currency,
    decimal? MinPrice,
    decimal? MaxPrice,
    int? MinBedrooms,
    string? Sort,
    int Page = 1,
    int PageSize = PagingExtensions.DefaultPageSize) : IRequest<PagedResult<PropertyDto>>
{
    public static readonly string[] AllowedSorts = ["id", "price", "-price", "bedrooms", "-bedrooms"];
}

