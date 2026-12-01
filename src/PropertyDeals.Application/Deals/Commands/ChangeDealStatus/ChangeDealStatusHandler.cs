using MediatR;
using Microsoft.EntityFrameworkCore;
using PropertyDeals.Application.Abstractions;
using PropertyDeals.Application.Common.Exceptions;
using PropertyDeals.Domain.Enums;

namespace PropertyDeals.Application.Deals.Commands.ChangeDealStatus;

public sealed class ChangeDealStatusHandler(IAppDbContext dbContext, ICurrentUser currentUser, TimeProvider timeProvider) : IRequestHandler<ChangeDealStatusCommand>
{
    public async Task Handle(ChangeDealStatusCommand request, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId;

        var deal = await dbContext.Deals
            .Include(d => d.DealParticipants)
            .VisibleTo(userId)
            .FirstOrDefaultAsync(d => d.Id == request.DealId, cancellationToken)
            ?? throw new NotFoundException("Deal", request.DealId);

        if (!deal.DealParticipants.Any(d => d.UserId == userId && d.Role == ParticipantRoleEnum.ListingAgent))
        {
            throw new ForbiddenException("Deal", request.DealId);
        }

        deal.ChangeStatus(request.Status, userId, timeProvider.GetUtcNow().UtcDateTime, request.ClosingDate);

        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
