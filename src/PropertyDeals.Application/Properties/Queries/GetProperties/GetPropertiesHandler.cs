using System.Diagnostics;
using MediatR;
using Microsoft.EntityFrameworkCore;
using PropertyDeals.Application.Abstractions;
using PropertyDeals.Application.Caching;
using PropertyDeals.Application.Common.Paging;

namespace PropertyDeals.Application.Properties.Queries.GetProperties;

public sealed class GetPropertiesHandler(IAppDbContext dbContext, ICache cache) : IRequestHandler<GetPropertiesQuery, PagedResult<PropertyDto>>
{
    public async Task<PagedResult<PropertyDto>> Handle(GetPropertiesQuery request, CancellationToken cancellationToken)
    {
        var version = await cache.GetVersionAsync(PropertyCacheKeys.ListVersion, cancellationToken);
        var key = PropertyCacheKeys.List(version, request);

        var cached = await cache.GetAsync<PagedResult<PropertyDto>>(key, cancellationToken);
        if (cached is not null)
        {
            return cached;
        }

        var result = await QueryAsync(request, cancellationToken);

        await cache.SetAsync(key, result, PropertyCacheKeys.ListTtl, cancellationToken);

        return result;
    }

    private async Task<PagedResult<PropertyDto>> QueryAsync(GetPropertiesQuery request, CancellationToken cancellationToken)
    {
        var query = dbContext.Properties.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(request.City))
        {
            var city = request.City.ToLowerInvariant();
            query = query.Where(p => p.Address.City.ToLower() == city);
        }

        if (!string.IsNullOrWhiteSpace(request.Country))
        {
            var country = request.Country.ToUpperInvariant();
            query = query.Where(p => p.Address.Country == country);
        }

        if (request.Type is not null)
        {
            query = query.Where(p => p.Type == request.Type);
        }

        if (!string.IsNullOrWhiteSpace(request.Currency))
        {
            var currency = request.Currency.ToUpperInvariant();
            query = query.Where(p => p.Price.Currency == currency);
        }

        if (request.MinPrice is not null)
        {
            query = query.Where(p => p.Price.Amount >= request.MinPrice);
        }

        if (request.MaxPrice is not null)
        {
            query = query.Where(p => p.Price.Amount <= request.MaxPrice);
        }

        if (request.MinBedrooms is not null)
        {
            query = query.Where(p => p.Bedrooms >= request.MinBedrooms);
        }

        query = request.Sort switch
        {
            null or "id" => query.OrderBy(p => p.Id),
            "price" => query.OrderBy(p => p.Price.Amount).ThenBy(p => p.Id),
            "-price" => query.OrderByDescending(p => p.Price.Amount).ThenBy(p => p.Id),
            "bedrooms" => query.OrderBy(p => p.Bedrooms).ThenBy(p => p.Id),
            "-bedrooms" => query.OrderByDescending(p => p.Bedrooms).ThenBy(p => p.Id),
            _ => throw new UnreachableException()
        };

        return await query
            .Select(PropertyDto.Projection)
            .ToPagedResultAsync(request.Page, request.PageSize, cancellationToken);
    }
}
