using FluentValidation;
using PropertyDeals.Domain.Enums;

namespace PropertyDeals.Application.Deals.Commands.ChangeDealStatus;

public sealed class ChangeDealStatusValidator : AbstractValidator<ChangeDealStatusCommand>
{
    public ChangeDealStatusValidator()
    {
        RuleFor(x => x.DealId).GreaterThan(0);

        RuleFor(x => x.Status).IsInEnum();

        RuleFor(x => x.ClosingDate)
            .NotNull()
            .When(x => x.Status == DealStatusEnum.UnderContract)
            .WithMessage("Closing date is required when the deal goes under contract.");
    }
}
