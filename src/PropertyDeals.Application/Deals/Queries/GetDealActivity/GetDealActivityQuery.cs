using MediatR;
using PropertyDeals.Application.Common.Paging;

namespace PropertyDeals.Application.Deals.Queries.GetDealActivity;

public sealed record GetDealActivityQuery(int DealId, int Page = 1, int PageSize = PagingExtensions.DefaultPageSize)
    : IRequest<PagedResult<DealActivityDto>>;
