using MediatR;
using Microsoft.EntityFrameworkCore;
using PropertyDeals.Application.Abstractions;
using PropertyDeals.Application.Common.Exceptions;
using PropertyDeals.Application.Deals;
using PropertyDeals.Domain.Enums;

namespace PropertyDeals.Application.Documents.Queries.GetDocumentDownloadUrl;

public sealed class GetDocumentDownloadUrlHandler(IAppDbContext dbContext,
    ICurrentUser currentUser,
    IFileStorage fileStorage) : IRequestHandler<GetDocumentDownloadUrlQuery, DocumentDownloadDto>
{
    public async Task<DocumentDownloadDto> Handle(GetDocumentDownloadUrlQuery request, CancellationToken cancellationToken)
    {
        var canSeeDeal = await dbContext.Deals
            .VisibleTo(currentUser)
            .AnyAsync(d => d.Id == request.DealId, cancellationToken);

        if (!canSeeDeal)
        {
            throw new NotFoundException("Deal", request.DealId);
        }

        var document = await dbContext.Documents
            .AsNoTracking()
            .Where(d => d.Id == request.DocumentId
                && d.DealId == request.DealId
                && d.Status == DocumentStatusEnum.Uploaded)
            .Select(d => new { d.S3Key, d.FileName })
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException("Document", request.DocumentId);

        var download = fileStorage.CreateDownloadUrl(document.S3Key, document.FileName);

        return new DocumentDownloadDto(download.Url, download.ExpiresOnUtc);
    }
}
