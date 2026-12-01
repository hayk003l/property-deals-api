using FluentValidation;
using PropertyDeals.Application.Common.Paging;

namespace PropertyDeals.Application.Properties.Queries.GetProperties;

public sealed class GetPropertiesValidator : AbstractValidator<GetPropertiesQuery>
{
    public GetPropertiesValidator()
    {
        RuleFor(x => x.Currency).NotEmpty()
            .When(x => x.MaxPrice.HasValue || x.MinPrice.HasValue)
            .WithMessage("Currency is required when filtering by price.");
        RuleFor(x => x.MinPrice).LessThanOrEqualTo(x => x.MaxPrice).When(x => x.MaxPrice.HasValue && x.MinPrice.HasValue);

        RuleFor(x => x.MinBedrooms).GreaterThanOrEqualTo(0).When(x => x.MinBedrooms.HasValue);

        RuleFor(x => x.Currency).Length(3).When(x => !string.IsNullOrWhiteSpace(x.Currency));

        RuleFor(x => x.Country).Length(2).When(x => !string.IsNullOrWhiteSpace(x.Country));

        RuleFor(x => x.Sort).Must(s => s is null || GetPropertiesQuery.AllowedSorts.Contains(s))
            .WithMessage($"Sort must be one of: {string.Join(", ", GetPropertiesQuery.AllowedSorts)}.");

        RuleFor(x => x.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.PageSize).InclusiveBetween(1, PagingExtensions.MaxPageSize);
    }
}
