using MediatR;
using Microsoft.EntityFrameworkCore;
using PropertyDeals.Application.Abstractions;
using PropertyDeals.Application.Common.Exceptions;
using PropertyDeals.Application.Common.Paging;

namespace PropertyDeals.Application.Deals.Queries.GetDealActivity;

public sealed class GetDealActivityHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : IRequestHandler<GetDealActivityQuery, PagedResult<DealActivityDto>>
{
    public async Task<PagedResult<DealActivityDto>> Handle(GetDealActivityQuery request, CancellationToken cancellationToken)
    {
        // Check the deal first: a hidden deal must return 404, not an empty page.
        var canSeeDeal = await dbContext.Deals
            .VisibleTo(currentUser)
            .AnyAsync(d => d.Id == request.DealId, cancellationToken);

        if (!canSeeDeal)
        {
            throw new NotFoundException("Deal", request.DealId);
        }

        // Uses the (deal_id, occurred_on_utc) index. Id breaks ties between events saved together.
        return await dbContext.ActivityLogs
            .AsNoTracking()
            .Where(a => a.DealId == request.DealId)
            .OrderByDescending(a => a.OccurredOnUtc)
            .ThenByDescending(a => a.Id)
            .Select(a => new DealActivityDto(a.Id, a.Action, a.UserId, a.Details, a.OccurredOnUtc))
            .ToPagedResultAsync(request.Page, request.PageSize, cancellationToken);
    }
}
