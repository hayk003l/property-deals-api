using MediatR;
using PropertyDeals.Application.Common.Paging;
using PropertyDeals.Domain.Enums;

namespace PropertyDeals.Application.Deals.Queries.GetDeals;

public sealed record GetDealsQuery(DealStatusEnum? Status, int Page = 1, int PageSize = PagingExtensions.DefaultPageSize)
    : IRequest<PagedResult<DealSummaryDto>>;
