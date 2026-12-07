using FluentValidation;

namespace PropertyDeals.Application.Documents.Commands.DeleteDocument;

public sealed class DeleteDocumentValidator : AbstractValidator<DeleteDocumentCommand>
{
    public DeleteDocumentValidator()
    {
        RuleFor(x => x.DealId).GreaterThan(0);
        RuleFor(x => x.DocumentId).GreaterThan(0);
    }
}
