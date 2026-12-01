using FluentValidation;
using PropertyDeals.Application.Common.Paging;

namespace PropertyDeals.Application.Deals.Queries.GetDealActivity;

public sealed class GetDealActivityValidator : AbstractValidator<GetDealActivityQuery>
{
    public GetDealActivityValidator()
    {
        RuleFor(x => x.DealId).GreaterThan(0);

        RuleFor(x => x.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.PageSize).InclusiveBetween(1, PagingExtensions.MaxPageSize);
    }
}
