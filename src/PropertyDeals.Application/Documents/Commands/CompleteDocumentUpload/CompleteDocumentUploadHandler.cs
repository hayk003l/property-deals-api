using MediatR;
using Microsoft.EntityFrameworkCore;
using PropertyDeals.Application.Abstractions;
using PropertyDeals.Application.Common.Exceptions;
using PropertyDeals.Application.Deals;
using PropertyDeals.Domain.Exceptions.Documents;

namespace PropertyDeals.Application.Documents.Commands.CompleteDocumentUpload;

public sealed class CompleteDocumentUploadHandler(IAppDbContext dbContext,
    ICurrentUser currentUser,
    IFileStorage fileStorage,
    TimeProvider timeProvider) : IRequestHandler<CompleteDocumentUploadCommand>
{
    public async Task Handle(CompleteDocumentUploadCommand request, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId;

        await dbContext.Deals.GetForParticipantAsync(request.DealId, userId, cancellationToken);

        var document = await dbContext.Documents
            .SingleOrDefaultAsync(d => d.Id == request.DocumentId && d.DealId == request.DealId, cancellationToken)
            ?? throw new NotFoundException("Document", request.DocumentId);

        if (document.UploadedBy != userId)
        {
            throw new ForbiddenException("Document", document.Id);
        }

        var stored = await fileStorage.GetFileAsync(document.S3Key, cancellationToken)
            ?? throw new ConflictException("document.not_uploaded", "The file has not been uploaded yet.");

        try
        {
            document.MarkUploaded(stored.SizeBytes, timeProvider.GetUtcNow().UtcDateTime);
        }
        catch (InvalidDocumentSizeException)
        {
            await fileStorage.DeleteAsync(document.S3Key, cancellationToken);
            throw;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
