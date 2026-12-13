using MediatR;
using Microsoft.EntityFrameworkCore;
using PropertyDeals.Application.Abstractions;
using PropertyDeals.Application.Caching;
using PropertyDeals.Application.Common.Exceptions;

namespace PropertyDeals.Application.Properties.Queries.GetPropertyById;

public sealed class GetPropertyByIdHandler(IAppDbContext dbContext, ICache cache) : IRequestHandler<GetPropertyByIdQuery, PropertyDto>
{
    public async Task<PropertyDto> Handle(GetPropertyByIdQuery request, CancellationToken cancellationToken)
    {
        var key = PropertyCacheKeys.Details(request.Id);

        var cached = await cache.GetAsync<PropertyDto>(key, cancellationToken);
        if (cached is not null)
        {
            return cached;
        }

        var property = await dbContext.Properties
            .AsNoTracking()
            .Where(p => p.Id == request.Id)
            .Select(PropertyDto.Projection)
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException("Property", request.Id);

        await cache.SetAsync(key, property, PropertyCacheKeys.DetailsTtl, cancellationToken);

        return property;
    }
}
