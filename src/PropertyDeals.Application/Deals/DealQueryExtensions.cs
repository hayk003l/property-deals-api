using Microsoft.EntityFrameworkCore;
using PropertyDeals.Application.Abstractions;
using PropertyDeals.Application.Common.Exceptions;
using PropertyDeals.Domain.Entities;
using PropertyDeals.Domain.Enums;
using PropertyDeals.Domain.Exceptions.Deals;

namespace PropertyDeals.Application.Deals;

public static class DealQueryExtensions
{
    public static IQueryable<Deal> VisibleTo(this IQueryable<Deal> deals, int userId) =>
        deals.Where(d => d.DealParticipants.Any(p => p.UserId == userId));

    /// <summary>
    /// Read visibility: admins see every deal, everyone else only deals they participate in.
    /// </summary>
    public static IQueryable<Deal> VisibleTo(this IQueryable<Deal> deals, ICurrentUser user) =>
        user.Role == RolesEnum.Admin ? deals : deals.VisibleTo(user.UserId);

    /// <summary>
    /// Loads a deal (with participants) that <paramref name="userId"/> may modify.
    /// Not a participant or unknown id → 404; a participant who isn't the listing agent → 403.
    /// </summary>
    public static async Task<Deal> GetForListingAgentAsync(this IQueryable<Deal> deals,
        int dealId,
        int userId,
        CancellationToken cancellationToken)
    {
        var deal = await deals
            .Include(d => d.DealParticipants)
            .VisibleTo(userId)
            .FirstOrDefaultAsync(d => d.Id == dealId, cancellationToken)
            ?? throw new NotFoundException("Deal", dealId);

        if (!deal.DealParticipants.Any(p => p.UserId == userId && p.Role == ParticipantRoleEnum.ListingAgent))
        {
            throw new ForbiddenException("Deal", dealId);
        }

        return deal;
    }

    public static async Task<Deal> GetForParticipantAsync(this IQueryable<Deal> deals,
        int dealId,
        int userId,
        CancellationToken cancellationToken) =>
        await deals
            .Include(d => d.DealParticipants)
            .VisibleTo(userId)
            .FirstOrDefaultAsync(d => d.Id == dealId, cancellationToken)
        ?? throw new NotFoundException("Deal", dealId);

    public static void EnsureOpen(this Deal deal)
    {
        if (deal.Status is DealStatusEnum.Closed or DealStatusEnum.Cancelled)
        {
            throw new DealNotEditableException(deal.Status);
        }
    }
}
