using MediatR;
using PropertyDeals.Application.Abstractions;

namespace PropertyDeals.Application.Deals.Commands.RemoveParticipant;

public sealed class RemoveParticipantHandler(IAppDbContext dbContext,
    ICurrentUser currentUser,
    TimeProvider timeProvider) : IRequestHandler<RemoveParticipantCommand>
{
    public async Task Handle(RemoveParticipantCommand request, CancellationToken cancellationToken)
    {
        var removingUserId = currentUser.UserId;

        var deal = await dbContext.Deals.GetForListingAgentAsync(request.DealId, removingUserId, cancellationToken);

        deal.RemoveParticipant(request.UserId, removingUserId, timeProvider.GetUtcNow().UtcDateTime);

        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
