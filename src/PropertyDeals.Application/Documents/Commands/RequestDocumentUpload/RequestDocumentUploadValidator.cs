using FluentValidation;
using PropertyDeals.Domain.Entities;

namespace PropertyDeals.Application.Documents.Commands.RequestDocumentUpload;

public sealed class RequestDocumentUploadValidator : AbstractValidator<RequestDocumentUploadCommand>
{
    public RequestDocumentUploadValidator()
    {
        RuleFor(x => x.DealId).GreaterThan(0);
        RuleFor(x => x.FileName).NotEmpty().MaximumLength(Document.FileNameMaxLength);
    }
}
