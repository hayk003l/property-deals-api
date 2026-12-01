using FluentValidation;
using PropertyDeals.Domain.Enums;

namespace PropertyDeals.Application.Deals.Commands.AddParticipant;

public sealed class AddParticipantValidator : AbstractValidator<AddParticipantCommand>
{
    public AddParticipantValidator()
    {
        RuleFor(x => x.DealId).GreaterThan(0);
        RuleFor(x => x.UserId).GreaterThan(0);

        RuleFor(x => x.Role)
            .IsInEnum()
            .NotEqual(ParticipantRoleEnum.ListingAgent)
            .WithMessage("A deal already has a listing agent; that role can't be added.");
    }
}
