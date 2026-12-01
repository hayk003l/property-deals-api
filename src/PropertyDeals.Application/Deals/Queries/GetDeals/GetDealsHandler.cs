using MediatR;
using Microsoft.EntityFrameworkCore;
using PropertyDeals.Application.Abstractions;
using PropertyDeals.Application.Common.Paging;
using PropertyDeals.Domain.Enums;

namespace PropertyDeals.Application.Deals.Queries.GetDeals;

public sealed class GetDealsHandler(IAppDbContext dbContext, ICurrentUser currentUser) : IRequestHandler<GetDealsQuery, PagedResult<DealSummaryDto>>

{
    public async Task<PagedResult<DealSummaryDto>> Handle(GetDealsQuery request, CancellationToken cancellationToken)
    {
        var query = dbContext.Deals.AsNoTracking();

        var userId = currentUser.UserId;

        if (currentUser.Role != RolesEnum.Admin)
        {
            query = query.VisibleTo(userId);
        }

        if (request.Status is not null)
        {
            query = query.Where(d => d.Status == request.Status);
        }

        return await query
            .OrderByDescending(d => d.Id)
            .Select(d => new DealSummaryDto(d.Id,
            d.PropertyId,
            dbContext.Properties.Where(p => p.Id == d.PropertyId).Select(p => p.Address.City + ", " + p.Address.Street).First(),
            d.Status,
            d.ClosingDate,
            d.DealParticipants.Where(p => p.UserId == userId).Select(p => (ParticipantRoleEnum?)p.Role).FirstOrDefault()))
            .ToPagedResultAsync(request.Page, request.PageSize, cancellationToken);
    }
}
