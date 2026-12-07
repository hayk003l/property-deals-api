using FluentValidation;

namespace PropertyDeals.Application.Documents.Queries.GetDocumentDownloadUrl;

public sealed class GetDocumentDownloadUrlValidator : AbstractValidator<GetDocumentDownloadUrlQuery>
{
    public GetDocumentDownloadUrlValidator()
    {
        RuleFor(x => x.DealId).GreaterThan(0);
        RuleFor(x => x.DocumentId).GreaterThan(0);
    }
}
