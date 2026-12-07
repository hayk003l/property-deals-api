using FluentValidation;

namespace PropertyDeals.Application.Documents.Queries.GetDealDocuments;

public sealed class GetDealDocumentsValidator : AbstractValidator<GetDealDocumentsQuery>
{
    public GetDealDocumentsValidator()
    {
        RuleFor(x => x.DealId).GreaterThan(0);
    }
}
