using MediatR;
using Microsoft.EntityFrameworkCore;
using PropertyDeals.Application.Abstractions;
using PropertyDeals.Application.Common.Exceptions;

namespace PropertyDeals.Application.Properties.Queries.GetPropertyById;

public sealed class GetPropertyByIdHandler(IAppDbContext dbContext) : IRequestHandler<GetPropertyByIdQuery, PropertyDto>
{
    public async Task<PropertyDto> Handle(GetPropertyByIdQuery request, CancellationToken cancellationToken) =>
        await dbContext.Properties
            .AsNoTracking()
            .Where(p => p.Id == request.Id)
            .Select(PropertyDto.Projection)
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException("Property", request.Id);
}
