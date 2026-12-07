using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PropertyDeals.Application.Abstractions;
using PropertyDeals.Application.Common.Exceptions;
using PropertyDeals.Application.Deals;
using PropertyDeals.Domain.Enums;

namespace PropertyDeals.Application.Documents.Commands.DeleteDocument;

public sealed class DeleteDocumentHandler(IAppDbContext dbContext,
    ICurrentUser currentUser,
    IFileStorage fileStorage,
    TimeProvider timeProvider,
    ILogger<DeleteDocumentHandler> logger) : IRequestHandler<DeleteDocumentCommand>
{
    public async Task Handle(DeleteDocumentCommand request, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId;

        var deal = await dbContext.Deals.GetForParticipantAsync(request.DealId, userId, cancellationToken);
        deal.EnsureOpen();

        var document = await dbContext.Documents
            .SingleOrDefaultAsync(d => d.Id == request.DocumentId
                && d.DealId == request.DealId
                && d.Status != DocumentStatusEnum.Deleted, cancellationToken)
            ?? throw new NotFoundException("Document", request.DocumentId);

        var isListingAgent = deal.DealParticipants
            .Any(p => p.UserId == userId && p.Role == ParticipantRoleEnum.ListingAgent);

        if (document.UploadedBy != userId && !isListingAgent)
        {
            throw new ForbiddenException("Document", document.Id);
        }

        document.Delete(userId, timeProvider.GetUtcNow().UtcDateTime);
        await dbContext.SaveChangesAsync(cancellationToken);

        try
        {
            await fileStorage.DeleteAsync(document.S3Key, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Document {DocumentId} was deleted but its file {Key} could not be removed.",
                document.Id, document.S3Key);
        }
    }
}
