using FluentValidation;
using PropertyDeals.Domain.ValueObjects;

namespace PropertyDeals.Application.Properties.Commands.CreateProperty;

public sealed class CreatePropertyValidator : AbstractValidator<CreatePropertyCommand>
{
    public CreatePropertyValidator()
    {
        RuleFor(x => x.Street).NotEmpty().MaximumLength(Address.StreetMaxLength);
        RuleFor(x => x.City).NotEmpty().MaximumLength(Address.CityMaxLength);
        RuleFor(x => x.Country).NotEmpty().Length(2);
        RuleFor(x => x.State).MaximumLength(Address.StateMaxLength);
        RuleFor(x => x.ZipCode).NotEmpty().MaximumLength(Address.ZipCodeMaxLength);

        RuleFor(x => x.Type).IsInEnum();

        RuleFor(x => x.PriceAmount).GreaterThan(0);

        RuleFor(x => x.Currency).NotEmpty().Length(3);

        RuleFor(x => x.Bedrooms).GreaterThanOrEqualTo(0);
    }
}
