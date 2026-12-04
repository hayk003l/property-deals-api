using FluentValidation;
using PropertyDeals.Domain.ValueObjects;

namespace PropertyDeals.Application.Auth.Commands.Register;

public sealed class RegisterValidator : AbstractValidator<RegisterCommand>
{
    public RegisterValidator()
    {
        RuleFor(x => x.Email).NotEmpty().MaximumLength(Email.MaxLength).EmailAddress();
        RuleFor(x => x.Password).NotEmpty().Length(8, 128);
    }
}
