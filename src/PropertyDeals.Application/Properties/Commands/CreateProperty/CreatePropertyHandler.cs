using MediatR;
using PropertyDeals.Application.Abstractions;
using PropertyDeals.Application.Caching;
using PropertyDeals.Domain.Entities;
using PropertyDeals.Domain.ValueObjects;

namespace PropertyDeals.Application.Properties.Commands.CreateProperty;

public sealed class CreatePropertyHandler(IAppDbContext dbContext,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
    ICache cache) :IRequestHandler<CreatePropertyCommand, int>
{
    public async Task<int> Handle(CreatePropertyCommand request, CancellationToken cancellationToken)
    {
        var address = Address.Create(request.Street, request.City, request.State, request.ZipCode, request.Country);
        var price = Money.Create(request.PriceAmount, request.Currency);

        var listedById = currentUser.UserId;

        var property = Property.Create(address, request.Type, price, request.Bedrooms, listedById, timeProvider.GetUtcNow().UtcDateTime);

        dbContext.Properties.Add(property);
        await dbContext.SaveChangesAsync(cancellationToken);

        await cache.IncrementVersionAsync(PropertyCacheKeys.ListVersion, cancellationToken);

        return property.Id;
    }
}
