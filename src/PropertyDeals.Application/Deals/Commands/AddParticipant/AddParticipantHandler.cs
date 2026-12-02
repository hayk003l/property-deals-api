using MediatR;
using Microsoft.EntityFrameworkCore;
using PropertyDeals.Application.Abstractions;
using PropertyDeals.Application.Common.Exceptions;
using PropertyDeals.Domain.Enums;

namespace PropertyDeals.Application.Deals.Commands.AddParticipant;

public sealed class AddParticipantHandler(IAppDbContext dbContext,
    ICurrentUser currentUser,
    TimeProvider timeProvider) : IRequestHandler<AddParticipantCommand>
{
    public async Task Handle(AddParticipantCommand request, CancellationToken cancellationToken)
    {
        var addingUserId = currentUser.UserId;

        var deal = await dbContext.Deals.GetForListingAgentAsync(request.DealId, addingUserId, cancellationToken);

        // The domain needs the user's account role to check it fits the participant role.
        var userRole = await dbContext.Users
            .Where(u => u.Id == request.UserId)
            .Select(u => (RolesEnum?)u.Role)
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException("User", request.UserId);

        deal.AddParticipant(request.UserId, userRole, request.Role, addingUserId, timeProvider.GetUtcNow().UtcDateTime);

        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
