using FluentValidation;
using PropertyDeals.Application.Common.Paging;

namespace PropertyDeals.Application.Deals.Queries.GetDeals;

public sealed class GetDealsValidator : AbstractValidator<GetDealsQuery>
{
    public GetDealsValidator()
    {
        RuleFor(x => x.Status).IsInEnum();

        RuleFor(x => x.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.PageSize).InclusiveBetween(1, PagingExtensions.MaxPageSize);
    }
}
