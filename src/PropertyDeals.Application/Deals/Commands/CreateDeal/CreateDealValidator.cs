using FluentValidation;

namespace PropertyDeals.Application.Deals.Commands.CreateDeal;

public sealed class CreateDealValidator : AbstractValidator<CreateDealCommand>
{
    public CreateDealValidator()
    {
        RuleFor(x => x.PropertyId).GreaterThan(0);
    }
}
