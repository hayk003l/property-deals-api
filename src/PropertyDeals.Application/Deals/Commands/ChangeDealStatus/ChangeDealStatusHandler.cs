using MediatR;
using PropertyDeals.Application.Abstractions;

namespace PropertyDeals.Application.Deals.Commands.ChangeDealStatus;

public sealed class ChangeDealStatusHandler(IAppDbContext dbContext, ICurrentUser currentUser, TimeProvider timeProvider) : IRequestHandler<ChangeDealStatusCommand>
{
    public async Task Handle(ChangeDealStatusCommand request, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId;

        var deal = await dbContext.Deals.GetForListingAgentAsync(request.DealId, userId, cancellationToken);

        deal.ChangeStatus(request.Status, userId, timeProvider.GetUtcNow().UtcDateTime, request.ClosingDate);

        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
