using MediatR;
using Microsoft.EntityFrameworkCore;
using PropertyDeals.Application.Abstractions;
using PropertyDeals.Application.Common.Exceptions;
using PropertyDeals.Domain.Entities;
using PropertyDeals.Domain.Enums;

namespace PropertyDeals.Application.Deals.Commands.CreateDeal;

public sealed class CreateDealHandler(IAppDbContext dbContext,
    ICurrentUser currentUser,
    TimeProvider timeProvider) : IRequestHandler<CreateDealCommand, int>
{
    public async Task<int> Handle(CreateDealCommand request, CancellationToken cancellationToken)
    {
        if (!await dbContext.Properties.AnyAsync(p => p.Id == request.PropertyId, cancellationToken))
        {
            throw new NotFoundException("Property", request.PropertyId);
        }

        var hasOpenDeal = await dbContext.Deals.AnyAsync(d =>
            d.PropertyId == request.PropertyId &&
            d.Status != DealStatusEnum.Closed &&
            d.Status != DealStatusEnum.Cancelled, cancellationToken);

        if (hasOpenDeal)
        {
            throw new ConflictException("deal.property_has_open_deal", $"Property {request.PropertyId} already has an open deal.");
        }

        var userId = currentUser.UserId;
        var userRole = currentUser.Role;

        var deal = Deal.Create(request.PropertyId, userId, userRole, timeProvider.GetUtcNow().UtcDateTime);

        dbContext.Deals.Add(deal);
        await dbContext.SaveChangesAsync(cancellationToken);

        return deal.Id;
    }
}
