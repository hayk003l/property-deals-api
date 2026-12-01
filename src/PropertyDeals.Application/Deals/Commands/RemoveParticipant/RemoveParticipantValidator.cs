using FluentValidation;

namespace PropertyDeals.Application.Deals.Commands.RemoveParticipant;

public sealed class RemoveParticipantValidator : AbstractValidator<RemoveParticipantCommand>
{
    public RemoveParticipantValidator()
    {
        RuleFor(x => x.DealId).GreaterThan(0);
        RuleFor(x => x.UserId).GreaterThan(0);
    }
}
