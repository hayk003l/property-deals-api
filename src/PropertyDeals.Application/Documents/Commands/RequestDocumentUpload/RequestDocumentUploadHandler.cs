using MediatR;
using PropertyDeals.Application.Abstractions;
using PropertyDeals.Application.Deals;
using PropertyDeals.Domain.Entities;

namespace PropertyDeals.Application.Documents.Commands.RequestDocumentUpload;

public sealed class RequestDocumentUploadHandler(IAppDbContext dbContext,
    ICurrentUser currentUser,
    IFileStorage fileStorage,
    TimeProvider timeProvider) : IRequestHandler<RequestDocumentUploadCommand, DocumentUploadDto>
{
    public async Task<DocumentUploadDto> Handle(RequestDocumentUploadCommand request, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId;

        var deal = await dbContext.Deals.GetForParticipantAsync(request.DealId, userId, cancellationToken);
        deal.EnsureOpen();

        var document = Document.Create(deal.Id, request.FileName, userId, timeProvider.GetUtcNow().UtcDateTime);
        dbContext.Documents.Add(document);
        await dbContext.SaveChangesAsync(cancellationToken);

        var upload = fileStorage.CreateUploadUrl(document.S3Key, document.ContentType);

        return new DocumentUploadDto(document.Id, upload.Url, document.ContentType, upload.ExpiresOnUtc);
    }
}
