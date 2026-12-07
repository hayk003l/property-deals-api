using FluentValidation;

namespace PropertyDeals.Application.Documents.Commands.CompleteDocumentUpload;

public sealed class CompleteDocumentUploadValidator : AbstractValidator<CompleteDocumentUploadCommand>
{
    public CompleteDocumentUploadValidator()
    {
        RuleFor(x => x.DealId).GreaterThan(0);
        RuleFor(x => x.DocumentId).GreaterThan(0);
    }
}
